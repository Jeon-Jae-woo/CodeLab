using System;

namespace CorePlatform.Domain.Entities
{
    public enum NotificationType { Email, SMS, Webhook, Push, Slack }
    public enum NotificationStatus { Pending, Sent, Failed, Skipped, Retrying }
    public enum NotificationEvent
    {
        PaymentSuccess, PaymentFailed, RefundRequested, RefundApproved, RefundCompleted,
        SettlementCompleted, SettlementFailed, FraudDetected, MerchantSuspended,
        ApiKeyIssued, ApiKeyRevoked, LimitExceeded, BatchCompleted
    }

    public class Notification
    {
        public long NotifId { get; set; }
        public NotificationType Type { get; set; }
        public NotificationEvent Event { get; set; }
        public NotificationStatus Status { get; set; }
        public string MerchantId { get; set; }
        public string RecipientAddress { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public string Payload { get; set; }
        public int RetryCount { get; set; }
        public int MaxRetry { get; set; }
        public string LastErrorMessage { get; set; }
        public DateTime ScheduledAt { get; set; }
        public DateTime? SentAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public string CorrelationId { get; set; }
    }
}
