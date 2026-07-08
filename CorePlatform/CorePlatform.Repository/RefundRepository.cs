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
    /// 환불 데이터 액세스
    /// SP: UP_RFN_TX_GET / UP_RFN_TX_INS / UP_RFN_TX_APV / UP_RFN_TX_RJT / UP_RFN_TX_LST / UP_RFN_TX_SUM
    /// </summary>
    public class RefundRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_GET    = "UP_RFN_TX_GET";
        private const string SP_INSERT = "UP_RFN_TX_INS";
        private const string SP_APPROVE = "UP_RFN_TX_APV";
        private const string SP_REJECT  = "UP_RFN_TX_RJT";
        private const string SP_LIST    = "UP_RFN_TX_LST";
        private const string SP_SUMMARY = "UP_RFN_TX_SUM";

        public RefundRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        public Refund GetById(long refundId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Refund>(
                SP_GET,
                new { REFUND_ID = refundId },
                commandType: CommandType.StoredProcedure
            );
        }

        public Refund GetByOriginalTxId(long originalTxId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Refund>(
                SP_GET,
                new { ORIGINAL_TX_ID = originalTxId, SEARCH_TYPE = "TX" },
                commandType: CommandType.StoredProcedure
            );
        }

        public long Insert(Refund refund)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@ORIGINAL_TX_ID", refund.OriginalTxId);
            p.Add("@MERCHANT_ID", refund.MerchantId);
            p.Add("@REFUND_AMOUNT", refund.RefundAmount);
            p.Add("@REASON", refund.Reason);
            p.Add("@REQUESTED_BY", refund.RequestedBy);
            p.Add("@REFUND_ACCOUNT", refund.RefundAccount);
            p.Add("@CORRELATION_ID", refund.CorrelationId);
            p.Add("@REFUND_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_INSERT, p, commandType: CommandType.StoredProcedure);
            return p.Get<long>("@REFUND_ID");
        }

        public bool Approve(long refundId, string approvedBy, string pgRefundId)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand(SP_APPROVE, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@REFUND_ID", refundId);
            cmd.Parameters.AddWithValue("@APPROVED_BY", approvedBy);
            cmd.Parameters.AddWithValue("@PG_REFUND_ID", pgRefundId ?? string.Empty);
            cmd.Parameters.AddWithValue("@APPROVED_AT", DateTime.UtcNow);

            return cmd.ExecuteNonQuery() > 0;
        }

        public bool Reject(long refundId, string rejectedBy, string reason)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand(SP_REJECT, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@REFUND_ID", refundId);
            cmd.Parameters.AddWithValue("@REJECTED_BY", rejectedBy);
            cmd.Parameters.AddWithValue("@REJECTION_REASON", reason);
            cmd.Parameters.AddWithValue("@REJECTED_AT", DateTime.UtcNow);

            return cmd.ExecuteNonQuery() > 0;
        }

        public IEnumerable<Refund> List(string merchantId, DateTime from, DateTime to,
            RefundStatus? status = null, int page = 1, int pageSize = 50)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Refund>(
                SP_LIST,
                new
                {
                    MERCHANT_ID = merchantId,
                    DATE_FROM = from,
                    DATE_TO = to,
                    STATUS = status?.ToString(),
                    PAGE_NO = page,
                    PAGE_SIZE = pageSize
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public RefundSummary GetMonthlySummary(string merchantId, int year, int month)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<RefundSummary>(
                SP_SUMMARY,
                new { MERCHANT_ID = merchantId, YEAR = year, MONTH = month },
                commandType: CommandType.StoredProcedure
            );
        }
    }
}
