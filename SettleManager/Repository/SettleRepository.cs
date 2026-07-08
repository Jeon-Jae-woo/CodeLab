using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using SettleManager.Domain;

namespace SettleManager.Repository
{
    public class SettleRepository
    {
        private readonly string _connStr;

        public SettleRepository(string connectionString)
        {
            _connStr = connectionString;
        }

        public Settlement GetBySettleNo(string settleNo)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_MM_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SettleNo", settleNo);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return MapSettlement(reader);
                }
            }
        }

        public List<Settlement> GetByMerchant(string merchantId, DateTime from, DateTime to)
        {
            var list = new List<Settlement>();
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_MM_LST", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@FromDt", from);
                cmd.Parameters.AddWithValue("@ToDt", to);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                        list.Add(MapSettlement(reader));
                }
            }
            return list;
        }

        public long Insert(Settlement settle)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_MM_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SettleNo", settle.SettleNo);
                cmd.Parameters.AddWithValue("@MerchantId", settle.MerchantId);
                cmd.Parameters.AddWithValue("@SettleType", (int)settle.SettleType);
                cmd.Parameters.AddWithValue("@SettleDate", settle.SettleDate);
                cmd.Parameters.AddWithValue("@TotalAmount", settle.TotalAmount);
                cmd.Parameters.AddWithValue("@FeeAmount", settle.FeeAmount);
                cmd.Parameters.AddWithValue("@VatAmount", settle.VatAmount);
                cmd.Parameters.AddWithValue("@NetAmount", settle.NetAmount);
                cmd.Parameters.AddWithValue("@Status", (int)settle.Status);
                cmd.Parameters.AddWithValue("@BankCode", settle.BankCode ?? string.Empty);
                cmd.Parameters.AddWithValue("@AccountNo", settle.AccountNo ?? string.Empty);
                cmd.Parameters.AddWithValue("@AccountHolder", settle.AccountHolder ?? string.Empty);
                var outParam = new SqlParameter("@NewId", SqlDbType.BigInt) { Direction = ParameterDirection.Output };
                cmd.Parameters.Add(outParam);
                conn.Open();
                cmd.ExecuteNonQuery();
                return Convert.ToInt64(outParam.Value);
            }
        }

        public bool UpdateStatus(string settleNo, SettleStatus status)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_MM_UPD", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SettleNo", settleNo);
                cmd.Parameters.AddWithValue("@Status", (int)status);
                cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.Now);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public List<SettleDetail> GetDetails(long settleId)
        {
            var list = new List<SettleDetail>();
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_DT_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SettleId", settleId);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new SettleDetail
                        {
                            DetailId = Convert.ToInt64(reader["DetailId"]),
                            SettleId = Convert.ToInt64(reader["SettleId"]),
                            PaymentKey = reader["PaymentKey"].ToString(),
                            Amount = Convert.ToInt64(reader["Amount"]),
                            FeeAmount = Convert.ToInt64(reader["FeeAmount"]),
                            ApprovedAt = Convert.ToDateTime(reader["ApprovedAt"])
                        });
                    }
                }
            }
            return list;
        }

        public bool InsertDetail(SettleDetail detail)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_DT_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@SettleId", detail.SettleId);
                cmd.Parameters.AddWithValue("@PaymentKey", detail.PaymentKey);
                cmd.Parameters.AddWithValue("@Amount", detail.Amount);
                cmd.Parameters.AddWithValue("@FeeAmount", detail.FeeAmount);
                cmd.Parameters.AddWithValue("@ApprovedAt", detail.ApprovedAt);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public DailySettleSummary GetDailySummary(string merchantId, DateTime settleDate)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_DY_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@SettleDate", settleDate.Date);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new DailySettleSummary
                    {
                        MerchantId = reader["MerchantId"].ToString(),
                        SettleDate = Convert.ToDateTime(reader["SettleDate"]),
                        TxCount = Convert.ToInt32(reader["TxCount"]),
                        TotalAmount = Convert.ToInt64(reader["TotalAmount"]),
                        TotalFee = Convert.ToInt64(reader["TotalFee"]),
                        NetAmount = Convert.ToInt64(reader["NetAmount"])
                    };
                }
            }
        }

        public bool UpsertDailySummary(DailySettleSummary summary)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_STL_DY_UPD", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", summary.MerchantId);
                cmd.Parameters.AddWithValue("@SettleDate", summary.SettleDate.Date);
                cmd.Parameters.AddWithValue("@TxCount", summary.TxCount);
                cmd.Parameters.AddWithValue("@TotalAmount", summary.TotalAmount);
                cmd.Parameters.AddWithValue("@TotalFee", summary.TotalFee);
                cmd.Parameters.AddWithValue("@NetAmount", summary.NetAmount);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        private Settlement MapSettlement(SqlDataReader reader)
        {
            return new Settlement
            {
                SettleId = Convert.ToInt64(reader["SettleId"]),
                SettleNo = reader["SettleNo"].ToString(),
                MerchantId = reader["MerchantId"].ToString(),
                SettleType = (SettleType)Convert.ToInt32(reader["SettleType"]),
                SettleDate = Convert.ToDateTime(reader["SettleDate"]),
                TotalAmount = Convert.ToInt64(reader["TotalAmount"]),
                FeeAmount = Convert.ToInt64(reader["FeeAmount"]),
                VatAmount = Convert.ToInt64(reader["VatAmount"]),
                NetAmount = Convert.ToInt64(reader["NetAmount"]),
                Status = (SettleStatus)Convert.ToInt32(reader["Status"]),
                CreatedAt = Convert.ToDateTime(reader["CreatedAt"])
            };
        }
    }
}
