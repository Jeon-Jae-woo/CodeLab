using System;
using System.Collections.Generic;
using System.Linq;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 정산 대사(Reconciliation) 서비스 — 내부 원장과 PG 결과 대조 (CC≈16)
    /// 흐름: PG 파일 수신 → 원장 조회 → 건별 대조 → 차이 분류 → 예외 처리 → 보고서 생성
    /// </summary>
    public class ReconciliationService
    {
        private readonly TransactionRepository _txRepo;
        private readonly SettlementRepository _settlementRepo;
        private readonly AuditRepository _auditRepo;
        private readonly NotificationService _notificationService;
        private readonly CacheManager _cache;

        private const decimal TOLERANCE_AMOUNT = 10m;  // 반올림 오차 허용 범위
        private const int MAX_EXCEPTION_PERCENT = 5;    // 최대 예외 비율 5%

        public ReconciliationService(
            TransactionRepository txRepo,
            SettlementRepository settlementRepo,
            AuditRepository auditRepo,
            NotificationService notificationService,
            CacheManager cache)
        {
            _txRepo = txRepo;
            _settlementRepo = settlementRepo;
            _auditRepo = auditRepo;
            _notificationService = notificationService;
            _cache = cache;
        }

        /// <summary>일별 대사 실행 — PG 파일 데이터와 내부 원장 1:1 비교</summary>
        public ReconciliationReport RunDailyReconciliation(string merchantId, DateTime date,
            IEnumerable<PgTransactionRecord> pgRecords)
        {
            var pgList = pgRecords.ToList();
            if (!pgList.Any())
                return ReconciliationReport.Empty(merchantId, date);

            var ledgerRecords = _txRepo.ListByMerchant(merchantId, date, date.AddDays(1)).ToList();

            var matchResults = MatchRecords(pgList, ledgerRecords);
            var exceptions = ClassifyExceptions(matchResults);

            var exceptionRate = pgList.Count > 0
                ? (double)exceptions.Count / pgList.Count * 100
                : 0;

            var report = new ReconciliationReport
            {
                MerchantId = merchantId,
                ReconciliationDate = date,
                TotalPgCount = pgList.Count,
                TotalLedgerCount = ledgerRecords.Count,
                MatchedCount = matchResults.Count(m => m.Status == MatchStatus.Matched),
                ExceptionCount = exceptions.Count,
                ExceptionRate = exceptionRate,
                PgTotalAmount = pgList.Sum(r => r.Amount),
                LedgerTotalAmount = ledgerRecords.Sum(r => r.Amount),
                Exceptions = exceptions,
                GeneratedAt = DateTime.UtcNow
            };

            report.IsBalanced = Math.Abs(report.PgTotalAmount - report.LedgerTotalAmount) <= TOLERANCE_AMOUNT;

            if (!report.IsBalanced || exceptionRate > MAX_EXCEPTION_PERCENT)
            {
                _notificationService.SendAsync(merchantId, NotificationEvent.SettlementFailed,
                    $"{{\"date\":\"{date:yyyy-MM-dd}\",\"exception_rate\":{exceptionRate:F2},\"balanced\":{report.IsBalanced.ToString().ToLower()}}}");

                LogReconciliation(merchantId, date, false, exceptions.Count, exceptionRate);
            }
            else
            {
                LogReconciliation(merchantId, date, true, exceptions.Count, exceptionRate);
            }

            return report;
        }

        /// <summary>미매칭 건 수동 보정 처리</summary>
        public ReconciliationAdjustment AdjustException(string correlationId, AdjustmentType type,
            decimal adjustAmount, string reason, string adjustedBy)
        {
            var tx = _txRepo.GetByCorrelationId(correlationId);

            if (tx == null)
                throw new InvalidOperationException($"원장 미존재: {correlationId}");

            if (type == AdjustmentType.Force && Math.Abs(adjustAmount) > 100_000m)
                throw new InvalidOperationException("강제 보정 금액 상한(10만원) 초과");

            var adjustment = new ReconciliationAdjustment
            {
                CorrelationId = correlationId,
                Type = type,
                AdjustAmount = adjustAmount,
                Reason = reason,
                AdjustedBy = adjustedBy,
                AdjustedAt = DateTime.UtcNow
            };

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Update,
                Target = AuditTarget.Settlement,
                TargetId = correlationId,
                ActorId = adjustedBy,
                ActorType = "Admin",
                IsSuccess = true,
                Description = $"대사 보정({type}): amount={adjustAmount:N0}, reason={reason}",
                CreatedAt = DateTime.UtcNow
            });

            return adjustment;
        }

        public IEnumerable<ReconciliationSummary> GetMonthlySummary(string merchantId, int year, int month)
        {
            var from = new DateTime(year, month, 1);
            var to = from.AddMonths(1);
            var dailySettlements = _settlementRepo.ListDaily(merchantId, from, to).ToList();

            return dailySettlements.Select(s => new ReconciliationSummary
            {
                Date = s.SettlementDate,
                TotalAmount = s.GrossAmount,
                NetAmount = s.NetAmount,
                FeeAmount = s.FeeAmount,
                Status = s.Status.ToString()
            });
        }

        private static List<MatchResult> MatchRecords(
            List<PgTransactionRecord> pgList,
            List<Transaction> ledgerList)
        {
            var ledgerMap = ledgerList.ToDictionary(l => l.CorrelationId, l => l);
            var results = new List<MatchResult>();

            foreach (var pg in pgList)
            {
                if (!ledgerMap.TryGetValue(pg.CorrelationId, out var ledger))
                {
                    results.Add(new MatchResult
                    {
                        CorrelationId = pg.CorrelationId,
                        Status = MatchStatus.PgOnly,
                        PgAmount = pg.Amount,
                        LedgerAmount = 0,
                        Difference = pg.Amount
                    });
                    continue;
                }

                var diff = Math.Abs(pg.Amount - ledger.Amount);
                var status = diff <= TOLERANCE_AMOUNT ? MatchStatus.Matched : MatchStatus.AmountMismatch;

                results.Add(new MatchResult
                {
                    CorrelationId = pg.CorrelationId,
                    Status = status,
                    PgAmount = pg.Amount,
                    LedgerAmount = ledger.Amount,
                    Difference = pg.Amount - ledger.Amount
                });
            }

            // 원장에만 있는 거래 (PG 미수신)
            var pgCorrelationIds = pgList.Select(p => p.CorrelationId).ToHashSet();
            foreach (var ledger in ledgerList.Where(l => !pgCorrelationIds.Contains(l.CorrelationId)))
            {
                results.Add(new MatchResult
                {
                    CorrelationId = ledger.CorrelationId,
                    Status = MatchStatus.LedgerOnly,
                    PgAmount = 0,
                    LedgerAmount = ledger.Amount,
                    Difference = -ledger.Amount
                });
            }

            return results;
        }

        private static List<ReconciliationException> ClassifyExceptions(List<MatchResult> results)
        {
            return results
                .Where(r => r.Status != MatchStatus.Matched)
                .Select(r => new ReconciliationException
                {
                    CorrelationId = r.CorrelationId,
                    ExceptionType = r.Status.ToString(),
                    Difference = r.Difference,
                    Severity = Math.Abs(r.Difference) > 100_000m ? "HIGH"
                             : Math.Abs(r.Difference) > 10_000m ? "MEDIUM" : "LOW"
                })
                .ToList();
        }

        private void LogReconciliation(string merchantId, DateTime date, bool success,
            int exceptionCount, double exceptionRate)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.SystemEvent,
                Target = AuditTarget.Settlement,
                TargetId = $"{merchantId}_{date:yyyyMMdd}",
                ActorId = "SYSTEM",
                ActorType = "ReconciliationBatch",
                IsSuccess = success,
                Description = $"대사 실행: exceptions={exceptionCount}, rate={exceptionRate:F2}%",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    public class PgTransactionRecord
    {
        public string CorrelationId { get; set; }
        public decimal Amount { get; set; }
        public string Status { get; set; }
        public DateTime TxDate { get; set; }
    }

    public class MatchResult
    {
        public string CorrelationId { get; set; }
        public MatchStatus Status { get; set; }
        public decimal PgAmount { get; set; }
        public decimal LedgerAmount { get; set; }
        public decimal Difference { get; set; }
    }

    public enum MatchStatus { Matched, PgOnly, LedgerOnly, AmountMismatch, StatusMismatch }

    public class ReconciliationException
    {
        public string CorrelationId { get; set; }
        public string ExceptionType { get; set; }
        public decimal Difference { get; set; }
        public string Severity { get; set; }
    }

    public class ReconciliationAdjustment
    {
        public string CorrelationId { get; set; }
        public AdjustmentType Type { get; set; }
        public decimal AdjustAmount { get; set; }
        public string Reason { get; set; }
        public string AdjustedBy { get; set; }
        public DateTime AdjustedAt { get; set; }
    }

    public enum AdjustmentType { Writeoff, Force, Reprocess }

    public class ReconciliationReport
    {
        public string MerchantId { get; set; }
        public DateTime ReconciliationDate { get; set; }
        public int TotalPgCount { get; set; }
        public int TotalLedgerCount { get; set; }
        public int MatchedCount { get; set; }
        public int ExceptionCount { get; set; }
        public double ExceptionRate { get; set; }
        public decimal PgTotalAmount { get; set; }
        public decimal LedgerTotalAmount { get; set; }
        public bool IsBalanced { get; set; }
        public List<ReconciliationException> Exceptions { get; set; }
        public DateTime GeneratedAt { get; set; }

        public static ReconciliationReport Empty(string merchantId, DateTime date) => new()
        {
            MerchantId = merchantId,
            ReconciliationDate = date,
            Exceptions = new List<ReconciliationException>(),
            GeneratedAt = DateTime.UtcNow
        };
    }

    public class ReconciliationSummary
    {
        public DateTime Date { get; set; }
        public decimal TotalAmount { get; set; }
        public decimal NetAmount { get; set; }
        public decimal FeeAmount { get; set; }
        public string Status { get; set; }
    }
}
