using System;
using System.Collections.Generic;
using System.Linq;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 이상 거래 탐지 서비스 — 다중 룰 기반 스코어링 (CC≈22)
    /// 탐지 룰: 속도/금액/지역/패턴/블랙리스트 5개 차원 복합 평가
    /// </summary>
    public class FraudDetectionService
    {
        private readonly PaymentRepository _paymentRepo;
        private readonly MerchantRepository _merchantRepo;
        private readonly AuditRepository _auditRepo;
        private readonly CacheManager _cache;

        private const int VELOCITY_WINDOW_MINUTES = 5;
        private const int MAX_VELOCITY_COUNT = 10;
        private const decimal HIGH_RISK_AMOUNT = 5_000_000m;
        private const decimal SUSPICIOUS_AMOUNT_THRESHOLD = 1_000_000m;
        private const int FRAUD_SCORE_BLOCK = 80;
        private const int FRAUD_SCORE_REVIEW = 50;

        public FraudDetectionService(
            PaymentRepository paymentRepo,
            MerchantRepository merchantRepo,
            AuditRepository auditRepo,
            CacheManager cache)
        {
            _paymentRepo = paymentRepo ?? throw new ArgumentNullException(nameof(paymentRepo));
            _merchantRepo = merchantRepo ?? throw new ArgumentNullException(nameof(merchantRepo));
            _auditRepo = auditRepo ?? throw new ArgumentNullException(nameof(auditRepo));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        /// <summary>
        /// 결제 요청에 대한 종합 이상 탐지 평가
        /// 5개 차원 점수 합산 → PASS/REVIEW/BLOCK 결정
        /// </summary>
        public FraudCheckResult Evaluate(Payment payment, string ipAddress, string userAgent)
        {
            var scores = new List<FraudScore>();

            var velocityScore = CheckVelocity(payment.MerchantId, ipAddress);
            scores.Add(velocityScore);

            var amountScore = CheckAmountRisk(payment.Amount, payment.MerchantId);
            scores.Add(amountScore);

            var geoScore = CheckGeoAnomaly(ipAddress, payment.MerchantId);
            scores.Add(geoScore);

            var patternScore = CheckBehaviorPattern(payment.MerchantId, payment.OrderId, payment.Amount);
            scores.Add(patternScore);

            var blacklistScore = CheckBlacklist(ipAddress, payment.CardNumberMasked);
            scores.Add(blacklistScore);

            var totalScore = scores.Sum(s => s.Score);
            var decision = DetermineDecision(totalScore, scores);

            LogFraudCheck(payment, ipAddress, totalScore, decision, scores);

            return new FraudCheckResult
            {
                Decision = decision,
                TotalScore = totalScore,
                Scores = scores,
                EvaluatedAt = DateTime.UtcNow
            };
        }

        private FraudScore CheckVelocity(string merchantId, string ipAddress)
        {
            var cacheKey = $"velocity:{ipAddress}:{DateTime.UtcNow:yyyyMMddHHmm}";
            var count = _cache.GetOrSet(cacheKey, () =>
            {
                return _paymentRepo.GetTodayTransactionCount(merchantId);
            }, TimeSpan.FromMinutes(VELOCITY_WINDOW_MINUTES));

            if (count > MAX_VELOCITY_COUNT * 2)
                return new FraudScore { Dimension = "VELOCITY", Score = 40, Detail = $"극단적 속도 초과: {count}건/5분" };
            if (count > MAX_VELOCITY_COUNT)
                return new FraudScore { Dimension = "VELOCITY", Score = 25, Detail = $"속도 초과: {count}건/5분" };
            if (count > MAX_VELOCITY_COUNT / 2)
                return new FraudScore { Dimension = "VELOCITY", Score = 10, Detail = $"속도 경고: {count}건/5분" };

            return new FraudScore { Dimension = "VELOCITY", Score = 0, Detail = "정상" };
        }

        private FraudScore CheckAmountRisk(decimal amount, string merchantId)
        {
            var limit = _cache.GetOrSet(
                $"merchant:{merchantId}:limit",
                () => _merchantRepo.GetLimit(merchantId),
                TimeSpan.FromMinutes(30)
            );

            if (limit == null)
                return new FraudScore { Dimension = "AMOUNT", Score = 15, Detail = "한도 정보 없음" };

            if (amount > HIGH_RISK_AMOUNT)
                return new FraudScore { Dimension = "AMOUNT", Score = 35, Detail = $"고위험 금액: {amount:N0}원" };

            if (amount > limit.SingleTxLimit)
                return new FraudScore { Dimension = "AMOUNT", Score = 30, Detail = $"단건 한도 초과: {amount:N0}원 > {limit.SingleTxLimit:N0}원" };

            if (amount > SUSPICIOUS_AMOUNT_THRESHOLD && amount % 10000 == 0)
                return new FraudScore { Dimension = "AMOUNT", Score = 10, Detail = "의심 금액 패턴 (라운드 금액)" };

            return new FraudScore { Dimension = "AMOUNT", Score = 0, Detail = "정상" };
        }

        private FraudScore CheckGeoAnomaly(string ipAddress, string merchantId)
        {
            if (string.IsNullOrEmpty(ipAddress))
                return new FraudScore { Dimension = "GEO", Score = 20, Detail = "IP 없음" };

            // 국내 IP 대역 간단 체크 (실제 구현은 GeoIP DB 사용)
            var isKoreanIp = ipAddress.StartsWith("210.") || ipAddress.StartsWith("220.")
                          || ipAddress.StartsWith("211.") || ipAddress.StartsWith("218.")
                          || ipAddress.StartsWith("121.") || ipAddress.StartsWith("222.");

            var lastKnownIp = _cache.GetOrSet(
                $"merchant:{merchantId}:last_ip",
                () => ipAddress,
                TimeSpan.FromHours(1)
            );

            if (!isKoreanIp && lastKnownIp != ipAddress)
                return new FraudScore { Dimension = "GEO", Score = 25, Detail = $"해외 IP 신규 접속: {ipAddress}" };

            if (!isKoreanIp)
                return new FraudScore { Dimension = "GEO", Score = 15, Detail = $"해외 IP: {ipAddress}" };

            return new FraudScore { Dimension = "GEO", Score = 0, Detail = "국내 정상 IP" };
        }

        private FraudScore CheckBehaviorPattern(string merchantId, string orderId, decimal amount)
        {
            // 동일 가맹점에서 동일 금액의 반복 결제 패턴 탐지
            var recentKey = $"pattern:{merchantId}:{amount}";
            var recentCount = 0;

            if (_cache.TryGet<int>(recentKey, out var cached))
            {
                recentCount = cached + 1;
                _cache.Set(recentKey, recentCount, TimeSpan.FromMinutes(10));
            }
            else
            {
                _cache.Set(recentKey, 1, TimeSpan.FromMinutes(10));
            }

            if (recentCount >= 5)
                return new FraudScore { Dimension = "PATTERN", Score = 30, Detail = $"동일 금액 반복: {recentCount}회" };

            if (recentCount >= 3)
                return new FraudScore { Dimension = "PATTERN", Score = 15, Detail = $"동일 금액 재시도: {recentCount}회" };

            return new FraudScore { Dimension = "PATTERN", Score = 0, Detail = "정상 패턴" };
        }

        private FraudScore CheckBlacklist(string ipAddress, string maskedCard)
        {
            var blacklistKey = $"blacklist:{ipAddress}";
            if (_cache.TryGet<bool>(blacklistKey, out var isBlacklisted) && isBlacklisted)
                return new FraudScore { Dimension = "BLACKLIST", Score = 100, Detail = $"IP 블랙리스트: {ipAddress}" };

            if (!string.IsNullOrEmpty(maskedCard))
            {
                var cardBlacklistKey = $"blacklist:card:{maskedCard[^4..]}";
                if (_cache.TryGet<bool>(cardBlacklistKey, out var cardBlacklisted) && cardBlacklisted)
                    return new FraudScore { Dimension = "BLACKLIST", Score = 100, Detail = "카드 블랙리스트" };
            }

            return new FraudScore { Dimension = "BLACKLIST", Score = 0, Detail = "블랙리스트 해당 없음" };
        }

        private static FraudDecision DetermineDecision(int totalScore, List<FraudScore> scores)
        {
            // 블랙리스트 점수가 포함된 경우 즉시 차단
            if (scores.Any(s => s.Dimension == "BLACKLIST" && s.Score >= 100))
                return FraudDecision.Block;

            if (totalScore >= FRAUD_SCORE_BLOCK)
                return FraudDecision.Block;

            if (totalScore >= FRAUD_SCORE_REVIEW)
                return FraudDecision.Review;

            return FraudDecision.Pass;
        }

        private void LogFraudCheck(Payment payment, string ipAddress, int score,
            FraudDecision decision, List<FraudScore> scores)
        {
            if (decision == FraudDecision.Pass) return;

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.ApiCall,
                Target = AuditTarget.Payment,
                TargetId = payment.OrderId,
                ActorId = payment.MerchantId,
                ActorType = "FraudDetection",
                IpAddress = ipAddress,
                IsSuccess = decision != FraudDecision.Block,
                Description = $"이상거래 탐지: {decision} (점수={score}) [{string.Join(", ", scores.Select(s => $"{s.Dimension}:{s.Score}"))}]",
                CorrelationId = payment.CorrelationId,
                CreatedAt = DateTime.UtcNow
            });
        }

        public void AddToBlacklist(string ipAddress, TimeSpan duration)
        {
            _cache.Set($"blacklist:{ipAddress}", true, duration);
        }

        public void RemoveFromBlacklist(string ipAddress)
        {
            _cache.Invalidate($"blacklist:{ipAddress}");
        }
    }

    public class FraudScore
    {
        public string Dimension { get; set; }
        public int Score { get; set; }
        public string Detail { get; set; }
    }

    public class FraudCheckResult
    {
        public FraudDecision Decision { get; set; }
        public int TotalScore { get; set; }
        public List<FraudScore> Scores { get; set; }
        public DateTime EvaluatedAt { get; set; }
        public bool IsBlocked => Decision == FraudDecision.Block;
        public bool NeedsReview => Decision == FraudDecision.Review;
    }

    public enum FraudDecision { Pass, Review, Block }
}
