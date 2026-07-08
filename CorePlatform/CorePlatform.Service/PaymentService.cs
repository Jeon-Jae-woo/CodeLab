using System;
using System.Collections.Generic;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Infrastructure.Database;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 결제 처리 핵심 서비스 — 오케스트레이션 레이어 (CC≈15)
    /// 흐름: 요청 검증 → 이상탐지 → 한도 확인 → PG 호출 → 결과 저장 → 알림
    /// </summary>
    public class PaymentService
    {
        private readonly PaymentRepository _paymentRepo;
        private readonly MerchantRepository _merchantRepo;
        private readonly FraudDetectionService _fraudService;
        private readonly NotificationService _notificationService;
        private readonly AuditRepository _auditRepo;
        private readonly CacheManager _cache;
        private readonly UnitOfWork _uow;

        public PaymentService(
            PaymentRepository paymentRepo,
            MerchantRepository merchantRepo,
            FraudDetectionService fraudService,
            NotificationService notificationService,
            AuditRepository auditRepo,
            CacheManager cache,
            UnitOfWork uow)
        {
            _paymentRepo = paymentRepo;
            _merchantRepo = merchantRepo;
            _fraudService = fraudService;
            _notificationService = notificationService;
            _auditRepo = auditRepo;
            _cache = cache;
            _uow = uow;
        }

        /// <summary>결제 요청 처리 진입점 — 트랜잭션 경계 관리</summary>
        public PaymentResult ProcessPayment(PaymentRequest request)
        {
            ValidateRequest(request);

            var merchant = GetMerchantOrThrow(request.MerchantId);

            if (merchant.Status != MerchantStatus.Active)
                return PaymentResult.Fail("MERCHANT_INACTIVE", "비활성 가맹점입니다.");

            var fraud = _fraudService.Evaluate(
                new Payment
                {
                    MerchantId = request.MerchantId,
                    OrderId = request.OrderId,
                    Amount = request.Amount,
                    CardNumberMasked = request.MaskedCardNumber,
                    CorrelationId = request.CorrelationId
                },
                request.IpAddress,
                request.UserAgent
            );

            if (fraud.IsBlocked)
            {
                LogPaymentEvent(request, false, "FRAUD_BLOCK", fraud.TotalScore);
                return PaymentResult.Fail("FRAUD_DETECTED", "이상 거래로 차단되었습니다.");
            }

            var limitCheck = CheckMerchantLimit(merchant, request.Amount);
            if (!limitCheck.IsAllowed)
            {
                LogPaymentEvent(request, false, limitCheck.LimitType, 0);
                return PaymentResult.Fail(limitCheck.LimitType, limitCheck.Message);
            }

            var txId = _paymentRepo.Insert(new Payment
            {
                MerchantId = request.MerchantId,
                OrderId = request.OrderId,
                Amount = request.Amount,
                Currency = request.Currency ?? "KRW",
                CardNumberMasked = request.MaskedCardNumber,
                CardType = request.CardType,
                Installment = request.Installment,
                Status = PaymentStatus.Processing,
                Channel = request.Channel,
                IpAddress = request.IpAddress,
                CorrelationId = request.CorrelationId
            });

            try
            {
                // PG 연동 시뮬레이션 (실제 구현은 IPgGateway 인터페이스 주입)
                var pgResult = CallPgGateway(request, txId);

                if (pgResult.IsSuccess)
                {
                    _paymentRepo.UpdateStatus(txId, PaymentStatus.Success, pgResult.PgTxId);
                    _cache.InvalidatePaymentCache(request.MerchantId);
                    _notificationService.SendAsync(request.MerchantId, NotificationEvent.PaymentSuccess,
                        BuildPaymentPayload(txId, request));
                    LogPaymentEvent(request, true, "SUCCESS", 0);
                    _uow.Commit();
                    return PaymentResult.Success(txId, pgResult.PgTxId);
                }
                else
                {
                    _paymentRepo.UpdateStatus(txId, PaymentStatus.Failed, null, pgResult.ErrorCode);
                    _notificationService.SendAsync(request.MerchantId, NotificationEvent.PaymentFailed,
                        BuildPaymentPayload(txId, request));
                    LogPaymentEvent(request, false, pgResult.ErrorCode, 0);
                    _uow.Rollback();
                    return PaymentResult.Fail(pgResult.ErrorCode, pgResult.ErrorMessage);
                }
            }
            catch (Exception ex)
            {
                _paymentRepo.UpdateStatus(txId, PaymentStatus.Failed, null, "INTERNAL_ERROR");
                _uow.Rollback();
                throw new PaymentProcessingException($"결제 처리 중 내부 오류: {txId}", ex);
            }
        }

        public PaymentCancelResult CancelPayment(long txId, decimal cancelAmount, string reason, string cancelledBy)
        {
            var payment = _paymentRepo.GetById(txId);
            if (payment == null)
                return PaymentCancelResult.Fail("TX_NOT_FOUND", "거래를 찾을 수 없습니다.");

            if (payment.Status != PaymentStatus.Success)
                return PaymentCancelResult.Fail("INVALID_STATUS", $"취소 불가 상태: {payment.Status}");

            if (cancelAmount > payment.Amount)
                return PaymentCancelResult.Fail("EXCEED_ORIGINAL", "원거래 금액 초과 취소 불가");

            var cancelled = _paymentRepo.Cancel(txId, reason, cancelledBy, cancelAmount);
            if (!cancelled)
                return PaymentCancelResult.Fail("CANCEL_FAILED", "취소 처리 실패");

            _cache.InvalidatePaymentCache(payment.MerchantId, txId.ToString());
            _uow.Commit();
            return PaymentCancelResult.Success(txId);
        }

        public IEnumerable<Payment> GetPaymentHistory(string merchantId, DateTime from, DateTime to,
            PaymentStatus? status, int page, int pageSize)
        {
            return _paymentRepo.List(merchantId, from, to, status, page, pageSize);
        }

        // ─── 내부 헬퍼 ───────────────────────────────────────────────────────────

        private static void ValidateRequest(PaymentRequest request)
        {
            if (string.IsNullOrEmpty(request.MerchantId))
                throw new ArgumentException("가맹점 ID가 필요합니다.");
            if (string.IsNullOrEmpty(request.OrderId))
                throw new ArgumentException("주문 ID가 필요합니다.");
            if (request.Amount <= 0)
                throw new ArgumentException("결제 금액은 0보다 커야 합니다.");
            if (request.Amount > 100_000_000m)
                throw new ArgumentException("결제 금액 상한 초과");
        }

        private Merchant GetMerchantOrThrow(string merchantId)
        {
            var merchant = _cache.GetOrSet(
                $"merchant:{merchantId}:info",
                () => _merchantRepo.GetById(merchantId),
                TimeSpan.FromMinutes(5)
            );
            return merchant ?? throw new InvalidOperationException($"가맹점을 찾을 수 없습니다: {merchantId}");
        }

        private LimitCheckResult CheckMerchantLimit(Merchant merchant, decimal amount)
        {
            var limit = _merchantRepo.GetLimit(merchant.MerchantId);
            if (limit == null) return LimitCheckResult.Allow();

            if (amount > limit.SingleTxLimit)
                return LimitCheckResult.Deny("SINGLE_TX_LIMIT", $"단건 한도 초과: {amount:N0} > {limit.SingleTxLimit:N0}");

            var todayCount = _paymentRepo.GetTodayTransactionCount(merchant.MerchantId);
            // 일 한도 체크 로직 — 실제 구현은 일 누적금액 조회 SP 추가 필요
            return LimitCheckResult.Allow();
        }

        private static PgGatewayResult CallPgGateway(PaymentRequest request, long txId)
        {
            // 실제 PG 연동 인터페이스 주입 지점
            return new PgGatewayResult { IsSuccess = true, PgTxId = $"PG_{txId}_{DateTime.UtcNow:yyyyMMddHHmmss}" };
        }

        private static string BuildPaymentPayload(long txId, PaymentRequest request)
        {
            return $"{{\"tx_id\":{txId},\"order_id\":\"{request.OrderId}\",\"amount\":{request.Amount}}}";
        }

        private void LogPaymentEvent(PaymentRequest request, bool success, string resultCode, int fraudScore)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Create,
                Target = AuditTarget.Payment,
                TargetId = request.OrderId,
                ActorId = request.MerchantId,
                ActorType = "API",
                IpAddress = request.IpAddress,
                IsSuccess = success,
                Description = $"결제요청: {resultCode} (fraudScore={fraudScore})",
                CorrelationId = request.CorrelationId,
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    // ─── DTOs ────────────────────────────────────────────────────────────────────

    public class PaymentRequest
    {
        public string MerchantId { get; set; }
        public string OrderId { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; }
        public string MaskedCardNumber { get; set; }
        public string CardType { get; set; }
        public int Installment { get; set; }
        public string Channel { get; set; }
        public string IpAddress { get; set; }
        public string UserAgent { get; set; }
        public string CorrelationId { get; set; }
    }

    public class PaymentResult
    {
        public bool IsSuccess { get; private set; }
        public long TxId { get; private set; }
        public string PgTxId { get; private set; }
        public string ErrorCode { get; private set; }
        public string ErrorMessage { get; private set; }

        public static PaymentResult Success(long txId, string pgTxId) =>
            new() { IsSuccess = true, TxId = txId, PgTxId = pgTxId };

        public static PaymentResult Fail(string code, string message) =>
            new() { IsSuccess = false, ErrorCode = code, ErrorMessage = message };
    }

    public class PaymentCancelResult
    {
        public bool IsSuccess { get; private set; }
        public long TxId { get; private set; }
        public string ErrorCode { get; private set; }
        public string ErrorMessage { get; private set; }

        public static PaymentCancelResult Success(long txId) =>
            new() { IsSuccess = true, TxId = txId };

        public static PaymentCancelResult Fail(string code, string message) =>
            new() { IsSuccess = false, ErrorCode = code, ErrorMessage = message };
    }

    public class LimitCheckResult
    {
        public bool IsAllowed { get; private set; }
        public string LimitType { get; private set; }
        public string Message { get; private set; }

        public static LimitCheckResult Allow() => new() { IsAllowed = true };
        public static LimitCheckResult Deny(string type, string msg) =>
            new() { IsAllowed = false, LimitType = type, Message = msg };
    }

    public class PgGatewayResult
    {
        public bool IsSuccess { get; set; }
        public string PgTxId { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class PaymentProcessingException : Exception
    {
        public PaymentProcessingException(string message, Exception inner) : base(message, inner) { }
    }
}
