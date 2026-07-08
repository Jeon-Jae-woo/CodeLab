using System;
using System.Collections.Generic;
using System.Data;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Database;
using Dapper;

namespace CorePlatform.Repository
{
    /// <summary>
    /// 통합 트랜잭션 원장 데이터 액세스 — 결제/환불/취소 단일 이력 뷰
    /// SP: UP_TXN_LDG_GET / UP_TXN_LDG_LST / UP_TXN_LDG_SUM / UP_TXN_LDG_AGG / UP_TXN_LDG_RPT
    /// </summary>
    public class TransactionRepository
    {
        private readonly DbConnectionManager _dbManager;
        private const string SP_GET     = "UP_TXN_LDG_GET";
        private const string SP_LIST    = "UP_TXN_LDG_LST";
        private const string SP_SUMMARY = "UP_TXN_LDG_SUM";
        private const string SP_AGG     = "UP_TXN_LDG_AGG";
        private const string SP_REPORT  = "UP_TXN_LDG_RPT";

        public TransactionRepository(DbConnectionManager dbManager)
        {
            _dbManager = dbManager ?? throw new ArgumentNullException(nameof(dbManager));
        }

        public Transaction GetByLedgerId(long ledgerId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Transaction>(
                SP_GET,
                new { LEDGER_ID = ledgerId },
                commandType: CommandType.StoredProcedure
            );
        }

        public Transaction GetByCorrelationId(string correlationId)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<Transaction>(
                SP_GET,
                new { CORRELATION_ID = correlationId, SEARCH_TYPE = "CORRELATION" },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<Transaction> ListByMerchant(string merchantId, DateTime from, DateTime to,
            string txType = null, string status = null, int page = 1, int pageSize = 100)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<Transaction>(
                SP_LIST,
                new
                {
                    MERCHANT_ID = merchantId,
                    DATE_FROM = from,
                    DATE_TO = to,
                    TX_TYPE = txType,
                    STATUS = status,
                    PAGE_NO = page,
                    PAGE_SIZE = pageSize
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public TransactionSummary GetMerchantSummary(string merchantId, DateTime from, DateTime to)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.QueryFirstOrDefault<TransactionSummary>(
                SP_SUMMARY,
                new { MERCHANT_ID = merchantId, DATE_FROM = from, DATE_TO = to },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<DailyAggregation> GetDailyAggregations(string merchantId,
            DateTime from, DateTime to)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<DailyAggregation>(
                SP_AGG,
                new
                {
                    MERCHANT_ID = merchantId,
                    DATE_FROM = from.Date,
                    DATE_TO = to.Date,
                    AGG_TYPE = "DAILY"
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<MonthlyAggregation> GetMonthlyAggregations(string merchantId,
            int fromYear, int fromMonth, int toYear, int toMonth)
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<MonthlyAggregation>(
                SP_AGG,
                new
                {
                    MERCHANT_ID = merchantId,
                    FROM_YEAR = fromYear,
                    FROM_MONTH = fromMonth,
                    TO_YEAR = toYear,
                    TO_MONTH = toMonth,
                    AGG_TYPE = "MONTHLY"
                },
                commandType: CommandType.StoredProcedure
            );
        }

        public IEnumerable<TransactionReportRow> GenerateReport(string merchantId,
            DateTime from, DateTime to, string reportType = "DETAIL")
        {
            using var conn = _dbManager.CreateReadOnlyConnection();
            return conn.Query<TransactionReportRow>(
                SP_REPORT,
                new
                {
                    MERCHANT_ID = merchantId,
                    DATE_FROM = from,
                    DATE_TO = to,
                    REPORT_TYPE = reportType
                },
                commandType: CommandType.StoredProcedure
            );
        }
    }

    public class TransactionSummary
    {
        public string MerchantId { get; set; }
        public int TotalCount { get; set; }
        public decimal TotalAmount { get; set; }
        public int SuccessCount { get; set; }
        public decimal SuccessAmount { get; set; }
        public int FailCount { get; set; }
        public int RefundCount { get; set; }
        public decimal RefundAmount { get; set; }
        public decimal NetAmount { get; set; }
    }

    public class DailyAggregation
    {
        public DateTime Date { get; set; }
        public int TxCount { get; set; }
        public decimal TxAmount { get; set; }
        public int RefundCount { get; set; }
        public decimal RefundAmount { get; set; }
        public decimal FeeAmount { get; set; }
    }

    public class MonthlyAggregation
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int TxCount { get; set; }
        public decimal TxAmount { get; set; }
        public decimal RefundAmount { get; set; }
        public decimal FeeAmount { get; set; }
        public decimal NetSettlement { get; set; }
    }

    public class TransactionReportRow
    {
        public long LedgerId { get; set; }
        public string MerchantId { get; set; }
        public string TxType { get; set; }
        public decimal Amount { get; set; }
        public string Status { get; set; }
        public DateTime TxDate { get; set; }
        public string CorrelationId { get; set; }
    }
}
