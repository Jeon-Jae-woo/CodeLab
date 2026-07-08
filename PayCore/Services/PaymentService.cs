using System;
using System.Text.RegularExpressions;
using PayCore.Domain;
using PayCore.Repository;

namespace PayCore.Services
{
    /// <summary>결제 승인/취소/환불 오케스트레이션 서비스</summary>
    public class PaymentService
    {
        private readonly PaymentRepository _payRepo;
        private readonly TransactionRepository _txRepo;
        private readonly string _pgApiUrl;

        public PaymentService(string connectionString, string pgApiUrl)
        {
            _payRepo = new PaymentRepository(connectionString);
            _txRepo = new TransactionRepository(connectionString);
            _pgApiUrl = pgApiUrl;
        }

        /// <summary>결제 승인 처리 — CC: 14</summary>
        public PaymentResult Approve(Payment payment)
        {
            if (payment == null)
                throw new ArgumentNullException(nameof(payment));
            if (string.IsNullOrEmpty(payment.PaymentKey))
                return Fail("E001", "결제키가 없습니다");
            if (payment.Amount <= 0)
                return Fail("E002", "결제금액이 올바르지 않습니다");
            if (payment.Amount > 50_000_000)
                return Fail("E003", "1회 결제한도 초과 (5천만원)");

            var existing = _payRepo.GetByPaymentKey(payment.PaymentKey);
            if (existing != null)
            {
                if (existing.Status == PaymentStatus.Approved)
                    return Fail("E004", "이미 승인된 결제입니다");
                if (existing.Status == PaymentStatus.Cancelled)
                    return Fail("E005", "취소된 결제입니다");
            }

            if (!ValidateCardNo(payment.CardNo))
                return Fail("E010", "카드번호 형식 오류");
            if (payment.Method == PaymentMethod.Card && payment.InstallMonth < 0)
                return Fail("E011", "할부개월 오류");
            if (payment.Method == PaymentMethod.Card && payment.InstallMonth > 36)
                return Fail("E012", "할부개월 초과 (최대 36개월)");

            _payRepo.Insert(payment);

            var pgResult = CallPgApproval(payment);
            if (!pgResult.IsSuccess)
            {
                _payRepo.UpdateStatus(payment.PaymentKey, PaymentStatus.Failed);
                _txRepo.Insert(new Transaction
                {
                    PaymentKey = payment.PaymentKey,
                    Type = TransactionType.Approve,
                    Amount = payment.Amount,
                    ResultCode = pgResult.ResultCode,
                    ResultMessage = pgResult.ResultMessage
                });
                return pgResult;
            }

            _payRepo.UpdateStatus(payment.PaymentKey, PaymentStatus.Approved, pgResult.ApprovalNo);
            _payRepo.InsertApproval(payment.PaymentKey, pgResult.ApprovalNo, payment.Amount, payment.CardCode);
            _txRepo.Insert(new Transaction
            {
                PaymentKey = payment.PaymentKey,
                Type = TransactionType.Approve,
                Amount = payment.Amount,
                ResultCode = "0000",
                ResultMessage = "정상승인",
                PgTxId = pgResult.ApprovalNo
            });

            return pgResult;
        }

        /// <summary>결제 취소 처리 — CC: 11</summary>
        public PaymentResult Cancel(string paymentKey, string reason)
        {
            if (string.IsNullOrEmpty(paymentKey))
                return Fail("E001", "결제키가 없습니다");

            var payment = _payRepo.GetByPaymentKey(paymentKey);
            if (payment == null)
                return Fail("E020", "결제 정보를 찾을 수 없습니다");
            if (payment.Status != PaymentStatus.Approved)
                return Fail("E021", "승인 상태가 아닌 결제는 취소할 수 없습니다");
            if (payment.ApprovedAt.HasValue && (DateTime.Now - payment.ApprovedAt.Value).TotalDays > 180)
                return Fail("E022", "취소 가능 기간(180일)이 초과되었습니다");

            var pgResult = CallPgCancel(payment);
            if (!pgResult.IsSuccess)
            {
                _txRepo.Insert(new Transaction
                {
                    PaymentKey = paymentKey,
                    Type = TransactionType.Cancel,
                    Amount = payment.Amount,
                    ResultCode = pgResult.ResultCode,
                    ResultMessage = pgResult.ResultMessage
                });
                return pgResult;
            }

            _payRepo.UpdateStatus(paymentKey, PaymentStatus.Cancelled);
            _txRepo.Insert(new Transaction
            {
                PaymentKey = paymentKey,
                Type = TransactionType.Cancel,
                Amount = payment.Amount,
                ResultCode = "0000",
                ResultMessage = "정상취소"
            });
            return pgResult;
        }

        /// <summary>부분/전체 환불 처리 — CC: 12</summary>
        public PaymentResult Refund(RefundRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (request.RefundAmount <= 0)
                return Fail("E030", "환불금액이 올바르지 않습니다");

            var payment = _payRepo.GetByPaymentKey(request.PaymentKey);
            if (payment == null)
                return Fail("E031", "결제 정보를 찾을 수 없습니다");

            if (payment.Status == PaymentStatus.Refunded)
                return Fail("E032", "이미 전액 환불된 결제입니다");
            if (payment.Status == PaymentStatus.Cancelled)
                return Fail("E033", "취소된 결제는 환불할 수 없습니다");
            if (payment.Status != PaymentStatus.Approved && payment.Status != PaymentStatus.PartialRefund)
                return Fail("E034", "환불 가능한 상태가 아닙니다");
            if (request.RefundAmount > payment.Amount)
                return Fail("E035", "환불금액이 결제금액을 초과합니다");

            bool isFullRefund = request.RefundAmount == payment.Amount;
            var pgResult = CallPgRefund(payment, request.RefundAmount);
            if (!pgResult.IsSuccess)
            {
                _txRepo.Insert(new Transaction
                {
                    PaymentKey = request.PaymentKey,
                    Type = isFullRefund ? TransactionType.Refund : TransactionType.PartialRefund,
                    Amount = request.RefundAmount,
                    ResultCode = pgResult.ResultCode,
                    ResultMessage = pgResult.ResultMessage
                });
                return pgResult;
            }

            var newStatus = isFullRefund ? PaymentStatus.Refunded : PaymentStatus.PartialRefund;
            _payRepo.UpdateStatus(request.PaymentKey, newStatus);
            _txRepo.Insert(new Transaction
            {
                PaymentKey = request.PaymentKey,
                Type = isFullRefund ? TransactionType.Refund : TransactionType.PartialRefund,
                Amount = request.RefundAmount,
                ResultCode = "0000",
                ResultMessage = isFullRefund ? "전액환불" : "부분환불"
            });
            return pgResult;
        }

        private bool ValidateCardNo(string cardNo)
        {
            if (string.IsNullOrEmpty(cardNo)) return false;
            var digits = Regex.Replace(cardNo, @"\D", "");
            return digits.Length >= 15 && digits.Length <= 16;
        }

        private PaymentResult Fail(string code, string message)
            => new PaymentResult { IsSuccess = false, ResultCode = code, ResultMessage = message };

        private PaymentResult CallPgApproval(Payment payment)
        {
            // PG사 승인 API 호출 (실제 구현은 HttpClient 사용)
            return new PaymentResult { IsSuccess = true, ResultCode = "0000", ApprovalNo = Guid.NewGuid().ToString("N").Substring(0, 12).ToUpper() };
        }

        private PaymentResult CallPgCancel(Payment payment)
        {
            return new PaymentResult { IsSuccess = true, ResultCode = "0000" };
        }

        private PaymentResult CallPgRefund(Payment payment, long amount)
        {
            return new PaymentResult { IsSuccess = true, ResultCode = "0000", ApprovedAmount = amount };
        }
    }
}
