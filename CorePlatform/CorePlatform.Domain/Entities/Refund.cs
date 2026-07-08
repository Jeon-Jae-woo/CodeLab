using System;

namespace CorePlatform.Domain.Entities
{
    public enum RefundStatus { Requested, Approved, Processing, Completed, Rejected, Failed }
    public enum RefundType { Full, Partial, Fee }
    public enum RefundReason { CustomerRequest, MerchantCancel, FraudSuspect, SystemError, DuplicatePayment, ProductNotDelivered }

    public class RefundSummary
    {
        public string MerchantId { get; set; }
        public int Year { get; set; }
        public int Month { get; set; }
        public int TotalCount { get; set; }
        public decimal TotalAmount { get; set; }
        public int ApprovedCount { get; set; }
        public int RejectedCount { get; set; }
    }

    public class Refund
    {
        public long RefundId { get; set; }
        public string RefundNo { get; set; }
        public long OriginalPaymentId { get; set; }
        // OriginalTxId는 OriginalPaymentId 별칭 (SP 파라미터 이름과 매핑)
        public long OriginalTxId { get => OriginalPaymentId; set => OriginalPaymentId = value; }
        public string MerchantId { get; set; }
        public RefundType Type { get; set; }
        public RefundStatus Status { get; set; }
        public RefundReason Reason { get; set; }
        public string ReasonDetail { get; set; }
        public decimal RequestAmount { get; set; }
        public decimal ApprovedAmount { get; set; }
        public decimal FeeAdjustAmount { get; set; }
        public string RequestedBy { get; set; }
        public string ApprovedBy { get; set; }
        public string RejectedBy { get; set; }
        public string RejectedReason { get; set; }
        public bool RequiresApproval { get; set; }
        public bool IsAutoApproved { get; set; }
        public string PgRefundTxId { get; set; }
        public string RefundAccount { get; set; }
        public string CorrelationId { get; set; }
        public int RetryCount { get; set; }
        // RefundAmount는 RequestAmount 별칭
        public decimal RefundAmount { get => RequestAmount; set => RequestAmount = value; }
        public DateTime RequestedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public DateTime? RejectedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
