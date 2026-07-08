using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using MerchantPortal.Domain;

namespace MerchantPortal.Repository
{
    public class MerchantRepository
    {
        private readonly string _connStr;

        public MerchantRepository(string connectionString)
        {
            _connStr = connectionString;
        }

        public Merchant GetById(string merchantId)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_INFO_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return MapMerchant(reader);
                }
            }
        }

        public List<Merchant> GetByStatus(MerchantStatus status)
        {
            var list = new List<Merchant>();
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_INFO_LST", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@Status", (int)status);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                        list.Add(MapMerchant(reader));
                }
            }
            return list;
        }

        public bool Insert(Merchant merchant)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_INFO_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchant.MerchantId);
                cmd.Parameters.AddWithValue("@MerchantName", merchant.MerchantName);
                cmd.Parameters.AddWithValue("@BusinessType", (int)merchant.BusinessType);
                cmd.Parameters.AddWithValue("@BusinessNo", merchant.BusinessNo);
                cmd.Parameters.AddWithValue("@RepName", merchant.RepName);
                cmd.Parameters.AddWithValue("@Address", merchant.Address ?? string.Empty);
                cmd.Parameters.AddWithValue("@Phone", merchant.Phone ?? string.Empty);
                cmd.Parameters.AddWithValue("@Email", merchant.Email ?? string.Empty);
                cmd.Parameters.AddWithValue("@Status", (int)MerchantStatus.Pending);
                cmd.Parameters.AddWithValue("@CategoryCode", merchant.CategoryCode ?? string.Empty);
                cmd.Parameters.AddWithValue("@DailyLimit", merchant.DailyLimit);
                cmd.Parameters.AddWithValue("@MonthlyLimit", merchant.MonthlyLimit);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool UpdateStatus(string merchantId, MerchantStatus status)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_INFO_UPD", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@Status", (int)status);
                cmd.Parameters.AddWithValue("@UpdatedAt", DateTime.Now);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool UpdateLimits(string merchantId, long dailyLimit, long monthlyLimit)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_LMT_UPD", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@DailyLimit", dailyLimit);
                cmd.Parameters.AddWithValue("@MonthlyLimit", monthlyLimit);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public MerchantApiKey GetApiKey(string merchantId)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_KEY_GET", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    return new MerchantApiKey
                    {
                        MerchantId = reader["MerchantId"].ToString(),
                        ApiKey = reader["ApiKey"].ToString(),
                        SecretKey = reader["SecretKey"].ToString(),
                        IsActive = Convert.ToBoolean(reader["IsActive"]),
                        IssuedAt = Convert.ToDateTime(reader["IssuedAt"])
                    };
                }
            }
        }

        public bool InsertApiKey(MerchantApiKey key)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_KEY_INS", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", key.MerchantId);
                cmd.Parameters.AddWithValue("@ApiKey", key.ApiKey);
                cmd.Parameters.AddWithValue("@SecretKey", key.SecretKey);
                cmd.Parameters.AddWithValue("@IsActive", key.IsActive);
                cmd.Parameters.AddWithValue("@IssuedAt", key.IssuedAt);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool RevokeApiKey(string merchantId)
        {
            using (var conn = new SqlConnection(_connStr))
            using (var cmd = new SqlCommand("UP_MER_KEY_REV", conn))
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.Parameters.AddWithValue("@MerchantId", merchantId);
                cmd.Parameters.AddWithValue("@RevokedAt", DateTime.Now);
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        private Merchant MapMerchant(SqlDataReader reader)
        {
            return new Merchant
            {
                MerchantId = reader["MerchantId"].ToString(),
                MerchantName = reader["MerchantName"].ToString(),
                BusinessType = (BusinessType)Convert.ToInt32(reader["BusinessType"]),
                BusinessNo = reader["BusinessNo"].ToString(),
                RepName = reader["RepName"].ToString(),
                Phone = reader["Phone"].ToString(),
                Email = reader["Email"].ToString(),
                Status = (MerchantStatus)Convert.ToInt32(reader["Status"]),
                CreatedAt = Convert.ToDateTime(reader["CreatedAt"]),
                CategoryCode = reader["CategoryCode"].ToString(),
                DailyLimit = Convert.ToInt64(reader["DailyLimit"]),
                MonthlyLimit = Convert.ToInt64(reader["MonthlyLimit"])
            };
        }
    }
}
