using System;
using System.ComponentModel.DataAnnotations;
using System.Web.Http;
using CorePlatform.Service;

namespace CorePlatform.API.Controllers
{
    /// <summary>
    /// 정산 API 컨트롤러
    /// 엔드포인트: POST /api/settlements/daily, POST /api/settlements/monthly,
    ///            POST /api/settlements/{id}/approve, POST /api/settlements/{id}/reject,
    ///            GET /api/settlements
    /// </summary>
    [RoutePrefix("api/settlements")]
    [Authorize]
    public class SettlementController : ApiController
    {
        private readonly SettlementService _settlementService;

        public SettlementController(SettlementService settlementService)
        {
            _settlementService = settlementService ?? throw new ArgumentNullException(nameof(settlementService));
        }

        [HttpPost, Route("daily")]
        public IHttpActionResult RunDailySettlement([FromBody] DailySettlementDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var result = _settlementService.RunDailySettlement(dto.MerchantId, dto.TargetDate);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Ok(new { settlement_id = result.SettlementId, net_amount = result.NetAmount });
        }

        [HttpPost, Route("monthly")]
        public IHttpActionResult RunMonthlySettlement([FromBody] MonthlySettlementDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var result = _settlementService.RunMonthlySettlement(dto.MerchantId, dto.Year, dto.Month);

            if (!result.IsSuccess)
                return Content(System.Net.HttpStatusCode.UnprocessableEntity,
                    new { error_code = result.ErrorCode, message = result.ErrorMessage });

            return Ok(new { settlement_id = result.SettlementId, net_amount = result.NetAmount });
        }

        [HttpPost, Route("{id:long}/approve")]
        public IHttpActionResult ApproveSettlement(long id, [FromBody] ApprovalActionDto dto)
        {
            var approved = _settlementService.ApproveSettlement(id, dto.ActorId);
            if (!approved)
                return InternalServerError(new Exception("승인 처리에 실패했습니다."));

            return Ok(new { settlement_id = id, status = "APPROVED" });
        }

        [HttpPost, Route("{id:long}/reject")]
        public IHttpActionResult RejectSettlement(long id, [FromBody] RejectionDto dto)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var rejected = _settlementService.RejectSettlement(id, dto.ActorId, dto.Reason);
            if (!rejected)
                return InternalServerError(new Exception("거부 처리에 실패했습니다."));

            return Ok(new { settlement_id = id, status = "REJECTED" });
        }

        [HttpGet, Route("")]
        public IHttpActionResult ListSettlements(
            [FromUri] string merchantId,
            [FromUri] int fromYear = 0,
            [FromUri] int fromMonth = 0,
            [FromUri] int toYear = 0,
            [FromUri] int toMonth = 0)
        {
            if (string.IsNullOrEmpty(merchantId)) return BadRequest("merchantId is required");

            var now = DateTime.UtcNow;
            var from = fromYear > 0 ? new DateTime(fromYear, fromMonth, 1) : now.AddMonths(-6);
            var to = toYear > 0 ? new DateTime(toYear, toMonth, 1) : now;

            var settlements = _settlementService.GetSettlementHistory(
                merchantId, from.Year, from.Month, to.Year, to.Month);

            return Ok(settlements);
        }
    }

    public class DailySettlementDto
    {
        [Required] public string MerchantId { get; set; }
        public DateTime TargetDate { get; set; } = DateTime.UtcNow.AddDays(-1);
    }

    public class MonthlySettlementDto
    {
        [Required] public string MerchantId { get; set; }
        [Range(2020, 2099)] public int Year { get; set; }
        [Range(1, 12)] public int Month { get; set; }
    }

    public class ApprovalActionDto
    {
        [Required] public string ActorId { get; set; }
    }

    public class RejectionDto
    {
        [Required] public string ActorId { get; set; }
        [Required] public string Reason { get; set; }
    }
}
