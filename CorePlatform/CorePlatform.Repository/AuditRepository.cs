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
    /// 감사 로그 데이터 액세스 — Append-Only 원칙 (UPDATE/DELETE 금지)
    /// SP: UP_AUD_LOG_INS / UP_AUD_LOG_GET / UP_AUD_LOG_LST / UP_AUD_LOG_SRC / UP_AUD_LOG_EXP
    /// </summary>
    public class AuditRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_INSERT  = "UP_AUD_LOG_INS";
        private const string SP_GET     = "UP_AUD_LOG_GET";
        private const string SP_LIST    = "UP_AUD_LOG_LST";
        private const string SP_SEARCH  = "UP_AUD_LOG_SRC";
        private const string SP_EXPORT  = "UP_AUD_LOG_EXP";

        public AuditRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        /// <summary>감사 로그 단건 기록 — 모든 변경 이벤트는 반드시 이 메서드를 통해 기록</summary>
        public long Insert(AuditLog log)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@ACTION", log.Action.ToString());
            p.Add("@TARGET", log.Target.ToString());
            p.Add("@TARGET_ID", log.TargetId);
            p.Add("@ACTOR_ID", log.ActorId);
            p.Add("@ACTOR_TYPE", log.ActorType);
            p.Add("@IP_ADDRESS", log.IpAddress);
            p.Add("@USER_AGENT", log.UserAgent);
            p.Add("@BEFORE_VALUE", log.BeforeValue);
            p.Add("@AFTER_VALUE", log.AfterValue);
            p.Add("@DESCRIPTION", log.Description);
            p.Add("@IS_SUCCESS", log.IsSuccess);
            p.Add("@ERROR_MESSAGE", log.ErrorMessage);
            p.Add("@CORRELATION_ID", log.CorrelationId);
            p.Add("@SESSION_ID", log.SessionId);
            p.Add("@CREATED_AT", log.CreatedAt == default ? DateTime.UtcNow : log.CreatedAt);
            p.Add("@LOG_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_INSERT, p, commandType: CommandType.StoredProcedure);
            return p.Get<long>("@LOG_ID");
        }

        public AuditLog GetById(long logId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<AuditLog>(
                SP_GET,
                new { LOG_ID = logId },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<AuditLog> List(string actorId = null, AuditTarget? target = null,
            string targetId = null, DateTime? from = null, DateTime? to = null,
            bool? isSuccess = null, int page = 1, int pageSize = 100)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<AuditLog>(
                SP_LIST,
                new
                {
                    ACTOR_ID = actorId,
                    TARGET = target?.ToString(),
                    TARGET_ID = targetId,
                    DATE_FROM = from,
                    DATE_TO = to,
                    IS_SUCCESS = isSuccess,
                    PAGE_NO = page,
                    PAGE_SIZE = pageSize
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<AuditLog> SearchByCorrelation(string correlationId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<AuditLog>(
                SP_SEARCH,
                new { CORRELATION_ID = correlationId, SEARCH_TYPE = "CORRELATION" },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<AuditLog> SearchByTarget(AuditTarget target, string targetId,
            DateTime from, DateTime to)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            var cmd = new SqlCommand(SP_SEARCH, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@TARGET", target.ToString());
            cmd.Parameters.AddWithValue("@TARGET_ID", targetId);
            cmd.Parameters.AddWithValue("@DATE_FROM", from);
            cmd.Parameters.AddWithValue("@DATE_TO", to);
            cmd.Parameters.AddWithValue("@SEARCH_TYPE", "TARGET");

            var results = new List<AuditLog>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new AuditLog
                {
                    LogId = reader.GetInt64(reader.GetOrdinal("LOG_ID")),
                    Action = Enum.Parse<AuditAction>(reader.GetString(reader.GetOrdinal("ACTION"))),
                    Target = Enum.Parse<AuditTarget>(reader.GetString(reader.GetOrdinal("TARGET"))),
                    TargetId = reader.GetString(reader.GetOrdinal("TARGET_ID")),
                    ActorId = reader.GetString(reader.GetOrdinal("ACTOR_ID")),
                    IsSuccess = reader.GetBoolean(reader.GetOrdinal("IS_SUCCESS")),
                    CreatedAt = reader.GetDateTime(reader.GetOrdinal("CREATED_AT")),
                    CorrelationId = reader.IsDBNull(reader.GetOrdinal("CORRELATION_ID")) ? null
                        : reader.GetString(reader.GetOrdinal("CORRELATION_ID"))
                });
            }
            return results;
        }

        public IEnumerable<AuditLog> ExportForPeriod(DateTime from, DateTime to,
            string merchantId = null, string exportFormat = "JSON")
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<AuditLog>(
                SP_EXPORT,
                new { DATE_FROM = from, DATE_TO = to, MERCHANT_ID = merchantId, FORMAT = exportFormat },
                commandType: CommandType.StoredProcedure
            );
        }
    }
}
