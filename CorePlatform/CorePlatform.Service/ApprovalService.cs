using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using CorePlatform.Domain.Entities;
using CorePlatform.Repository;

namespace CorePlatform.Service
{
    /// <summary>
    /// 승인 워크플로우 서비스 — 결재 라인 관리 (CC≈14)
    /// 지원 타입: Refund / SettlementOverride / MerchantLimit / ApiKeyIssue / BatchExecution
    /// </summary>
    public class ApprovalService
    {
        private readonly AuditRepository _auditRepo;
        private readonly NotificationService _notificationService;

        // 인메모리 승인 큐 — 실제 운영 환경은 DB 테이블로 대체
        private readonly ConcurrentDictionary<long, ApprovalRequest> _pendingApprovals = new();
        private long _approvalIdSeq = 1000;

        private static readonly Dictionary<ApprovalType, decimal> AutoApprovalThresholds = new()
        {
            { ApprovalType.Refund, 500_000m },
            { ApprovalType.SettlementOverride, 1_000_000m },
            { ApprovalType.MerchantLimit, 50_000_000m },
            { ApprovalType.ApiKeyIssue, 0m },
            { ApprovalType.BatchExecution, 0m }
        };

        public ApprovalService(AuditRepository auditRepo, NotificationService notificationService)
        {
            _auditRepo = auditRepo;
            _notificationService = notificationService;
        }

        public long RequestApproval(ApprovalType type, string targetId, string merchantId,
            decimal amount, string requestedBy)
        {
            var threshold = AutoApprovalThresholds.GetValueOrDefault(type, 0m);

            // 임계값 미만은 자동 승인 처리
            if (amount > 0 && amount < threshold)
                return AutoApprove(type, targetId, merchantId, amount, requestedBy);

            var id = System.Threading.Interlocked.Increment(ref _approvalIdSeq);
            var request = new ApprovalRequest
            {
                ApprovalId = id,
                Type = type,
                TargetId = targetId,
                MerchantId = merchantId,
                Amount = amount,
                RequestedBy = requestedBy,
                Status = ApprovalStatus.Pending,
                RequestedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(3)
            };

            _pendingApprovals[id] = request;

            // 담당자 알림 (실제 구현은 역할별 담당자 조회 필요)
            _notificationService.SendAsync("ADMIN", NotificationEvent.RefundRequested,
                $"{{\"approval_id\":{id},\"type\":\"{type}\",\"merchant_id\":\"{merchantId}\",\"amount\":{amount}}}");

            LogApprovalEvent(id, "REQUEST", merchantId, type, requestedBy, true);
            return id;
        }

        public ApprovalResult Approve(long approvalId, string approvedBy, string comment = null)
        {
            if (!_pendingApprovals.TryGetValue(approvalId, out var request))
                return ApprovalResult.Fail("NOT_FOUND", "승인 요청을 찾을 수 없습니다.");

            if (request.Status != ApprovalStatus.Pending)
                return ApprovalResult.Fail("INVALID_STATUS", $"이미 처리된 요청: {request.Status}");

            if (request.ExpiresAt < DateTime.UtcNow)
            {
                request.Status = ApprovalStatus.Expired;
                return ApprovalResult.Fail("EXPIRED", "승인 요청이 만료되었습니다.");
            }

            if (request.RequestedBy == approvedBy)
                return ApprovalResult.Fail("SELF_APPROVE", "자신이 요청한 건은 직접 승인할 수 없습니다.");

            request.Status = ApprovalStatus.Approved;
            request.ApprovedBy = approvedBy;
            request.ApprovedAt = DateTime.UtcNow;
            request.Comment = comment;

            LogApprovalEvent(approvalId, "APPROVE", request.MerchantId, request.Type, approvedBy, true);
            return ApprovalResult.Success(approvalId, ApprovalStatus.Approved);
        }

        public ApprovalResult Reject(long approvalId, string rejectedBy, string reason)
        {
            if (!_pendingApprovals.TryGetValue(approvalId, out var request))
                return ApprovalResult.Fail("NOT_FOUND", "승인 요청을 찾을 수 없습니다.");

            if (request.Status != ApprovalStatus.Pending)
                return ApprovalResult.Fail("INVALID_STATUS", $"이미 처리된 요청: {request.Status}");

            request.Status = ApprovalStatus.Rejected;
            request.ApprovedBy = rejectedBy;
            request.ApprovedAt = DateTime.UtcNow;
            request.Comment = reason;

            LogApprovalEvent(approvalId, "REJECT", request.MerchantId, request.Type, rejectedBy, false);
            return ApprovalResult.Success(approvalId, ApprovalStatus.Rejected);
        }

        public IEnumerable<ApprovalRequest> GetPendingApprovals(ApprovalType? type = null)
        {
            return _pendingApprovals.Values
                .Where(r => r.Status == ApprovalStatus.Pending
                         && r.ExpiresAt > DateTime.UtcNow
                         && (type == null || r.Type == type))
                .OrderBy(r => r.RequestedAt)
                .ToList();
        }

        public void ExpireStaleApprovals()
        {
            var now = DateTime.UtcNow;
            foreach (var kv in _pendingApprovals)
            {
                if (kv.Value.Status == ApprovalStatus.Pending && kv.Value.ExpiresAt < now)
                {
                    kv.Value.Status = ApprovalStatus.Expired;
                    LogApprovalEvent(kv.Key, "EXPIRE", kv.Value.MerchantId,
                        kv.Value.Type, "SYSTEM", false);
                }
            }
        }

        private long AutoApprove(ApprovalType type, string targetId, string merchantId,
            decimal amount, string requestedBy)
        {
            var id = System.Threading.Interlocked.Increment(ref _approvalIdSeq);
            _pendingApprovals[id] = new ApprovalRequest
            {
                ApprovalId = id,
                Type = type,
                TargetId = targetId,
                MerchantId = merchantId,
                Amount = amount,
                RequestedBy = requestedBy,
                Status = ApprovalStatus.Approved,
                ApprovedBy = "SYSTEM_AUTO",
                RequestedAt = DateTime.UtcNow,
                ApprovedAt = DateTime.UtcNow
            };
            LogApprovalEvent(id, "AUTO_APPROVE", merchantId, type, "SYSTEM_AUTO", true);
            return id;
        }

        private void LogApprovalEvent(long approvalId, string action, string merchantId,
            ApprovalType type, string actor, bool success)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = action.Contains("APPROVE") ? AuditAction.Approve : AuditAction.Reject,
                Target = AuditTarget.Payment,
                TargetId = approvalId.ToString(),
                ActorId = actor,
                ActorType = actor.Contains("SYSTEM") ? "System" : "Admin",
                IsSuccess = success,
                Description = $"승인워크플로우({action}): type={type}, merchant={merchantId}",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    public class ApprovalRequest
    {
        public long ApprovalId { get; set; }
        public ApprovalType Type { get; set; }
        public string TargetId { get; set; }
        public string MerchantId { get; set; }
        public decimal Amount { get; set; }
        public string RequestedBy { get; set; }
        public ApprovalStatus Status { get; set; }
        public string ApprovedBy { get; set; }
        public string Comment { get; set; }
        public DateTime RequestedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
    }

    public class ApprovalResult
    {
        public bool IsSuccess { get; private set; }
        public long ApprovalId { get; private set; }
        public ApprovalStatus Status { get; private set; }
        public string ErrorCode { get; private set; }
        public string ErrorMessage { get; private set; }

        public static ApprovalResult Success(long id, ApprovalStatus status) =>
            new() { IsSuccess = true, ApprovalId = id, Status = status };

        public static ApprovalResult Fail(string code, string msg) =>
            new() { IsSuccess = false, ErrorCode = code, ErrorMessage = msg };
    }

    public enum ApprovalType { Refund, SettlementOverride, MerchantLimit, ApiKeyIssue, BatchExecution }
    public enum ApprovalStatus { Pending, Approved, Rejected, Expired }
}
