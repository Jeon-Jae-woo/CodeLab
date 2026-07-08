using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using PayCore.Domain;

namespace PayCore.Repository
{
    public class TransactionRepository
    {
        private readonly string _connStr;

        public TransactionRepository(string connectionString)
        {
            _connStr = connectionString;
        }

        public long Insert(Transaction tx)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_TX_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", tx.PaymentKey);
                cmd.Parameters.AddWithValue("@Type", (int)tx.Type);
                cmd.Parameters.AddWithValue("@Amount", tx.Amount);
                cmd.Parameters.AddWithValue("@ResultCode", tx.ResultCode);
                cmd.Parameters.AddWithValue("@ResultMessage", tx.ResultMessage ?? string.Empty);
                cmd.Parameters.AddWithValue("@PgTxId", tx.PgTxId ?? string.Empty);
                cmd.Parameters.AddWithValue("@ProcessedBy", tx.ProcessedBy ?? "SYSTEM");
                var outParam = new SqlParameter("@NewId", SqlDbType.BigInt) { Direction = ParameterDirection.Output };
                cmd.Parameters.Add(outParam);
                conn.Open();
                cmd.ExecuteNonQuery();
                return Convert.ToInt64(outParam.Value);
            }
        }

        public List<Transaction> GetByPaymentKey(string paymentKey)
        {
            var list = new List<Transaction>();
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_TX_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", paymentKey);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Transaction
                        {
                            TransactionId = Convert.ToInt64(reader["TransactionId"]),
                            PaymentKey = reader["PaymentKey"].ToString(),
                            Type = (TransactionType)Convert.ToInt32(reader["Type"]),
                            Amount = Convert.ToInt64(reader["Amount"]),
                            ResultCode = reader["ResultCode"].ToString(),
                            ResultMessage = reader["ResultMessage"].ToString(),
                            CreatedAt = Convert.ToDateTime(reader["CreatedAt"])
                        });
                    }
                }
            }
            return list;
        }

        public bool UpdatePgTxId(long txId, string pgTxId)
        {
            using (var conn = new SqlConnection(_connStr))
            {
                conn.Open();
                var cmd = new SqlCommand("UP_PAY_TX_UPD", conn);
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@TransactionId", txId);
                cmd.Parameters.AddWithValue("@PgTxId", pgTxId);
                return cmd.ExecuteNonQuery() > 0;
            }
        }
    }
}
