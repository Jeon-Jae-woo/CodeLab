using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CorePlatform.Domain.Entities;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 알림 발송 서비스 — 이벤트 기반 비동기 발송 (CC≈8)
    /// 채널: Email / SMS / Webhook / Slack
    /// </summary>
    public class NotificationService
    {
        private readonly NotificationRepository _notifRepo;
        private readonly MerchantRepository _merchantRepo;
        private readonly AuditRepository _auditRepo;

        private static readonly Dictionary<NotificationEvent, int> MaxRetryConfig = new()
        {
            { NotificationEvent.PaymentSuccess, 3 },
            { NotificationEvent.PaymentFailed, 3 },
            { NotificationEvent.RefundRequested, 5 },
            { NotificationEvent.RefundApproved, 3 },
            { NotificationEvent.RefundCompleted, 3 },
            { NotificationEvent.SettlementCompleted, 5 },
            { NotificationEvent.SettlementFailed, 5 },
            { NotificationEvent.FraudDetected, 1 },
            { NotificationEvent.MerchantSuspended, 1 },
            { NotificationEvent.ApiKeyIssued, 3 },
            { NotificationEvent.ApiKeyRevoked, 1 },
            { NotificationEvent.LimitExceeded, 3 },
            { NotificationEvent.BatchCompleted, 2 }
        };

        public NotificationService(
            NotificationRepository notifRepo,
            MerchantRepository merchantRepo,
            AuditRepository auditRepo)
        {
            _notifRepo = notifRepo;
            _merchantRepo = merchantRepo;
            _auditRepo = auditRepo;
        }

        public void SendAsync(string merchantId, NotificationEvent @event, string payload)
        {
            var merchant = _merchantRepo.GetById(merchantId);
            if (merchant == null) return;

            var channels = DetermineChannels(@event, merchant);
            foreach (var channel in channels)
            {
                EnqueueNotification(merchantId, @event, channel, merchant.Email, payload);
            }
        }

        public void ProcessPendingNotifications(int batchSize = 100)
        {
            var pending = _notifRepo.ListPending(batchSize);
            foreach (var notif in pending)
            {
                TrySendNotification(notif);
            }
        }

        public void RetryFailedNotifications(int batchSize = 50)
        {
            var retryable = _notifRepo.ListRetryable(5, batchSize);
            foreach (var notif in retryable)
            {
                if (notif.RetryCount >= notif.MaxRetry)
                {
                    _notifRepo.Skip(notif.NotifId, "최대 재시도 횟수 초과");
                    continue;
                }
                TrySendNotification(notif);
            }
        }

        private void TrySendNotification(Notification notif)
        {
            try
            {
                var success = notif.Type switch
                {
                    NotificationType.Email => SendEmail(notif),
                    NotificationType.SMS => SendSms(notif),
                    NotificationType.Webhook => SendWebhook(notif),
                    NotificationType.Slack => SendSlack(notif),
                    _ => false
                };

                if (success)
                    _notifRepo.MarkSent(notif.NotifId);
                else
                    ScheduleRetry(notif);
            }
            catch (Exception ex)
            {
                _notifRepo.MarkFailed(notif.NotifId, ex.Message);
                ScheduleRetry(notif);
            }
        }

        private void EnqueueNotification(string merchantId, NotificationEvent @event,
            NotificationType channel, string recipient, string payload)
        {
            var maxRetry = MaxRetryConfig.GetValueOrDefault(@event, 3);
            var notif = new Notification
            {
                Type = channel,
                Event = @event,
                MerchantId = merchantId,
                RecipientAddress = recipient,
                Subject = BuildSubject(@event),
                Body = BuildBody(@event, payload),
                Payload = payload,
                MaxRetry = maxRetry,
                ScheduledAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                CorrelationId = Guid.NewGuid().ToString("N")
            };
            _notifRepo.Insert(notif);
        }

        private void ScheduleRetry(Notification notif)
        {
            if (notif.RetryCount >= notif.MaxRetry)
            {
                _notifRepo.Skip(notif.NotifId, "최대 재시도 횟수 초과");
                return;
            }
            // 지수 백오프: 2^retry 분 후 재시도
            var delay = TimeSpan.FromMinutes(Math.Pow(2, notif.RetryCount + 1));
            _notifRepo.ScheduleRetry(notif.NotifId, DateTime.UtcNow.Add(delay));
        }

        private static List<NotificationType> DetermineChannels(NotificationEvent @event, Merchant merchant)
        {
            var channels = new List<NotificationType> { NotificationType.Email };

            if (@event == NotificationEvent.FraudDetected || @event == NotificationEvent.MerchantSuspended)
                channels.Add(NotificationType.Slack);

            if (@event == NotificationEvent.PaymentSuccess || @event == NotificationEvent.SettlementCompleted)
                channels.Add(NotificationType.Webhook);

            return channels;
        }

        private static bool SendEmail(Notification notif)
        {
            // 실제 SMTP 연동 지점 (SmtpClient 또는 SendGrid 어댑터)
            return true;
        }

        private static bool SendSms(Notification notif)
        {
            // 실제 SMS 연동 지점
            return true;
        }

        private static bool SendWebhook(Notification notif)
        {
            // 실제 HttpClient Webhook POST 지점 (HMAC 서명 필수)
            return true;
        }

        private static bool SendSlack(Notification notif)
        {
            // Slack Incoming Webhook 연동 지점
            return true;
        }

        private static string BuildSubject(NotificationEvent @event) => @event switch
        {
            NotificationEvent.PaymentSuccess => "[Payletter] 결제가 완료되었습니다",
            NotificationEvent.PaymentFailed => "[Payletter] 결제가 실패하였습니다",
            NotificationEvent.RefundRequested => "[Payletter] 환불 요청이 접수되었습니다",
            NotificationEvent.RefundApproved => "[Payletter] 환불이 승인되었습니다",
            NotificationEvent.RefundCompleted => "[Payletter] 환불이 완료되었습니다",
            NotificationEvent.SettlementCompleted => "[Payletter] 정산이 완료되었습니다",
            NotificationEvent.FraudDetected => "[Payletter][긴급] 이상 거래가 탐지되었습니다",
            NotificationEvent.MerchantSuspended => "[Payletter][긴급] 가맹점이 정지되었습니다",
            _ => $"[Payletter] {@event} 알림"
        };

        private static string BuildBody(NotificationEvent @event, string payload)
        {
            return $"이벤트: {@event}\n내용: {payload}";
        }
    }
}
