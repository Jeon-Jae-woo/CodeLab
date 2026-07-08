using System;

namespace CorePlatform.Domain.Entities
{
    public enum TxType { Payment, Refund, Cancel, Adjustment, Fee, Vat }
    public enum TxStatus { Success, Failed, Pending, Timeout, Cancelled }

    public class Transaction
    {
        public long TxId { get; set; }
        public string TxNo { get; set; }
        public TxType TxType { get; set; }
        public TxStatus Status { get; set; }
        public string MerchantId { get; set; }
        public long? PaymentId { get; set; }
        public long? RefundId { get; set; }
        public long? SettleId { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; }
        public string PgTxId { get; set; }
        public string BankTxId { get; set; }
        public int ResponseCode { get; set; }
        public string ResponseMessage { get; set; }
        public string RequestPayload { get; set; }
        public string ResponsePayload { get; set; }
        public long ElapsedMs { get; set; }
        public string CorrelationId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
    }

    public class TxSummary
    {
        public string MerchantId { get; set; }
        public DateTime SummaryDate { get; set; }
        public int SuccessCount { get; set; }
        public int FailCount { get; set; }
        public int CancelCount { get; set; }
        public decimal TotalSuccessAmount { get; set; }
        public decimal TotalFailAmount { get; set; }
        public double SuccessRate { get; set; }
        public double AvgElapsedMs { get; set; }
    }
}
