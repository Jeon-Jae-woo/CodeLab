using System;

namespace PayCore.Domain
{
    public enum TransactionType
    {
        Approve = 1,
        Cancel = 2,
        Refund = 3,
        PartialRefund = 4
    }

    public class Transaction
    {
        public long TransactionId { get; set; }
        public string PaymentKey { get; set; }
        public TransactionType Type { get; set; }
        public long Amount { get; set; }
        public string ResultCode { get; set; }
        public string ResultMessage { get; set; }
        public string PgTxId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string ProcessedBy { get; set; }
    }
}
