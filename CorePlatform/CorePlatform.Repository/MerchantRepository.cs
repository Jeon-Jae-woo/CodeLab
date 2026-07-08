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
    /// 가맹점 데이터 액세스
    /// SP: UP_MER_INFO_GET / UP_MER_INFO_INS / UP_MER_INFO_UPD / UP_MER_INFO_LST / UP_MER_INFO_DEL
    ///     UP_MER_LMT_GET / UP_MER_LMT_UPD
    ///     UP_MER_KEY_GET / UP_MER_KEY_INS / UP_MER_KEY_REV
    ///     UP_MER_STS_GET / UP_MER_STS_UPD
    /// </summary>
    public class MerchantRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_INFO_GET  = "UP_MER_INFO_GET";
        private const string SP_INFO_INS  = "UP_MER_INFO_INS";
        private const string SP_INFO_UPD  = "UP_MER_INFO_UPD";
        private const string SP_INFO_LST  = "UP_MER_INFO_LST";
        private const string SP_INFO_DEL  = "UP_MER_INFO_DEL";
        private const string SP_LIMIT_GET = "UP_MER_LMT_GET";
        private const string SP_LIMIT_UPD = "UP_MER_LMT_UPD";
        private const string SP_KEY_GET   = "UP_MER_KEY_GET";
        private const string SP_KEY_INS   = "UP_MER_KEY_INS";
        private const string SP_KEY_REV   = "UP_MER_KEY_REV";
        private const string SP_STATUS_GET = "UP_MER_STS_GET";
        private const string SP_STATUS_UPD = "UP_MER_STS_UPD";

        public MerchantRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        // ─── 가맹점 정보 ─────────────────────────────────────────────────────────

        public Merchant GetById(string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Merchant>(
                SP_INFO_GET,
                new { MERCHANT_ID = merchantId },
                commandType: CommandType.StoredProcedure
            );
        }

        public Merchant GetByBusinessRegNo(string businessRegNo)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Merchant>(
                SP_INFO_GET,
                new { BIZ_REG_NO = businessRegNo, SEARCH_TYPE = "BIZ_NO" },
                commandType: CommandType.StoredProcedure
            );
        }

        public string Insert(Merchant merchant)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@BUSINESS_NAME", merchant.BusinessName);
            p.Add("@BIZ_REG_NO", merchant.BusinessRegistrationNo);
            p.Add("@REPRESENTATIVE_NAME", merchant.RepresentativeName);
            p.Add("@EMAIL", merchant.Email);
            p.Add("@PHONE", merchant.Phone);
            p.Add("@CATEGORY", merchant.Category);
            p.Add("@SETTLEMENT_CYCLE", merchant.SettlementCycle);
            p.Add("@BANK_CODE", merchant.BankCode);
            p.Add("@ACCOUNT_NUMBER", merchant.BankAccount);
            p.Add("@MERCHANT_ID", dbType: DbType.String, size: 20, direction: ParameterDirection.Output);

            conn.Execute(SP_INFO_INS, p, commandType: CommandType.StoredProcedure);
            return p.Get<string>("@MERCHANT_ID");
        }

        public bool Update(Merchant merchant)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_INFO_UPD,
                new
                {
                    merchant.MerchantId,
                    merchant.BusinessName,
                    merchant.Email,
                    merchant.Phone,
                    merchant.SettlementCycle,
                    merchant.BankCode,
                    merchant.BankAccount,
                    UPDATED_AT = DateTime.UtcNow
                },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        public IEnumerable<Merchant> List(MerchantStatus? status = null, string category = null,
            int page = 1, int pageSize = 100)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Merchant>(
                SP_INFO_LST,
                new { STATUS = status?.ToString(), CATEGORY = category, PAGE_NO = page, PAGE_SIZE = pageSize },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool SoftDelete(string merchantId, string deletedBy)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_INFO_DEL,
                new { MERCHANT_ID = merchantId, DELETED_BY = deletedBy, DELETED_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        // ─── 거래 한도 ───────────────────────────────────────────────────────────

        public MerchantLimit GetLimit(string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<MerchantLimit>(
                SP_LIMIT_GET,
                new { MERCHANT_ID = merchantId },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool UpdateLimit(string merchantId, decimal dailyLimit, decimal singleTxLimit,
            decimal monthlyLimit, string updatedBy)
        {
            using var conn = _dbManager.CreateConnection();
            var cmd = new SqlCommand(SP_LIMIT_UPD, (SqlConnection)conn)
            {
                CommandType = CommandType.StoredProcedure
            };
            cmd.Parameters.AddWithValue("@MERCHANT_ID", merchantId);
            cmd.Parameters.AddWithValue("@DAILY_LIMIT", dailyLimit);
            cmd.Parameters.AddWithValue("@SINGLE_TX_LIMIT", singleTxLimit);
            cmd.Parameters.AddWithValue("@MONTHLY_LIMIT", monthlyLimit);
            cmd.Parameters.AddWithValue("@UPDATED_BY", updatedBy);
            cmd.Parameters.AddWithValue("@UPDATED_AT", DateTime.UtcNow);
            return cmd.ExecuteNonQuery() > 0;
        }

        // ─── API 키 관리 ─────────────────────────────────────────────────────────

        public ApiKey GetActiveKey(string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<ApiKey>(
                SP_KEY_GET,
                new { MERCHANT_ID = merchantId, STATUS = "ACTIVE" },
                commandType: CommandType.StoredProcedure
            );
        }

        public long InsertApiKey(string merchantId, string keyHash, string keyPrefix, DateTime expiresAt)
        {
            using var conn = _dbManager.CreateConnection();
            var p = new DynamicParameters();
            p.Add("@MERCHANT_ID", merchantId);
            p.Add("@KEY_HASH", keyHash);
            p.Add("@KEY_PREFIX", keyPrefix);
            p.Add("@EXPIRES_AT", expiresAt);
            p.Add("@KEY_ID", dbType: DbType.Int64, direction: ParameterDirection.Output);

            conn.Execute(SP_KEY_INS, p, commandType: CommandType.StoredProcedure);
            return p.Get<long>("@KEY_ID");
        }

        public bool RevokeApiKey(long keyId, string revokedBy, string reason)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_KEY_REV,
                new { KEY_ID = keyId, REVOKED_BY = revokedBy, REASON = reason, REVOKED_AT = DateTime.UtcNow },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }

        // ─── 가맹점 상태 ─────────────────────────────────────────────────────────

        public MerchantStatusHistory GetStatusHistory(string merchantId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<MerchantStatusHistory>(
                SP_STATUS_GET,
                new { MERCHANT_ID = merchantId },
                commandType: CommandType.StoredProcedure
            );
        }

        public bool UpdateStatus(string merchantId, MerchantStatus status, string reason, string changedBy)
        {
            using var conn = _dbManager.CreateConnection();
            return conn.Execute(
                SP_STATUS_UPD,
                new
                {
                    MERCHANT_ID = merchantId,
                    STATUS = status.ToString(),
                    REASON = reason,
                    CHANGED_BY = changedBy,
                    CHANGED_AT = DateTime.UtcNow
                },
                commandType: CommandType.StoredProcedure
            ) > 0;
        }
    }
}
