using System;
using System.Web.Mvc;
using MerchantPortal.Domain;
using MerchantPortal.Services;

namespace MerchantPortal.Controllers
{
    /// <summary>가맹점 관리 MVC 컨트롤러</summary>
    public class MerchantController : Controller
    {
        private readonly MerchantService _merchantService;

        public MerchantController(MerchantService merchantService)
        {
            _merchantService = merchantService;
        }

        // GET: /Merchant/Register
        public ActionResult Register()
        {
            return View();
        }

        // POST: /Merchant/Register
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Register(Merchant model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var result = _merchantService.Register(model);
            if (!result.IsSuccess)
            {
                ModelState.AddModelError("", result.ResultMessage);
                return View(model);
            }

            TempData["SuccessMessage"] = $"가맹점 등록 완료. ID: {result.MerchantId}";
            return RedirectToAction("Detail", new { id = result.MerchantId });
        }

        // GET: /Merchant/Detail/{id}
        public ActionResult Detail(string id)
        {
            if (string.IsNullOrEmpty(id))
                return RedirectToAction("Index");

            ViewBag.MerchantId = id;
            return View();
        }

        // POST: /Merchant/Approve/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult Approve(string id)
        {
            var result = _merchantService.Approve(id);
            if (!result.IsSuccess)
            {
                TempData["ErrorMessage"] = result.ResultMessage;
                return RedirectToAction("Detail", new { id });
            }

            TempData["SuccessMessage"] = "가맹점 승인 완료";
            return RedirectToAction("Detail", new { id });
        }

        // POST: /Merchant/ReissueKey/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public ActionResult ReissueKey(string id)
        {
            var result = _merchantService.ReissueApiKey(id);
            if (!result.IsSuccess)
            {
                return Json(new { success = false, message = result.ResultMessage });
            }

            return Json(new
            {
                success = true,
                apiKey = result.ApiKey?.ApiKey,
                message = "API 키 재발급 완료"
            });
        }
    }
}
