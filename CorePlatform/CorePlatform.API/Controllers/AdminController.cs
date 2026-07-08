using System;
using System.ComponentModel.DataAnnotations;
using System.Web.Http;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Security;
using CorePlatform.Repository;
using CorePlatform.Service;

namespace CorePlatform.API.Controllers
{
    /// <summary>
    /// 관리자 API 컨트롤러 — 가맹점 관리 / 한도 설정 / API 키 관리 / 배치 실행
    /// 엔드포인트: /api/admin/merchants, /api/admin/merchants/{id}/status,
    ///            /api/admin/merchants/{id}/limits, /api/admin/merchants/{id}/apikeys,
    ///            /api/admin/batches/{type}/run
    /// </summary>
    [RoutePrefix("api/admin")]
    [Authorize(Roles = "Admin,Operator")]
    public class AdminController : ApiController
    {
        private readonly MerchantRepository _merchantRepo;
        private readonly BatchProcessor _batchProcessor;
        private readonly AuditRepository _auditRepo;
        private readonly TokenManager _tokenManager;

        public AdminController(
            MerchantRepository merchantRepo,
            BatchProcessor batchProcessor,
            AuditRepository auditRepo,
            TokenManager tokenManager)
        {
            _merchantRepo = merchantRepo;
            _batchProcessor = batchProcessor;
            _auditRepo = auditRepo;
            _tokenManager = tokenManager;
        }

        // ─── 가맹점 관리 ─────────────────────────────────────────────────────────

        [HttpGet, Route("merchants")]
        public IHttpActionResult ListMerchants(
            [FromUri] MerchantStatus? status = null,
            [FromUri] string category = null,
            [FromUri] int page = 1,
            [FromUri] int pageSize = 100)
        {
            var merchants = _merchantRepo.List(status, category, page, pageSize);
            return Ok(merchants);
        }

        [HttpPost, Route("merchants")]
        public IHttpActionResult CreateMerchant([FromBody] CreateMerchantDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var merchant = new Merchant
            {
                BusinessName = dto.BusinessName,
                BusinessRegistrationNo = dto.BusinessRegistrationNo,
                RepresentativeName = dto.RepresentativeName,
                Email = dto.Email,
                Phone = dto.Phone,
                Category = dto.Category,
                SettlementCycle = dto.SettlementCycle,
                BankCode = dto.BankCode,
                BankAccount = dto.BankAccount
            };

            var merchantId = _merchantRepo.Insert(merchant);

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Create,
                Target = AuditTarget.Merchant,
                TargetId = merchantId,
                ActorId = User?.Identity?.Name ?? "unknown",
                ActorType = "Admin",
                IsSuccess = true,
                Description = $"가맹점 생성: {dto.BusinessName}",
                CreatedAt = DateTime.UtcNow
            });

            return Created($"api/admin/merchants/{merchantId}", new { merchant_id = merchantId });
        }

        [HttpPatch, Route("merchants/{id}/status")]
        public IHttpActionResult UpdateMerchantStatus(string id, [FromBody] UpdateStatusDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var actorId = User?.Identity?.Name ?? "unknown";
            var updated = _merchantRepo.UpdateStatus(id, dto.Status, dto.Reason, actorId);

            if (!updated)
                return NotFound();

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Update,
                Target = AuditTarget.Merchant,
                TargetId = id,
                ActorId = actorId,
                ActorType = "Admin",
                IsSuccess = true,
                Description = $"가맹점 상태 변경: {dto.Status}, 사유={dto.Reason}",
                CreatedAt = DateTime.UtcNow
            });

            return Ok(new { merchant_id = id, status = dto.Status.ToString() });
        }

        [HttpPut, Route("merchants/{id}/limits")]
        public IHttpActionResult UpdateMerchantLimit(string id, [FromBody] UpdateLimitDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var actorId = User?.Identity?.Name ?? "unknown";
            var updated = _merchantRepo.UpdateLimit(
                id, dto.DailyLimit, dto.SingleTxLimit, dto.MonthlyLimit, actorId);

            if (!updated)
                return NotFound();

            return Ok(new { merchant_id = id, updated = true });
        }

        // ─── API 키 관리 ─────────────────────────────────────────────────────────

        [HttpPost, Route("merchants/{id}/apikeys")]
        public IHttpActionResult IssueApiKey(string id, [FromBody] IssueApiKeyDto dto)
        {
            var rawKey = SecurityHelper.GenerateSecureToken(32);
            var keyPrefix = rawKey[..8];
            var keyHash = SecurityHelper.Hash(rawKey);
            var expiresAt = DateTime.UtcNow.AddDays(dto.ValidityDays > 0 ? dto.ValidityDays : 365);

            var keyId = _merchantRepo.InsertApiKey(id, keyHash, keyPrefix, expiresAt);

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Create,
                Target = AuditTarget.ApiKey,
                TargetId = keyId.ToString(),
                ActorId = User?.Identity?.Name ?? "unknown",
                ActorType = "Admin",
                IsSuccess = true,
                Description = $"API 키 발급: merchant={id}, prefix={keyPrefix}, expires={expiresAt:yyyy-MM-dd}",
                CreatedAt = DateTime.UtcNow
            });

            // rawKey는 이 응답에서만 1회 반환 — 이후 조회 불가
            return Ok(new { key_id = keyId, api_key = rawKey, prefix = keyPrefix, expires_at = expiresAt });
        }

        [HttpDelete, Route("merchants/{id}/apikeys/{keyId:long}")]
        public IHttpActionResult RevokeApiKey(string id, long keyId, [FromBody] RevokeKeyDto dto)
        {
            var actorId = User?.Identity?.Name ?? "unknown";
            var revoked = _merchantRepo.RevokeApiKey(keyId, actorId, dto.Reason);

            if (!revoked)
                return NotFound();

            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.Delete,
                Target = AuditTarget.ApiKey,
                TargetId = keyId.ToString(),
                ActorId = actorId,
                ActorType = "Admin",
                IsSuccess = true,
                Description = $"API 키 폐기: merchant={id}, key_id={keyId}, reason={dto.Reason}",
                CreatedAt = DateTime.UtcNow
            });

            return Ok(new { key_id = keyId, revoked = true });
        }

        // ─── 배치 실행 ───────────────────────────────────────────────────────────

        [HttpPost, Route("batches/{type}/run")]
        [Authorize(Roles = "Admin")]
        public IHttpActionResult RunBatch(string type, [FromBody] RunBatchDto dto)
        {
            BatchReport report;

            switch (type.ToUpper())
            {
                case "DAILY_SETTLEMENT":
                    report = _batchProcessor.RunDailySettlementBatch(dto.TargetDate ?? DateTime.UtcNow.AddDays(-1));
                    break;
                case "MONTHLY_SETTLEMENT":
                    var year = dto.Year ?? DateTime.UtcNow.AddMonths(-1).Year;
                    var month = dto.Month ?? DateTime.UtcNow.AddMonths(-1).Month;
                    report = _batchProcessor.RunMonthlySettlementBatch(year, month);
                    break;
                case "NOTIFICATION_RETRY":
                    report = _batchProcessor.RunNotificationRetryBatch();
                    break;
                case "APIKEY_EXPIRATION":
                    report = _batchProcessor.RunApiKeyExpirationBatch();
                    break;
                default:
                    return BadRequest($"알 수 없는 배치 타입: {type}");
            }

            return Ok(new
            {
                batch_type = report.BatchType,
                status = report.Status.ToString(),
                total = report.TotalCount,
                success = report.SuccessCount,
                fail = report.FailCount,
                duration_ms = report.Duration.TotalMilliseconds
            });
        }
    }

    public class CreateMerchantDto
    {
        [Required, MaxLength(100)] public string BusinessName { get; set; }
        [Required, MaxLength(20)] public string BusinessRegistrationNo { get; set; }
        [Required, MaxLength(50)] public string RepresentativeName { get; set; }
        [Required, EmailAddress] public string Email { get; set; }
        [Required, Phone] public string Phone { get; set; }
        [Required] public string Category { get; set; }
        [Required] public string SettlementCycle { get; set; }
        [Required] public string BankCode { get; set; }
        [Required] public string BankAccount { get; set; }
    }

    public class UpdateStatusDto
    {
        public MerchantStatus Status { get; set; }
        [Required] public string Reason { get; set; }
    }

    public class UpdateLimitDto
    {
        [Range(0, 1_000_000_000)] public decimal DailyLimit { get; set; }
        [Range(0, 100_000_000)] public decimal SingleTxLimit { get; set; }
        [Range(0, 10_000_000_000)] public decimal MonthlyLimit { get; set; }
    }

    public class IssueApiKeyDto
    {
        [Range(1, 3650)] public int ValidityDays { get; set; }
    }

    public class RevokeKeyDto
    {
        [Required] public string Reason { get; set; }
    }

    public class RunBatchDto
    {
        public DateTime? TargetDate { get; set; }
        public int? Year { get; set; }
        public int? Month { get; set; }
    }
}
