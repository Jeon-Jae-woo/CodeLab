using System;
using System.Collections.Generic;

namespace CorePlatform.Domain.Entities
{
    public enum SettleStatus { Pending, Processing, Completed, Failed, Held, Cancelled }
    // SettlementRepository/SettlementService 에서 참조하는 별칭 열거형
    public enum SettlementStatus { Pending, PendingApproval, Completed, Failed, Rejected, Cancelled }
    public enum SettleType { Daily, Monthly, Manual, Adjustment }
    public enum SettleCycleType { T1, T3, T7, Weekly, Monthly }

    public class Settlement
    {
        public long SettleId { get; set; }
        public string SettleNo { get; set; }
        public string MerchantId { get; set; }
        public SettleType Type { get; set; }
        public SettleCycleType CycleType { get; set; }
        public SettleStatus Status { get; set; }
        public DateTime SettleDate { get; set; }
        public DateTime? SettleMonth { get; set; }
        public decimal TotalSalesAmount { get; set; }
        public decimal TotalRefundAmount { get; set; }
        public decimal TotalFeeAmount { get; set; }
        public decimal TotalVatAmount { get; set; }
        public decimal NetAmount { get; set; }
        public decimal AdjustmentAmount { get; set; }
        public int TotalTxCount { get; set; }
        public int RefundTxCount { get; set; }
        public string BankCode { get; set; }
        public string AccountNo { get; set; }
        public string AccountHolder { get; set; }
        public DateTime? TransferredAt { get; set; }
        public string TransferRef { get; set; }
        public string HoldReason { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string ApprovedBy { get; set; }
        public List<SettleDetail> Details { get; set; } = new();

        // 서비스 레이어 매핑 별칭
        public long SettlementId { get => SettleId; set => SettleId = value; }
        public DateTime SettlementDate { get => SettleDate; set => SettleDate = value; }
        public decimal GrossAmount { get => TotalSalesAmount; set => TotalSalesAmount = value; }
        public decimal FeeAmount { get => TotalFeeAmount; set => TotalFeeAmount = value; }
        public SettlementStatus Status
        {
            get => SettleStatus switch
            {
                SettleStatus.Pending => SettlementStatus.Pending,
                SettleStatus.Completed => SettlementStatus.Completed,
                SettleStatus.Failed => SettlementStatus.Failed,
                SettleStatus.Cancelled => SettlementStatus.Cancelled,
                _ => SettlementStatus.Pending
            };
            set { }
        }
    }

    public class SettleDetail
    {
        public long DetailId { get; set; }
        public long SettleId { get; set; }
        public long PaymentId { get; set; }
        public decimal SalesAmount { get; set; }
        public decimal FeeRate { get; set; }
        public decimal FeeAmount { get; set; }
        public decimal VatAmount { get; set; }
        public decimal NetAmount { get; set; }
        public DateTime TxDate { get; set; }
    }
}
