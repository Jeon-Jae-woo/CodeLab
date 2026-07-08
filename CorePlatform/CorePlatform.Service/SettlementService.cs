using System;
using System.Collections.Generic;
using System.Linq;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 정산 처리 서비스 — 일별/월별 정산 계산 및 승인 관리 (CC≈17)
    /// 흐름: 정산 트리거 → 거래 집계 → 수수료 계산 → 정산금 확정 → 이관 요청 → 알림
    /// </summary>
    public class SettlementService
    {
        private readonly SettlementRepository _settlementRepo;
        private readonly TransactionRepository _txRepo;
        private readonly MerchantRepository _merchantRepo;
        private readonly NotificationService _notificationService;
        private readonly AuditRepository _auditRepo;
        private readonly CacheManager _cache;

        private const decimal BASE_FEE_RATE = 0.025m;      // 기본 수수료율 2.5%
        private const decimal PREMIUM_FEE_RATE = 0.018m;   // 프리미엄 가맹점 1.8%
        private const decimal MINIMUM_SETTLEMENT = 1000m;  // 최소 정산금

        public SettlementService(
            SettlementRepository settlementRepo,
            TransactionRepository txRepo,
            MerchantRepository merchantRepo,
            NotificationService notificationService,
            AuditRepository auditRepo,
            CacheManager cache)
        {
            _settlementRepo = settlementRepo;
            _txRepo = txRepo;
            _merchantRepo = merchantRepo;
            _notificationService = notificationService;
            _auditRepo = auditRepo;
            _cache = cache;
        }

        /// <summary>일별 정산 실행 — 전일 거래 기준</summary>
        public SettlementResult RunDailySettlement(string merchantId, DateTime date)
        {
            var merchant = GetMerchantOrThrow(merchantId);

            if (merchant.Status == MerchantStatus.Suspended)
                return SettlementResult.Fail("MERCHANT_SUSPENDED", "정지된 가맹점입니다.");

            var existing = _settlementRepo.GetDaily(merchantId, date);
            if (existing != null && existing.Status == SettlementStatus.Completed)
                return SettlementResult.Fail("ALREADY_SETTLED", $"{date:yyyy-MM-dd} 정산이 이미 완료되었습니다.");

            var summary = _txRepo.GetMerchantSummary(merchantId, date, date.AddDays(1));
            if (summary == null || summary.SuccessAmount == 0)
                return SettlementResult.Fail("NO_TRANSACTIONS", "정산 대상 거래가 없습니다.");

            var feeRate = DetermineFeeRate(merchant);
            var feeAmount = Math.Round(summary.SuccessAmount * feeRate, 0);
            var netAmount = summary.SuccessAmount - feeAmount - summary.RefundAmount;

            if (netAmount < MINIMUM_SETTLEMENT)
                return SettlementResult.Fail("BELOW_MINIMUM", $"최소 정산금 미달: {netAmount:N0}원");

            var settlement = _settlementRepo.CalculateDaily(merchantId, date);

            _cache.InvalidateByTag($"settlement_{merchantId}");
            _notificationService.SendAsync(merchantId, NotificationEvent.SettlementCompleted,
                BuildSettlementPayload(settlement));

            LogSettlementEvent(merchantId, "DAILY", settlement.SettlementId, true, null);
            return SettlementResult.Success(settlement.SettlementId, netAmount);
        }

        /// <summary>월별 정산 실행 — 해당 월 전체 일별 정산 집계</summary>
        public SettlementResult RunMonthlySettlement(string merchantId, int year, int month)
        {
            var merchant = GetMerchantOrThrow(merchantId);

            if (merchant.Status != MerchantStatus.Active && merchant.Status != MerchantStatus.Restricted)
                return SettlementResult.Fail("MERCHANT_NOT_ELIGIBLE", "월별 정산 불가 상태입니다.");

            var existing = _settlementRepo.GetMonthly(merchantId, year, month);
            if (existing?.Status == SettlementStatus.Completed)
                return SettlementResult.Fail("ALREADY_SETTLED", $"{year}-{month:D2} 월정산 완료");

            // 미완료 일별 정산 확인
            var from = new DateTime(year, month, 1);
            var to = from.AddMonths(1).AddDays(-1);
            var dailyList = _settlementRepo.ListDaily(merchantId, from, to).ToList();

            var incompleteDays = dailyList
                .Where(d => d.Status != SettlementStatus.Completed)
                .Select(d => d.SettlementDate)
                .ToList();

            if (incompleteDays.Any())
            {
                var daysStr = string.Join(", ", incompleteDays.Select(d => d.ToString("MM-dd")));
                return SettlementResult.Fail("INCOMPLETE_DAILY", $"미완료 일별 정산 존재: {daysStr}");
            }

            var settlement = _settlementRepo.CalculateMonthly(merchantId, year, month);

            _notificationService.SendAsync(merchantId, NotificationEvent.SettlementCompleted,
                BuildSettlementPayload(settlement));

            LogSettlementEvent(merchantId, "MONTHLY", settlement.SettlementId, true, null);
            return SettlementResult.Success(settlement.SettlementId, settlement.NetAmount);
        }

        public bool ApproveSettlement(long settlementId, string approvedBy)
        {
            var settlement = _settlementRepo.GetMonthlyById(settlementId)
                          ?? _settlementRepo.GetDailyById(settlementId);

            if (settlement == null)
                throw new InvalidOperationException($"정산 ID 없음: {settlementId}");

            if (settlement.Status != SettlementStatus.PendingApproval)
                throw new InvalidOperationException($"승인 불가 상태: {settlement.Status}");

            var result = _settlementRepo.UpdateMonthlyStatus(settlementId, SettlementStatus.Completed, approvedBy);

            if (result)
            {
                _cache.InvalidateByTag($"settlement_{settlement.MerchantId}");
                LogSettlementEvent(settlement.MerchantId, "APPROVE", settlementId, true, approvedBy);
            }

            return result;
        }

        public bool RejectSettlement(long settlementId, string rejectedBy, string reason)
        {
            var updated = _settlementRepo.UpdateMonthlyStatus(
                settlementId, SettlementStatus.Rejected, null, reason);

            if (updated)
            {
                LogSettlementEvent("unknown", "REJECT", settlementId, false, rejectedBy);
            }

            return updated;
        }

        public IEnumerable<Settlement> GetSettlementHistory(string merchantId,
            int fromYear, int fromMonth, int toYear, int toMonth)
        {
            return _settlementRepo.ListMonthly(merchantId, fromYear, fromMonth, toYear, toMonth);
        }

        // ─── 내부 헬퍼 ───────────────────────────────────────────────────────────

        private Merchant GetMerchantOrThrow(string merchantId)
        {
            return _cache.GetOrSet(
                $"merchant:{merchantId}:info",
                () => _merchantRepo.GetById(merchantId),
                TimeSpan.FromMinutes(5)
            ) ?? throw new InvalidOperationException($"가맹점 없음: {merchantId}");
        }

        private static decimal DetermineFeeRate(Merchant merchant)
        {
            // 월 거래량 기준 프리미엄 수수료율 적용 (실제는 계약 기반)
            return merchant.Category == "ENTERPRISE" ? PREMIUM_FEE_RATE : BASE_FEE_RATE;
        }

        private static string BuildSettlementPayload(Settlement stl)
        {
            return $"{{\"stl_id\":{stl.SettlementId},\"merchant_id\":\"{stl.MerchantId}\",\"net_amount\":{stl.NetAmount}}}";
        }

        private void LogSettlementEvent(string merchantId, string action, long stlId, bool success, string actor)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Approve,
                Target = AuditTarget.Settlement,
                TargetId = stlId.ToString(),
                ActorId = actor ?? merchantId,
                ActorType = actor != null ? "Admin" : "System",
                IsSuccess = success,
                Description = $"정산({action}): stl_id={stlId}",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    public class SettlementResult
    {
        public bool IsSuccess { get; private set; }
        public long SettlementId { get; private set; }
        public decimal NetAmount { get; private set; }
        public string ErrorCode { get; private set; }
        public string ErrorMessage { get; private set; }

        public static SettlementResult Success(long id, decimal net) =>
            new() { IsSuccess = true, SettlementId = id, NetAmount = net };

        public static SettlementResult Fail(string code, string message) =>
            new() { IsSuccess = false, ErrorCode = code, ErrorMessage = message };
    }
}
