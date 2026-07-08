using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using PayCore.Domain;

namespace PayCore.Repository
{
    public class PaymentRepository
    {
        private readonly string _connStr;

        public PaymentRepository(string connectionString)
        {
            _connStr = connectionString;
        }

        public Payment GetByPaymentKey(string paymentKey)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_NT_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", paymentKey);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return MapPayment(reader);
                }
            }
        }

        public List<Payment> GetByMerchant(string merchantId, DateTime from, DateTime to)
        {
            var list = new List<Payment>();
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_HIST_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@FromDt", from);
                cmd.Parameters.AddWithValue("@ToDt", to);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                        list.Add(MapPayment(reader));
                }
            }
            return list;
        }

        public bool Insert(Payment payment)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_NT_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", payment.PaymentKey);
                cmd.Parameters.AddWithValue("@OrderNo", payment.OrderNo);
                cmd.Parameters.AddWithValue("@MerchantId", payment.MerchantId);
                cmd.Parameters.AddWithValue("@Amount", payment.Amount);
                cmd.Parameters.AddWithValue("@VatAmount", payment.VatAmount);
                cmd.Parameters.AddWithValue("@Method", (int)payment.Method);
                cmd.Parameters.AddWithValue("@Status", (int)payment.Status);
                cmd.Parameters.AddWithValue("@GoodsName", payment.GoodsName);
                cmd.Parameters.AddWithValue("@BuyerName", payment.BuyerName ?? string.Empty);
                cmd.Parameters.AddWithValue("@BuyerEmail", payment.BuyerEmail ?? string.Empty);
                cmd.Parameters.AddWithValue("@IpAddress", payment.IpAddress ?? string.Empty);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool UpdateStatus(string paymentKey, PaymentStatus status, string approvalNo = null)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_NT_UPD", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", paymentKey);
                cmd.Parameters.AddWithValue("@Status", (int)status);
                cmd.Parameters.AddWithValue("@ApprovalNo", (object)approvalNo ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.Now);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool InsertApproval(string paymentKey, string approvalNo, long amount, string cardCode)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_APPR_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", paymentKey);
                cmd.Parameters.AddWithValue("@ApprovalNo", approvalNo);
                cmd.Parameters.AddWithValue("@Amount", amount);
                cmd.Parameters.AddWithValue("@CardCode", cardCode);
                cmd.Parameters.AddWithValue("@ApprovedAt", DateTime.Now);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public Payment GetApprovalInfo(string paymentKey)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_PAY_APPR_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@PaymentKey", paymentKey);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return MapPayment(reader);
                }
            }
        }

        private Payment MapPayment(SqlDataReader reader)
        {
            return new Payment
            {
                PaymentKey = reader["PaymentKey"].ToString(),
                OrderNo = reader["OrderNo"].ToString(),
                MerchantId = reader["MerchantId"].ToString(),
                Amount = Convert.ToInt64(reader["Amount"]),
                VatAmount = Convert.ToInt64(reader["VatAmount"]),
                Method = (PaymentMethod)Convert.ToInt32(reader["Method"]),
                Status = (PaymentStatus)Convert.ToInt32(reader["Status"]),
                GoodsName = reader["GoodsName"].ToString(),
                BuyerName = reader["BuyerName"].ToString(),
                CreatedAt = Convert.ToDateTime(reader["CreatedAt"])
            };
        }
    }
}
