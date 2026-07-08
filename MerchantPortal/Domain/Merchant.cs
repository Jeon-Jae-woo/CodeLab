using System;

namespace MerchantPortal.Domain
{
    public enum MerchantStatus
    {
        Pending = 0,
        Active = 1,
        Suspended = 2,
        Terminated = 3
    }

    public enum BusinessType
    {
        Individual = 1,
        Corporation = 2
    }

    public class Merchant
    {
        public string MerchantId { get; set; }
        public string MerchantName { get; set; }
        public BusinessType BusinessType { get; set; }
        public string BusinessNo { get; set; }
        public string RepName { get; set; }
        public string Address { get; set; }
        public string Phone { get; set; }
        public string Email { get; set; }
        public MerchantStatus Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public string CategoryCode { get; set; }
        public long DailyLimit { get; set; }
        public long MonthlyLimit { get; set; }
    }

    public class MerchantApiKey
    {
        public string MerchantId { get; set; }
        public string ApiKey { get; set; }
        public string SecretKey { get; set; }
        public bool IsActive { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTime? ExpiredAt { get; set; }
    }

    public class MerchantResult
    {
        public bool IsSuccess { get; set; }
        public string ResultCode { get; set; }
        public string ResultMessage { get; set; }
        public string MerchantId { get; set; }
        public MerchantApiKey ApiKey { get; set; }
    }
}
