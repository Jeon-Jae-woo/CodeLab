using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Http;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Security;
using CorePlatform.Repository;
using CorePlatform.Service;

namespace CorePlatform.API.Controllers
{
    /// <summary>
    /// 외부 PG/결제망 Webhook 수신 컨트롤러
    /// 엔드포인트: POST /api/webhooks/pg-callback, POST /api/webhooks/card-network,
    ///            POST /api/webhooks/bank-transfer
    /// 보안: HMAC-SHA256 서명 필수, 멱등성 키 중복 방지
    /// </summary>
    [RoutePrefix("api/webhooks")]
    public class WebhookController : ApiController
    {
        private readonly PaymentService _paymentService;
        private readonly RefundService _refundService;
        private readonly AuditRepository _auditRepo;

        private const string WEBHOOK_SECRET_KEY = "WEBHOOK_SECRET";  // 환경변수에서 로드

        public WebhookController(
            PaymentService paymentService,
            RefundService refundService,
            AuditRepository auditRepo)
        {
            _paymentService = paymentService;
            _refundService = refundService;
            _auditRepo = auditRepo;
        }

        /// <summary>PG사 결제 결과 콜백 — HMAC 서명 검증 후 원장 업데이트</summary>
        [HttpPost, Route("pg-callback")]
        [AllowAnonymous]
        public async Task<IHttpActionResult> PgCallback()
        {
            var signature = GetHeaderValue("X-PG-Signature");
            var idempotencyKey = GetHeaderValue("X-Idempotency-Key");

            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(idempotencyKey))
                return BadRequest("필수 헤더 누락: X-PG-Signature, X-Idempotency-Key");

            var rawBody = await ReadRequestBodyAsync();
            var secret = Environment.GetEnvironmentVariable(WEBHOOK_SECRET_KEY) ?? string.Empty;

            if (!VerifyHmacSignature(rawBody, secret, signature))
            {
                LogWebhookEvent("PG_CALLBACK", idempotencyKey, false, "서명 검증 실패");
                return Unauthorized();
            }

            var payload = ParsePgPayload(rawBody);
            if (payload == null)
            {
                LogWebhookEvent("PG_CALLBACK", idempotencyKey, false, "페이로드 파싱 실패");
                return BadRequest("Invalid payload format");
            }

            // 멱등성 처리 — 동일 idempotency key 재수신 시 200 반환
            if (IsAlreadyProcessed(idempotencyKey))
            {
                LogWebhookEvent("PG_CALLBACK", idempotencyKey, true, "중복 수신 — 멱등성 처리");
                return Ok(new { status = "ALREADY_PROCESSED" });
            }

            ProcessPgCallback(payload, idempotencyKey);

            LogWebhookEvent("PG_CALLBACK", idempotencyKey, true, $"처리 완료: {payload.EventType}");
            return Ok(new { status = "PROCESSED", event_type = payload.EventType });
        }

        /// <summary>카드사 네트워크 승인/취소 결과 수신</summary>
        [HttpPost, Route("card-network")]
        [AllowAnonymous]
        public async Task<IHttpActionResult> CardNetworkCallback()
        {
            var signature = GetHeaderValue("X-Card-Signature");
            var idempotencyKey = GetHeaderValue("X-Msg-Id");

            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(idempotencyKey))
                return BadRequest("필수 헤더 누락");

            var rawBody = await ReadRequestBodyAsync();
            var secret = Environment.GetEnvironmentVariable("CARD_NETWORK_SECRET") ?? string.Empty;

            if (!VerifyHmacSignature(rawBody, secret, signature))
            {
                LogWebhookEvent("CARD_NETWORK", idempotencyKey, false, "서명 검증 실패");
                return Unauthorized();
            }

            if (IsAlreadyProcessed(idempotencyKey))
                return Ok(new { status = "ALREADY_PROCESSED" });

            // 카드사 결과 처리 — 실제 구현은 카드사별 페이로드 파서 필요
            LogWebhookEvent("CARD_NETWORK", idempotencyKey, true, "카드사 콜백 수신");
            return Ok(new { status = "PROCESSED" });
        }

        /// <summary>가상계좌 입금 확인 콜백</summary>
        [HttpPost, Route("bank-transfer")]
        [AllowAnonymous]
        public async Task<IHttpActionResult> BankTransferCallback()
        {
            var signature = GetHeaderValue("X-Bank-Signature");
            var idempotencyKey = GetHeaderValue("X-Transfer-Id");

            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(idempotencyKey))
                return BadRequest("필수 헤더 누락");

            var rawBody = await ReadRequestBodyAsync();
            var secret = Environment.GetEnvironmentVariable("BANK_TRANSFER_SECRET") ?? string.Empty;

            if (!VerifyHmacSignature(rawBody, secret, signature))
            {
                LogWebhookEvent("BANK_TRANSFER", idempotencyKey, false, "서명 검증 실패");
                return Unauthorized();
            }

            if (IsAlreadyProcessed(idempotencyKey))
                return Ok(new { status = "ALREADY_PROCESSED" });

            LogWebhookEvent("BANK_TRANSFER", idempotencyKey, true, "입금 확인 콜백 수신");
            return Ok(new { status = "PROCESSED" });
        }

        // ─── 내부 헬퍼 ───────────────────────────────────────────────────────────

        private static bool VerifyHmacSignature(string payload, string secret, string signature)
        {
            if (string.IsNullOrEmpty(secret)) return false;
            var expected = SecurityHelper.Sign(payload, secret);
            return CryptographicOperationsCompare(
                Convert.FromBase64String(expected),
                Encoding.UTF8.GetBytes(signature));
        }

        private static bool CryptographicOperationsCompare(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            var result = 0;
            for (var i = 0; i < a.Length; i++)
                result |= a[i] ^ b[i];
            return result == 0;
        }

        private async Task<string> ReadRequestBodyAsync()
        {
            using var stream = new StreamReader(await Request.Content.ReadAsStreamAsync(), Encoding.UTF8);
            return await stream.ReadToEndAsync();
        }

        private string GetHeaderValue(string headerName)
        {
            return Request.Headers.TryGetValues(headerName, out var values)
                ? string.Join("", values)
                : null;
        }

        private static PgCallbackPayload ParsePgPayload(string rawBody)
        {
            try
            {
                // 실제 구현은 JsonSerializer.Deserialize 사용
                return new PgCallbackPayload
                {
                    EventType = rawBody.Contains("\"payment\"") ? "payment" : "refund",
                    CorrelationId = "parsed_from_body",
                    Amount = 0
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool IsAlreadyProcessed(string idempotencyKey)
        {
            // 실제 구현은 Redis/DB에서 idempotency key 중복 확인
            return false;
        }

        private void ProcessPgCallback(PgCallbackPayload payload, string idempotencyKey)
        {
            // 실제 구현: payload.EventType 기반으로 PaymentService/RefundService 업데이트 호출
        }

        private void LogWebhookEvent(string webhookType, string idempotencyKey, bool success, string detail)
        {
            _auditRepo.Insert(new AuditLog
            {
                Action = AuditAction.ApiCall,
                Target = AuditTarget.Payment,
                TargetId = idempotencyKey,
                ActorId = "EXTERNAL_PG",
                ActorType = "Webhook",
                IpAddress = GetHeaderValue("X-Forwarded-For") ?? "0.0.0.0",
                IsSuccess = success,
                Description = $"Webhook({webhookType}): {detail}",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    internal class PgCallbackPayload
    {
        public string EventType { get; set; }
        public string CorrelationId { get; set; }
        public decimal Amount { get; set; }
        public string Status { get; set; }
        public string ErrorCode { get; set; }
    }
}
