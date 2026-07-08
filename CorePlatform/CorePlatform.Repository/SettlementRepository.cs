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
    /// 정산 데이터 액세스 — 월별/일별 정산 SP 분리 운영
    /// SP: UP_STL_MM_CAL / UP_STL_MM_GET / UP_STL_MM_LST / UP_STL_MM_UPD
    ///     UP_STL_DY_CAL / UP_STL_DY_GET / UP_STL_DY_LST / UP_STL_DY_CLO
    /// </summary>
    public class SettlementRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_MONTHLY_CALC = "UP_STL_MM_CAL";
        private const string SP_MONTHLY_GET  = "UP_STL_MM_GET";
        private const string SP_MONTHLY_LIST = "UP_STL_MM_LST";
        private const string SP_MONTHLY_UPD  = "UP_STL_MM_UPD";
        private const string SP_DAILY_CALC   = "UP_STL_DY_CAL";
        private const string SP_DAILY_GET    = "UP_STL_DY_GET";
        private const string SP_DAILY_LIST   = "UP_STL_DY_LST";
        private const string SP_DAILY_CLOSE  = "UP_STL_DY_CLO";

        public SettlementRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        // ─── 월별 정산 ───────────────────────────────────────────────────────────

        public Settlement CalculateMonthly(string merchantId, int year, int month)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@MERCHANT_ID", merchantId);
            p.Add("@YEAR", year);
            p.Add("@MONTH", month);
            p.Add("@STL_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_MONTHLY_CALC, p, commandType: CommandType.StoredProcedure);
            var stlId = p.Get<long>("@STL_ID");
            return GetMonthlyById(stlId);
        }

        public Settlement GetMonthlyById(long settlementId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Settlement>(
                SP_MONTHLY_GET,
                new { STL_ID = settlementId, STL_TYPE = "MONTHLY" },
                commandType: CommandType.StoredProcedure
            );
        }

        public Settlement GetMonthly(string merchantId, int year, int month)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Settlement>(
                SP_MONTHLY_GET,
                new { MERCHANT_ID = merchantId, YEAR = year, MONTH = month, STL_TYPE = "MONTHLY" },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<Settlement> ListMonthly(string merchantId, int fromYear, int fromMonth,
            int toYear, int toMonth, SettlementStatus? status = null)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Settlement>(
                SP_MONTHLY_LIST,
                new
                {
                    MERCHANT_ID = merchantId,
                    FROM_YEAR = fromYear,
                    FROM_MONTH = fromMonth,
                    TO_YEAR = toYear,
                    TO_MONTH = toMonth,
                    STATUS = status?.ToString()
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool UpdateMonthlyStatus(long settlementId, SettlementStatus status,
            string approvedBy = null, string rejectionReason = null)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand(SP_MONTHLY_UPD, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@STL_ID", settlementId);
            cmd.Parameters.AddWithValue("@STATUS", status.ToString());
            cmd.Parameters.AddWithValue("@APPROVED_BY", (object)approvedBy ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@REJECTION_REASON", (object)rejectionReason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@UPDATED_AT", DateTime.UtcNow);

            return cmd.ExecuteNonQuery() > 0;
        }

        // ─── 일별 정산 ───────────────────────────────────────────────────────────

        public Settlement CalculateDaily(string merchantId, DateTime date)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@MERCHANT_ID", merchantId);
            p.Add("@DATE", date.Date);
            p.Add("@STL_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_DAILY_CALC, p, commandType: CommandType.StoredProcedure);
            var stlId = p.Get<long>("@STL_ID");
            return GetDailyById(stlId);
        }

        public Settlement GetDailyById(long settlementId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Settlement>(
                SP_DAILY_GET,
                new { STL_ID = settlementId, STL_TYPE = "DAILY" },
                commandType: CommandType.StoredProcedure
            );
        }

        public Settlement GetDaily(string merchantId, DateTime date)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Settlement>(
                SP_DAILY_GET,
                new { MERCHANT_ID = merchantId, DATE = date.Date, STL_TYPE = "DAILY" },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<Settlement> ListDaily(string merchantId, DateTime from, DateTime to)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Settlement>(
                SP_DAILY_LIST,
                new { MERCHANT_ID = merchantId, DATE_FROM = from.Date, DATE_TO = to.Date },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool CloseDaily(string merchantId, DateTime date, string closedBy)
        {
            using var conn = _dbManager.CreateConnection();
            var affected = conn.Execute(
                SP_DAILY_CLOSE,
                new { MERCHANT_ID = merchantId, DATE = date.Date, CLOSED_BY = closedBy, CLOSED_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            );
            return affected > 0;
        }
    }
}
