using System;

namespace CorePlatform.Domain.Entities
{
    public enum MerchantStatus { Active, Inactive, Suspended, Restricted, Pending, Rejected, Dormant, PendingVerification }
    public enum BusinessType { Individual, Corporation, PublicInstitution, NonProfit, Foreign }
    public enum RiskGrade { Low, Medium, High, VeryHigh, Blacklist }

    public class Merchant
    {
        public string MerchantId { get; set; }
        public string MerchantName { get; set; }
        public BusinessType BusinessType { get; set; }
        public string BusinessRegNo { get; set; }
        public string RepresentativeName { get; set; }
        public string BusinessCategory { get; set; }
        public string BusinessItem { get; set; }
        public MerchantStatus Status { get; set; }
        public RiskGrade RiskGrade { get; set; }
        public decimal DailyLimit { get; set; }
        public decimal MonthlyLimit { get; set; }
        public decimal SingleTxLimit { get; set; }
        public decimal FeeRate { get; set; }
        public string SettleBankCode { get; set; }
        public string SettleAccountNo { get; set; }
        public string SettleAccountHolder { get; set; }
        public string SettleCycle { get; set; }
        public bool IsInternationalEnabled { get; set; }
        public bool IsRecurringEnabled { get; set; }
        public string ContactEmail { get; set; }
        public string ContactPhone { get; set; }
        public string WebhookUrl { get; set; }
        public string ApiKey { get; set; }
        public DateTime RegisteredAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? SuspendedAt { get; set; }
        public string SuspendReason { get; set; }
        public string ApprovedBy { get; set; }

        // MerchantRepository 매핑 별칭
        public string BusinessName { get => MerchantName; set => MerchantName = value; }
        public string BusinessRegistrationNo { get => BusinessRegNo; set => BusinessRegNo = value; }
        public string Email { get => ContactEmail; set => ContactEmail = value; }
        public string Phone { get => ContactPhone; set => ContactPhone = value; }
        public string Category { get => BusinessCategory; set => BusinessCategory = value; }
        public string SettlementCycle { get => SettleCycle; set => SettleCycle = value; }
        public string BankCode { get => SettleBankCode; set => SettleBankCode = value; }
        public string BankAccount { get => SettleAccountNo; set => SettleAccountNo = value; }
    }

    public class MerchantApiKey
    {
        public long KeyId { get; set; }
        public string MerchantId { get; set; }
        public string ApiKey { get; set; }
        public string SecretKey { get; set; }
        public bool IsActive { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string IssuedBy { get; set; }
    }

    public class MerchantLimit
    {
        public long LimitId { get; set; }
        public string MerchantId { get; set; }
        public decimal DailyLimit { get; set; }
        public decimal MonthlyLimit { get; set; }
        public decimal SingleTxLimit { get; set; }
        public decimal CurrentDailyUsage { get; set; }
        public decimal CurrentMonthlyUsage { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string UpdatedBy { get; set; }
    }

    /// <summary>API 키 엔티티 — 가맹점 인증에 사용</summary>
    public class ApiKey
    {
        public long KeyId { get; set; }
        public string MerchantId { get; set; }
        public string KeyHash { get; set; }
        public string KeyPrefix { get; set; }
        public string Status { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string RevokedBy { get; set; }
        public string RevokeReason { get; set; }
    }

    /// <summary>가맹점 상태 변경 이력</summary>
    public class MerchantStatusHistory
    {
        public long HistoryId { get; set; }
        public string MerchantId { get; set; }
        public MerchantStatus CurrentStatus { get; set; }
        public MerchantStatus PreviousStatus { get; set; }
        public string Reason { get; set; }
        public string ChangedBy { get; set; }
        public DateTime ChangedAt { get; set; }
    }
}
