using System;
using System.Collections.Generic;

namespace SettleManager.Domain
{
    public enum SettleStatus
    {
        Pending = 0,
        Processing = 1,
        Completed = 2,
        Failed = 3,
        Held = 4
    }

    public enum SettleType
    {
        Daily = 1,
        Monthly = 2,
        Manual = 3
    }

    public class Settlement
    {
        public long SettleId { get; set; }
        public string SettleNo { get; set; }
        public string MerchantId { get; set; }
        public SettleType SettleType { get; set; }
        public DateTime SettleDate { get; set; }
        public long TotalAmount { get; set; }
        public long FeeAmount { get; set; }
        public long VatAmount { get; set; }
        public long NetAmount { get; set; }
        public SettleStatus Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string BankCode { get; set; }
        public string AccountNo { get; set; }
        public string AccountHolder { get; set; }
    }

    public class SettleDetail
    {
        public long DetailId { get; set; }
        public long SettleId { get; set; }
        public string PaymentKey { get; set; }
        public long Amount { get; set; }
        public long FeeAmount { get; set; }
        public DateTime ApprovedAt { get; set; }
    }

    public class SettleResult
    {
        public bool IsSuccess { get; set; }
        public string ResultCode { get; set; }
        public string ResultMessage { get; set; }
        public long SettleId { get; set; }
        public long NetAmount { get; set; }
    }

    public class DailySettleSummary
    {
        public string MerchantId { get; set; }
        public DateTime SettleDate { get; set; }
        public int TxCount { get; set; }
        public long TotalAmount { get; set; }
        public long TotalFee { get; set; }
        public long NetAmount { get; set; }
    }
}
