using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Web.Http;
using CorePlatform.Domain.Entities;
using CorePlatform.Infrastructure.Security;
using CorePlatform.Service;

namespace CorePlatform.API.Controllers
{
    /// <summary>
    /// 결제 API 컨트롤러
    /// 엔드포인트: POST /api/payments, GET /api/payments/{txId},
    ///            POST /api/payments/{txId}/cancel, GET /api/payments
    /// </summary>
    [RoutePrefix("api/payments")]
    [Authorize]
    public class PaymentController : ApiController
    {
        private readonly PaymentService _paymentService;

        public PaymentController(PaymentService paymentService)
        {
            _paymentService = paymentService ?? throw new ArgumentNullException(nameof(paymentService));
        }

        /// <summary>결제 요청 — HMAC 서명 검증 필수</summary>
        [HttpPost, Route("")]
        public IHttpActionResult CreatePayment([FromBody] CreatePaymentDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var signature = Request.Headers.Authorization?.Parameter;
            if (!VerifyRequestSignature(dto, signature))
                return Unauthorized();

            var request = new PaymentRequest
            {
                MerchantId = dto.MerchantId,
                OrderId = dto.OrderId,
                Amount = dto.Amount,
                Currency = dto.Currency ?? "KRW",
                MaskedCardNumber = SecurityHelper.MaskCardNumber(dto.CardNumber),
                CardType = dto.CardType,
                Installment = dto.Installment,
                Channel = dto.Channel ?? "API",
                IpAddress = GetClientIp(),
                UserAgent = Request.Headers.UserAgent?.ToString(),
                CorrelationId = dto.CorrelationId ?? Guid.NewGuid().ToString("N")
            };

            var result = _paymentService.ProcessPayment(request);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Created($"api/payments/{result.TxId}",
                new { tx_id = result.TxId, pg_tx_id = result.PgTxId, status = "SUCCESS" });
        }

        [HttpGet, Route("{txId:long}")]
        public IHttpActionResult GetPayment(long txId)
        {
            // 실제 구현 시 merchantId로 소유권 검증 필요
            return Ok(new { tx_id = txId });
        }

        [HttpPost, Route("{txId:long}/cancel")]
        public IHttpActionResult CancelPayment(long txId, [FromBody] CancelPaymentDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var result = _paymentService.CancelPayment(
                txId, dto.CancelAmount, dto.Reason, GetActorId());

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Ok(new { tx_id = txId, status = "CANCELLED" });
        }

        [HttpGet, Route("")]
        public IHttpActionResult ListPayments(
            [FromUri] string merchantId,
            [FromUri] DateTime? from = null,
            [FromUri] DateTime? to = null,
            [FromUri] PaymentStatus? status = null,
            [FromUri] int page = 1,
            [FromUri] int pageSize = 50)
        {
            if (string.IsNullOrEmpty(merchantId))
                return BadRequest("merchantId is required");

            var fromDate = from ?? DateTime.UtcNow.AddDays(-30);
            var toDate = to ?? DateTime.UtcNow;

            if (pageSize > 200) pageSize = 200;

            var payments = _paymentService.GetPaymentHistory(
                merchantId, fromDate, toDate, status, page, pageSize);

            return Ok(payments);
        }

        private bool VerifyRequestSignature(CreatePaymentDto dto, string signature)
        {
            if (string.IsNullOrEmpty(signature)) return false;
            var data = $"{dto.MerchantId}|{dto.OrderId}|{dto.Amount}";
            return SecurityHelper.VerifySignature(data, dto.MerchantId, signature);
        }

        private string GetClientIp()
        {
            // X-Forwarded-For 헤더에서 실제 클라이언트 IP 추출
            if (Request.Headers.TryGetValues("X-Forwarded-For", out var values))
                return string.Join(",", values).Split(',')[0].Trim();
            return "0.0.0.0";
        }

        private static string GetActorId()
        {
            // JWT Claims에서 actorId 추출 — 실제 구현 필요
            return "unknown";
        }
    }

    public class CreatePaymentDto
    {
        [Required] public string MerchantId { get; set; }
        [Required] public string OrderId { get; set; }
        [Range(1, 100_000_000)] public decimal Amount { get; set; }
        public string Currency { get; set; }
        [Required] public string CardNumber { get; set; }
        public string CardType { get; set; }
        [Range(0, 36)] public int Installment { get; set; }
        public string Channel { get; set; }
        public string CorrelationId { get; set; }
    }

    public class CancelPaymentDto
    {
        [Range(1, 100_000_000)] public decimal CancelAmount { get; set; }
        [Required] public string Reason { get; set; }
    }
}
