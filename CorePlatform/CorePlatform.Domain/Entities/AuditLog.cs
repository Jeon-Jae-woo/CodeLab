using System;

namespace CorePlatform.Domain.Entities
{
    public enum AuditAction { Create, Update, Delete, Approve, Reject, Login, Logout, Export, ApiCall, SystemEvent }
    public enum AuditTarget { Payment, Refund, Settlement, Merchant, ApiKey, User, Config, Batch }

    public class AuditLog
    {
        public long LogId { get; set; }
        public AuditAction Action { get; set; }
        public AuditTarget Target { get; set; }
        public string TargetId { get; set; }
        public string ActorId { get; set; }
        public string ActorType { get; set; }
        public string IpAddress { get; set; }
        public string UserAgent { get; set; }
        public string BeforeValue { get; set; }
        public string AfterValue { get; set; }
        public string Description { get; set; }
        public bool IsSuccess { get; set; }
        public string ErrorMessage { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CorrelationId { get; set; }
        public string SessionId { get; set; }
    }
}
