using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Database;
using Dapper;

namespace CorePlatform.Repository
{
    /// <summary>
    /// 알림 메시지 데이터 액세스
    /// SP: UP_NTF_MSG_GET / UP_NTF_MSG_INS / UP_NTF_MSG_UPD / UP_NTF_MSG_LST
    ///     UP_NTF_MSG_RTY / UP_NTF_MSG_SKP / UP_NTF_MSG_SUM
    /// </summary>
    public class NotificationRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_GET     = "UP_NTF_MSG_GET";
        private const string SP_INSERT  = "UP_NTF_MSG_INS";
        private const string SP_UPDATE  = "UP_NTF_MSG_UPD";
        private const string SP_LIST    = "UP_NTF_MSG_LST";
        private const string SP_RETRY   = "UP_NTF_MSG_RTY";
        private const string SP_SKIP    = "UP_NTF_MSG_SKP";
        private const string SP_SUMMARY = "UP_NTF_MSG_SUM";

        public NotificationRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        public Notification GetById(long notifId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Notification>(
                SP_GET,
                new { NOTIF_ID = notifId },
                commandType: CommandType.StoredProcedure
            );
        }

        public long Insert(Notification notification)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@TYPE", notification.Type.ToString());
            p.Add("@EVENT", notification.Event.ToString());
            p.Add("@MERCHANT_ID", notification.MerchantId);
            p.Add("@RECIPIENT_ADDRESS", notification.RecipientAddress);
            p.Add("@SUBJECT", notification.Subject);
            p.Add("@BODY", notification.Body);
            p.Add("@PAYLOAD", notification.Payload);
            p.Add("@MAX_RETRY", notification.MaxRetry);
            p.Add("@SCHEDULED_AT", notification.ScheduledAt);
            p.Add("@CORRELATION_ID", notification.CorrelationId);
            p.Add("@NOTIF_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_INSERT, p, commandType: CommandType.StoredProcedure);
            return p.Get<long>("@NOTIF_ID");
        }

        public bool MarkSent(long notifId)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_UPDATE,
                new { NOTIF_ID = notifId, STATUS = "Sent", SENT_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        public bool MarkFailed(long notifId, string errorMessage)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand(SP_UPDATE, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@NOTIF_ID", notifId);
            cmd.Parameters.AddWithValue("@STATUS", "Failed");
            cmd.Parameters.AddWithValue("@LAST_ERROR_MESSAGE", errorMessage);
            cmd.Parameters.AddWithValue("@UPDATED_AT", DateTime.UtcNow);
            return cmd.ExecuteNonQuery() > 0;
        }

        public IEnumerable<Notification> ListPending(int batchSize = 100)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Notification>(
                SP_LIST,
                new { STATUS = "Pending", BATCH_SIZE = batchSize, SCHEDULED_BEFORE = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<Notification> ListRetryable(int maxRetry, int batchSize = 50)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Notification>(
                SP_LIST,
                new { STATUS = "Retrying", MAX_RETRY = maxRetry, BATCH_SIZE = batchSize },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool ScheduleRetry(long notifId, DateTime retryAt)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_RETRY,
                new { NOTIF_ID = notifId, RETRY_AT = retryAt, UPDATED_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        public bool Skip(long notifId, string reason)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_SKIP,
                new { NOTIF_ID = notifId, REASON = reason, SKIPPED_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        public NotificationSummary GetSummary(string merchantId, DateTime from, DateTime to)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<NotificationSummary>(
                SP_SUMMARY,
                new { MERCHANT_ID = merchantId, DATE_FROM = from, DATE_TO = to },
                commandType: CommandType.StoredProcedure
            );
        }
    }

    public class NotificationSummary
    {
        public int TotalCount { get; set; }
        public int SentCount { get; set; }
        public int FailedCount { get; set; }
        public int SkippedCount { get; set; }
        public int PendingCount { get; set; }
        public double SuccessRate { get; set; }
    }
}
