using System;
using System.ComponentModel.DataAnnotations;
using System.Web.Http;
using CorePlatform.Domain.Entities;
using CorePlatform.Service;

namespace CorePlatform.API.Controllers
{
    /// <summary>
    /// 환불 API 컨트롤러
    /// 엔드포인트: POST /api/refunds, GET /api/refunds/{id},
    ///            POST /api/refunds/{id}/approve, POST /api/refunds/{id}/reject,
    ///            GET /api/refunds
    /// </summary>
    [RoutePrefix("api/refunds")]
    [Authorize]
    public class RefundController : ApiController
    {
        private readonly RefundService _refundService;

        public RefundController(RefundService refundService)
        {
            _refundService = refundService ?? throw new ArgumentNullException(nameof(refundService));
        }

        [HttpPost, Route("")]
        public IHttpActionResult RequestRefund([FromBody] RequestRefundDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var result = _refundService.RequestRefund(
                dto.OriginalTxId, dto.RefundAmount, dto.Reason,
                dto.RequestedBy, dto.RefundAccount);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Created($"api/refunds/{result.RefundId}",
                new { refund_id = result.RefundId, status = result.Status.ToString() });
        }

        [HttpGet, Route("{id:long}")]
        public IHttpActionResult GetRefund(long id)
        {
            return Ok(new { refund_id = id });
        }

        [HttpPost, Route("{id:long}/approve")]
        public IHttpActionResult ApproveRefund(long id, [FromBody] ApproveRefundDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var result = _refundService.ApproveRefund(id, dto.ApprovedBy);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Ok(new { refund_id = id, status = "APPROVED" });
        }

        [HttpPost, Route("{id:long}/reject")]
        public IHttpActionResult RejectRefund(long id, [FromBody] RejectRefundDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var result = _refundService.RejectRefund(id, dto.RejectedBy, dto.Reason);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Ok(new { refund_id = id, status = "REJECTED" });
        }

        [HttpGet, Route("")]
        public IHttpActionResult ListRefunds(
            [FromUri] string merchantId,
            [FromUri] DateTime? from = null,
            [FromUri] DateTime? to = null,
            [FromUri] RefundStatus? status = null,
            [FromUri] int page = 1,
            [FromUri] int pageSize = 50)
        {
            if (string.IsNullOrEmpty(merchantId)) return BadRequest("merchantId is required");

            var refunds = _refundService.GetRefundList(
                merchantId,
                from ?? DateTime.UtcNow.AddDays(-90),
                to ?? DateTime.UtcNow,
                status, page, pageSize);

            return Ok(refunds);
        }
    }

    public class RequestRefundDto
    {
        [Required] public long OriginalTxId { get; set; }
        [Range(100, 100_000_000)] public decimal RefundAmount { get; set; }
        [Required, MaxLength(500)] public string Reason { get; set; }
        [Required] public string RequestedBy { get; set; }
        public string RefundAccount { get; set; }
    }

    public class ApproveRefundDto
    {
        [Required] public string ApprovedBy { get; set; }
    }

    public class RejectRefundDto
    {
        [Required] public string RejectedBy { get; set; }
        [Required] public string Reason { get; set; }
    }
}
