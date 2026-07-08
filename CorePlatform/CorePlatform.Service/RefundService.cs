using System;
using System.Collections.Generic;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 환불 처리 서비스 — 환불 요청/승인/거부/완료 흐름 (CC≈12)
    /// 흐름: 원거래 검증 → 환불 가능 여부 → 환불 금액 검증 → 승인 대기 → PG 환불 → 완료
    /// </summary>
    public class RefundService
    {
        private readonly RefundRepository _refundRepo;
        private readonly PaymentRepository _paymentRepo;
        private readonly MerchantRepository _merchantRepo;
        private readonly ApprovalService _approvalService;
        private readonly NotificationService _notificationService;
        private readonly AuditRepository _auditRepo;
        private readonly CacheManager _cache;

        private static readonly TimeSpan RefundWindowDays = TimeSpan.FromDays(180);
        private const decimal PARTIAL_REFUND_MIN = 100m;

        public RefundService(
            RefundRepository refundRepo,
            PaymentRepository paymentRepo,
            MerchantRepository merchantRepo,
            ApprovalService approvalService,
            NotificationService notificationService,
            AuditRepository auditRepo,
            CacheManager cache)
        {
            _refundRepo = refundRepo;
            _paymentRepo = paymentRepo;
            _merchantRepo = merchantRepo;
            _approvalService = approvalService;
            _notificationService = notificationService;
            _auditRepo = auditRepo;
            _cache = cache;
        }

        public RefundResult RequestRefund(long originalTxId, decimal refundAmount,
            string reason, string requestedBy, string refundAccount)
        {
            var payment = _paymentRepo.GetById(originalTxId);
            if (payment == null)
                return RefundResult.Fail("TX_NOT_FOUND", "원거래를 찾을 수 없습니다.");

            if (payment.Status != PaymentStatus.Success)
                return RefundResult.Fail("TX_NOT_REFUNDABLE", $"환불 불가 상태: {payment.Status}");

            if (DateTime.UtcNow - payment.CreatedAt > RefundWindowDays)
                return RefundResult.Fail("REFUND_WINDOW_EXPIRED", "환불 가능 기간(180일)이 초과되었습니다.");

            if (refundAmount > payment.Amount)
                return RefundResult.Fail("EXCEED_ORIGINAL", "환불 금액이 원거래 금액을 초과합니다.");

            if (refundAmount < PARTIAL_REFUND_MIN)
                return RefundResult.Fail("BELOW_MINIMUM", $"최소 환불 금액: {PARTIAL_REFUND_MIN:N0}원");

            var existingRefund = _refundRepo.GetByOriginalTxId(originalTxId);
            if (existingRefund != null && existingRefund.Status != RefundStatus.Rejected)
                return RefundResult.Fail("DUPLICATE_REFUND", "이미 환불 요청이 존재합니다.");

            var refund = new Refund
            {
                OriginalTxId = originalTxId,
                MerchantId = payment.MerchantId,
                RefundAmount = refundAmount,
                Reason = reason,
                RequestedBy = requestedBy,
                RefundAccount = refundAccount,
                Status = RefundStatus.Requested,
                CorrelationId = Guid.NewGuid().ToString("N")
            };

            var refundId = _refundRepo.Insert(refund);

            // 고액 환불(50만원 이상)은 자동 승인 대기
            if (refundAmount >= 500_000m)
            {
                _approvalService.RequestApproval(ApprovalType.Refund, refundId.ToString(),
                    payment.MerchantId, refundAmount, requestedBy);
            }
            else
            {
                // 소액 환불은 자동 승인 처리
                AutoApproveRefund(refundId, payment);
            }

            LogRefundEvent(refundId, originalTxId, payment.MerchantId, "REQUEST", requestedBy);
            return RefundResult.Success(refundId, RefundStatus.Requested);
        }

        public RefundResult ApproveRefund(long refundId, string approvedBy)
        {
            var refund = _refundRepo.GetById(refundId);
            if (refund == null)
                return RefundResult.Fail("REFUND_NOT_FOUND", "환불 요청을 찾을 수 없습니다.");

            if (refund.Status != RefundStatus.Requested && refund.Status != RefundStatus.PendingApproval)
                return RefundResult.Fail("INVALID_STATUS", $"승인 불가 상태: {refund.Status}");

            // PG 환불 호출 시뮬레이션
            var pgRefundId = $"PG_RFN_{refundId}_{DateTime.UtcNow:yyyyMMddHHmmss}";
            var approved = _refundRepo.Approve(refundId, approvedBy, pgRefundId);

            if (!approved)
                return RefundResult.Fail("APPROVE_FAILED", "환불 승인 처리 실패");

            _notificationService.SendAsync(refund.MerchantId, NotificationEvent.RefundApproved,
                $"{{\"refund_id\":{refundId},\"amount\":{refund.RefundAmount}}}");

            _cache.InvalidatePaymentCache(refund.MerchantId);
            LogRefundEvent(refundId, refund.OriginalTxId, refund.MerchantId, "APPROVE", approvedBy);
            return RefundResult.Success(refundId, RefundStatus.Approved);
        }

        public RefundResult RejectRefund(long refundId, string rejectedBy, string reason)
        {
            var refund = _refundRepo.GetById(refundId);
            if (refund == null)
                return RefundResult.Fail("REFUND_NOT_FOUND", "환불 요청을 찾을 수 없습니다.");

            if (refund.Status != RefundStatus.Requested && refund.Status != RefundStatus.PendingApproval)
                return RefundResult.Fail("INVALID_STATUS", $"거부 불가 상태: {refund.Status}");

            var rejected = _refundRepo.Reject(refundId, rejectedBy, reason);
            if (!rejected)
                return RefundResult.Fail("REJECT_FAILED", "환불 거부 처리 실패");

            _notificationService.SendAsync(refund.MerchantId, NotificationEvent.RefundRequested,
                $"{{\"refund_id\":{refundId},\"rejected\":true,\"reason\":\"{reason}\"}}");

            LogRefundEvent(refundId, refund.OriginalTxId, refund.MerchantId, "REJECT", rejectedBy);
            return RefundResult.Success(refundId, RefundStatus.Rejected);
        }

        public IEnumerable<Refund> GetRefundList(string merchantId, DateTime from, DateTime to,
            RefundStatus? status = null, int page = 1, int pageSize = 50)
        {
            return _refundRepo.List(merchantId, from, to, status, page, pageSize);
        }

        private void AutoApproveRefund(long refundId, Payment originalPayment)
        {
            var pgRefundId = $"PG_AUTO_RFN_{refundId}_{DateTime.UtcNow:yyyyMMddHHmmss}";
            _refundRepo.Approve(refundId, "SYSTEM_AUTO", pgRefundId);
            _notificationService.SendAsync(originalPayment.MerchantId, NotificationEvent.RefundCompleted,
                $"{{\"refund_id\":{refundId},\"auto_approved\":true}}");
        }

        private void LogRefundEvent(long refundId, long originalTxId, string merchantId,
            string action, string actor)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = action == "APPROVE" ? AuditAction.Approve
                       : action == "REJECT" ? AuditAction.Reject
                       : AuditAction.Create,
                Target = AuditTarget.Refund,
                TargetId = refundId.ToString(),
                ActorId = actor,
                ActorType = actor == "SYSTEM_AUTO" ? "System" : "User",
                IsSuccess = action != "REJECT",
                Description = $"환불({action}): refund_id={refundId}, original_tx_id={originalTxId}",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    public class RefundResult
    {
        public bool IsSuccess { get; private set; }
        public long RefundId { get; private set; }
        public RefundStatus Status { get; private set; }
        public string ErrorCode { get; private set; }
        public string ErrorMessage { get; private set; }

        public static RefundResult Success(long id, RefundStatus status) =>
            new() { IsSuccess = true, RefundId = id, Status = status };

        public static RefundResult Fail(string code, string msg) =>
            new() { IsSuccess = false, ErrorCode = code, ErrorMessage = msg };
    }
}
