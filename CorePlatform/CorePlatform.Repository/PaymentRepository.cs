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
    /// 결제 트랜잭션 데이터 액세스 — SP 전용, 직접 SQL 금지
    /// SP: UP_PAY_TX_GET / UP_PAY_TX_INS / UP_PAY_TX_UPD / UP_PAY_TX_LST / UP_PAY_TX_CNL
    /// </summary>
    public class PaymentRepository
    {
        private readonly DbConnectionManager _dbManager;

        public PaymentRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        public Payment GetById(long txId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            var cmd = new SqlCommand("UP_PAY_TX_GET", (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@TX_ID", txId);
            cmd.Parameters.AddWithValue("@SEARCH_TYPE", "ID");

            using var reader = cmd.ExecuteReader();
            return reader.Read() ? MapPayment(reader) : null;
        }

        public Payment GetByOrderId(string orderId, string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Payment>(
                "UP_PAY_TX_GET",
                new { ORDER_ID = orderId, MERCHANT_ID = merchantId, SEARCH_TYPE = "ORDER" },
                commandType: CommandType.StoredProcedure
            );
        }

        public long Insert(Payment payment)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@MERCHANT_ID", payment.MerchantId);
            p.Add("@ORDER_ID", payment.OrderId);
            p.Add("@AMOUNT", payment.Amount);
            p.Add("@CURRENCY", payment.Currency);
            p.Add("@CARD_NUMBER", payment.CardNumberMasked);
            p.Add("@CARD_TYPE", payment.CardType);
            p.Add("@INSTALLMENT", payment.Installment);
            p.Add("@STATUS", payment.Status.ToString());
            p.Add("@CHANNEL", payment.Channel);
            p.Add("@IP_ADDRESS", payment.IpAddress);
            p.Add("@CORRELATION_ID", payment.CorrelationId);
            p.Add("@TX_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute("UP_PAY_TX_INS", p, commandType: CommandType.StoredProcedure);
            return p.Get<long>("@TX_ID");
        }

        public bool UpdateStatus(long txId, PaymentStatus status, string pgTxId = null, string errorCode = null)
        {
            using var conn = _dbManager.CreateConnection();
            var affected = conn.Execute(
                "UP_PAY_TX_UPD",
                new
                {
                    TX_ID = txId,
                    STATUS = status.ToString(),
                    PG_TX_ID = pgTxId,
                    ERROR_CODE = errorCode,
                    UPDATED_AT = DateTime.UtcNow
                },
                commandType: CommandType.StoredProcedure
            );
            return affected > 0;
        }

        public IEnumerable<Payment> List(string merchantId, DateTime from, DateTime to,
            PaymentStatus? status = null, int page = 1, int pageSize = 50)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Payment>(
                "UP_PAY_TX_LST",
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

        public bool Cancel(long txId, string reason, string cancelledBy, decimal cancelAmount)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand("UP_PAY_TX_CNL", (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@TX_ID", txId);
            cmd.Parameters.AddWithValue("@CANCEL_REASON", reason);
            cmd.Parameters.AddWithValue("@CANCELLED_BY", cancelledBy);
            cmd.Parameters.AddWithValue("@CANCEL_AMOUNT", cancelAmount);
            cmd.Parameters.AddWithValue("@CANCELLED_AT", DateTime.UtcNow);

            var resultParam = cmd.Parameters.Add("@RESULT", SqlDbType.Int);
            resultParam.Direction = ParameterDirection.Output;

            cmd.ExecuteNonQuery();
            return (int)resultParam.Value == 1;
        }

        public int GetTodayTransactionCount(string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            var today = DateTime.UtcNow.Date;
            return conn.ExecuteScalar<int>(
                "UP_PAY_TX_LST",
                new
                {
                    MERCHANT_ID = merchantId,
                    DATE_FROM = today,
                    DATE_TO = today.AddDays(1),
                    COUNT_ONLY = 1
                },
                commandType: CommandType.StoredProcedure
            );
        }

        private static Payment MapPayment(IDataReader reader)
        {
            return new Payment
            {
                TxId = reader.GetInt64(reader.GetOrdinal("TX_ID")),
                MerchantId = reader.GetString(reader.GetOrdinal("MERCHANT_ID")),
                OrderId = reader.GetString(reader.GetOrdinal("ORDER_ID")),
                Amount = reader.GetDecimal(reader.GetOrdinal("AMOUNT")),
                Currency = reader.GetString(reader.GetOrdinal("CURRENCY")),
                Status = Enum.Parse<PaymentStatus>(reader.GetString(reader.GetOrdinal("STATUS"))),
                CreatedAt = reader.GetDateTime(reader.GetOrdinal("CREATED_AT"))
            };
        }
    }
}
