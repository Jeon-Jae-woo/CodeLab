using System;
using System.Collections.Generic;
using System.Linq;
using CorePlatform.Domain.Entities;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 배치 처리 서비스 — 야간 정산/대사/알림 재발송/만료 처리 (CC≈19)
    /// 배치 타입: DailySettlement / MonthlySettlement / Reconciliation / NotificationRetry / TokenPurge / LimitReset
    /// </summary>
    public class BatchProcessor
    {
        private readonly SettlementService _settlementService;
        private readonly NotificationService _notificationService;
        private readonly MerchantRepository _merchantRepo;
        private readonly AuditRepository _auditRepo;

        private const int MAX_MERCHANT_PER_BATCH = 500;
        private const int BATCH_TIMEOUT_SECONDS = 3600;

        public BatchProcessor(
            SettlementService settlementService,
            NotificationService notificationService,
            MerchantRepository merchantRepo,
            AuditRepository auditRepo)
        {
            _settlementService = settlementService;
            _notificationService = notificationService;
            _merchantRepo = merchantRepo;
            _auditRepo = auditRepo;
        }

        public BatchReport RunDailySettlementBatch(DateTime targetDate)
        {
            var startedAt = DateTime.UtcNow;
            LogBatchStart("DailySettlement", targetDate);

            var merchants = _merchantRepo.List(MerchantStatus.Active).ToList();
            if (merchants.Count > MAX_MERCHANT_PER_BATCH)
                merchants = merchants.Take(MAX_MERCHANT_PER_BATCH).ToList();

            var results = new List<BatchItemResult>();
            var successCount = 0;
            var failCount = 0;

            foreach (var merchant in merchants)
            {
                try
                {
                    var result = _settlementService.RunDailySettlement(merchant.MerchantId, targetDate);
                    if (result.IsSuccess)
                    {
                        results.Add(BatchItemResult.Success(merchant.MerchantId, result.NetAmount));
                        successCount++;
                    }
                    else if (result.ErrorCode == "NO_TRANSACTIONS" || result.ErrorCode == "ALREADY_SETTLED")
                    {
                        // 거래 없음/이미 처리됨은 스킵으로 분류 (실패 아님)
                        results.Add(BatchItemResult.Skip(merchant.MerchantId, result.ErrorCode));
                    }
                    else
                    {
                        results.Add(BatchItemResult.Fail(merchant.MerchantId, result.ErrorCode, result.ErrorMessage));
                        failCount++;
                    }
                }
                catch (Exception ex)
                {
                    results.Add(BatchItemResult.Fail(merchant.MerchantId, "EXCEPTION", ex.Message));
                    failCount++;
                }

                // 배치 타임아웃 체크
                if ((DateTime.UtcNow - startedAt).TotalSeconds > BATCH_TIMEOUT_SECONDS)
                {
                    LogBatchTimeout("DailySettlement", results.Count, merchants.Count);
                    break;
                }
            }

            var report = BuildReport("DailySettlement", targetDate, results, startedAt, successCount, failCount);
            LogBatchEnd("DailySettlement", report);
            return report;
        }

        public BatchReport RunMonthlySettlementBatch(int year, int month)
        {
            var startedAt = DateTime.UtcNow;
            var targetDate = new DateTime(year, month, 1);
            LogBatchStart("MonthlySettlement", targetDate);

            // 일별 정산이 모두 완료된 가맹점만 대상
            var merchants = _merchantRepo.List(MerchantStatus.Active).ToList();
            var results = new List<BatchItemResult>();
            var successCount = 0;
            var failCount = 0;

            foreach (var merchant in merchants)
            {
                try
                {
                    var result = _settlementService.RunMonthlySettlement(merchant.MerchantId, year, month);
                    if (result.IsSuccess)
                    {
                        results.Add(BatchItemResult.Success(merchant.MerchantId, result.NetAmount));
                        successCount++;
                    }
                    else if (result.ErrorCode == "INCOMPLETE_DAILY" || result.ErrorCode == "ALREADY_SETTLED")
                    {
                        results.Add(BatchItemResult.Skip(merchant.MerchantId, result.ErrorCode));
                    }
                    else
                    {
                        results.Add(BatchItemResult.Fail(merchant.MerchantId, result.ErrorCode, result.ErrorMessage));
                        failCount++;
                    }
                }
                catch (Exception ex)
                {
                    results.Add(BatchItemResult.Fail(merchant.MerchantId, "EXCEPTION", ex.Message));
                    failCount++;
                }
            }

            var report = BuildReport("MonthlySettlement", targetDate, results, startedAt, successCount, failCount);
            LogBatchEnd("MonthlySettlement", report);
            return report;
        }

        public BatchReport RunNotificationRetryBatch()
        {
            var startedAt = DateTime.UtcNow;
            LogBatchStart("NotificationRetry", DateTime.UtcNow);

            try
            {
                _notificationService.ProcessPendingNotifications(200);
                _notificationService.RetryFailedNotifications(100);

                var report = new BatchReport
                {
                    BatchType = "NotificationRetry",
                    TargetDate = DateTime.UtcNow.Date,
                    TotalCount = 300,
                    SuccessCount = 300,
                    FailCount = 0,
                    StartedAt = startedAt,
                    CompletedAt = DateTime.UtcNow,
                    Status = BatchStatus.Completed
                };

                LogBatchEnd("NotificationRetry", report);
                return report;
            }
            catch (Exception ex)
            {
                return new BatchReport
                {
                    BatchType = "NotificationRetry",
                    TargetDate = DateTime.UtcNow.Date,
                    StartedAt = startedAt,
                    CompletedAt = DateTime.UtcNow,
                    Status = BatchStatus.Failed,
                    ErrorMessage = ex.Message
                };
            }
        }

        public BatchReport RunApiKeyExpirationBatch()
        {
            var startedAt = DateTime.UtcNow;
            LogBatchStart("ApiKeyExpiration", DateTime.UtcNow);

            var merchants = _merchantRepo.List().ToList();
            var expiredCount = 0;

            foreach (var merchant in merchants)
            {
                var key = _merchantRepo.GetActiveKey(merchant.MerchantId);
                if (key == null) continue;

                if (key.ExpiresAt <= DateTime.UtcNow)
                {
                    _merchantRepo.RevokeApiKey(key.KeyId, "SYSTEM", "만료 자동 폐기");
                    expiredCount++;

                    _notificationService.SendAsync(merchant.MerchantId, NotificationEvent.ApiKeyRevoked,
                        $"{{\"key_prefix\":\"{key.KeyPrefix}\",\"reason\":\"expired\"}}");
                }
                else if (key.ExpiresAt <= DateTime.UtcNow.AddDays(7))
                {
                    // 7일 이내 만료 예정 알림
                    _notificationService.SendAsync(merchant.MerchantId, NotificationEvent.ApiKeyIssued,
                        $"{{\"key_prefix\":\"{key.KeyPrefix}\",\"expires_at\":\"{key.ExpiresAt:yyyy-MM-dd}\",\"warning\":true}}");
                }
            }

            var report = new BatchReport
            {
                BatchType = "ApiKeyExpiration",
                TargetDate = DateTime.UtcNow.Date,
                TotalCount = merchants.Count,
                SuccessCount = expiredCount,
                FailCount = 0,
                StartedAt = startedAt,
                CompletedAt = DateTime.UtcNow,
                Status = BatchStatus.Completed
            };

            LogBatchEnd("ApiKeyExpiration", report);
            return report;
        }

        private void LogBatchStart(string batchType, DateTime targetDate)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.SystemEvent,
                Target = AuditTarget.Batch,
                TargetId = $"{batchType}_{targetDate:yyyyMMdd}",
                ActorId = "BATCH_SCHEDULER",
                ActorType = "System",
                IsSuccess = true,
                Description = $"배치 시작: {batchType}, 대상일={targetDate:yyyy-MM-dd}",
                CreatedAt = DateTime.UtcNow
            });
        }

        private void LogBatchEnd(string batchType, BatchReport report)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.SystemEvent,
                Target = AuditTarget.Batch,
                TargetId = $"{batchType}_{report.TargetDate:yyyyMMdd}",
                ActorId = "BATCH_SCHEDULER",
                ActorType = "System",
                IsSuccess = report.Status == BatchStatus.Completed,
                Description = $"배치 완료: {batchType}, success={report.SuccessCount}, fail={report.FailCount}",
                CreatedAt = DateTime.UtcNow
            });
        }

        private void LogBatchTimeout(string batchType, int processed, int total)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.SystemEvent,
                Target = AuditTarget.Batch,
                TargetId = batchType,
                ActorId = "BATCH_SCHEDULER",
                ActorType = "System",
                IsSuccess = false,
                Description = $"배치 타임아웃: {batchType}, processed={processed}/{total}",
                CreatedAt = DateTime.UtcNow
            });
        }

        private static BatchReport BuildReport(string batchType, DateTime targetDate,
            List<BatchItemResult> results, DateTime startedAt, int success, int fail)
        {
            return new BatchReport
            {
                BatchType = batchType,
                TargetDate = targetDate,
                TotalCount = results.Count,
                SuccessCount = success,
                FailCount = fail,
                SkipCount = results.Count(r => r.Status == "SKIP"),
                StartedAt = startedAt,
                CompletedAt = DateTime.UtcNow,
                Status = fail == 0 ? BatchStatus.Completed
                       : fail < results.Count ? BatchStatus.PartialSuccess
                       : BatchStatus.Failed,
                Items = results
            };
        }
    }

    public class BatchItemResult
    {
        public string MerchantId { get; set; }
        public string Status { get; set; }
        public decimal Amount { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }

        public static BatchItemResult Success(string merchantId, decimal amount) =>
            new() { MerchantId = merchantId, Status = "SUCCESS", Amount = amount };
        public static BatchItemResult Fail(string merchantId, string code, string msg) =>
            new() { MerchantId = merchantId, Status = "FAIL", ErrorCode = code, ErrorMessage = msg };
        public static BatchItemResult Skip(string merchantId, string reason) =>
            new() { MerchantId = merchantId, Status = "SKIP", ErrorCode = reason };
    }

    public class BatchReport
    {
        public string BatchType { get; set; }
        public DateTime TargetDate { get; set; }
        public int TotalCount { get; set; }
        public int SuccessCount { get; set; }
        public int FailCount { get; set; }
        public int SkipCount { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime CompletedAt { get; set; }
        public BatchStatus Status { get; set; }
        public string ErrorMessage { get; set; }
        public List<BatchItemResult> Items { get; set; }
        public TimeSpan Duration => CompletedAt - StartedAt;
    }

    public enum BatchStatus { Completed, PartialSuccess, Failed, TimedOut }
}
