using System;

namespace CorePlatform.Domain.Entities
{
    public enum PaymentStatus { Pending, Processing, Authorized, Captured, Success, Cancelled, Failed, Refunded, PartialRefunded }
    public enum PaymentMethod { Card, VirtualAccount, Transfer, Mobile, Point }
    public enum CardType { Credit, Debit, Corporate, Prepaid, Gift }

    public class Payment
    {
        public long PaymentId { get; set; }
        public string OrderId { get; set; }
        public string MerchantId { get; set; }
        public decimal Amount { get; set; }
        public decimal TaxAmount { get; set; }
        public string Currency { get; set; }
        public PaymentStatus Status { get; set; }
        public PaymentMethod Method { get; set; }
        public CardType CardType { get; set; }
        public string CardNumber { get; set; }
        public string CardHolder { get; set; }
        public string CardExpiry { get; set; }
        public string AuthCode { get; set; }
        public string TxId { get; set; }
        public string BankCode { get; set; }
        public string CountryCode { get; set; }
        public bool IsInternational { get; set; }
        public bool IsRecurring { get; set; }
        public int RetryCount { get; set; }
        public string IpAddress { get; set; }
        public string UserAgent { get; set; }
        public string DeviceId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? CapturedAt { get; set; }
        public string CreatedBy { get; set; }
        public string Remark { get; set; }
        public bool IsFraudSuspect { get; set; }
        public string FraudScore { get; set; }

        // 서비스 레이어 매핑 별칭
        public long TxId { get => PaymentId; set => PaymentId = value; }
        public string CardNumberMasked { get; set; }
        public string CardTypeCode { get; set; }
        public int Installment { get; set; }
        public string Channel { get; set; }
        public string CorrelationId { get; set; }
        public string PgTxId { get; set; }
        public string ErrorCode { get; set; }
    }
}
