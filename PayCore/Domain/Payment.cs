using System;

namespace PayCore.Domain
{
    public enum PaymentStatus
    {
        Pending = 0,
        Approved = 1,
        Cancelled = 2,
        Refunded = 3,
        Failed = 4,
        PartialRefund = 5
    }

    public enum PaymentMethod
    {
        Card = 1,
        VirtualAccount = 2,
        Transfer = 3,
        Mobile = 4,
        EasyPay = 5
    }

    public class Payment
    {
        public string PaymentKey { get; set; }
        public string OrderNo { get; set; }
        public string MerchantId { get; set; }
        public long Amount { get; set; }
        public long VatAmount { get; set; }
        public PaymentMethod Method { get; set; }
        public PaymentStatus Status { get; set; }
        public string CardNo { get; set; }
        public string CardCode { get; set; }
        public int InstallMonth { get; set; }
        public string ApprovalNo { get; set; }
        public string BuyerName { get; set; }
        public string BuyerEmail { get; set; }
        public string GoodsName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public string FailReason { get; set; }
        public string IpAddress { get; set; }
        public string UserAgent { get; set; }
    }

    public class PaymentResult
    {
        public bool IsSuccess { get; set; }
        public string ResultCode { get; set; }
        public string ResultMessage { get; set; }
        public string PaymentKey { get; set; }
        public string ApprovalNo { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public long ApprovedAmount { get; set; }
    }

    public class RefundRequest
    {
        public string PaymentKey { get; set; }
        public long RefundAmount { get; set; }
        public string RefundReason { get; set; }
        public string RequestedBy { get; set; }
        public bool IsPartial { get; set; }
    }
}
