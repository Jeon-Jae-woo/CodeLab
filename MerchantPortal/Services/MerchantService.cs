using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MerchantPortal.Domain;
using MerchantPortal.Repository;

namespace MerchantPortal.Services
{
    /// <summary>가맹점 등록/심사/API키 관리 서비스</summary>
    public class MerchantService
    {
        private readonly MerchantRepository _merchantRepo;

        public MerchantService(string connectionString)
        {
            _merchantRepo = new MerchantRepository(connectionString);
        }

        /// <summary>가맹점 등록 — CC: 12</summary>
        public MerchantResult Register(Merchant merchant)
        {
            if (merchant == null)
                throw new ArgumentNullException(nameof(merchant));
            if (string.IsNullOrEmpty(merchant.MerchantName))
                return Fail("MR001", "가맹점명이 없습니다");
            if (!IsValidBusinessNo(merchant.BusinessNo))
                return Fail("MR002", "사업자등록번호 형식이 올바르지 않습니다");
            if (string.IsNullOrEmpty(merchant.RepName))
                return Fail("MR003", "대표자명이 없습니다");
            if (!IsValidEmail(merchant.Email))
                return Fail("MR004", "이메일 형식이 올바르지 않습니다");
            if (!IsValidPhone(merchant.Phone))
                return Fail("MR005", "전화번호 형식이 올바르지 않습니다");

            string merchantId = GenerateMerchantId(merchant.BusinessNo);
            var existing = _merchantRepo.GetById(merchantId);
            if (existing != null)
                return Fail("MR006", "이미 등록된 사업자번호입니다");

            merchant.MerchantId = merchantId;
            merchant.DailyLimit = merchant.DailyLimit <= 0 ? 10_000_000 : merchant.DailyLimit;
            merchant.MonthlyLimit = merchant.MonthlyLimit <= 0 ? 100_000_000 : merchant.MonthlyLimit;

            bool inserted = _merchantRepo.Insert(merchant);
            if (!inserted)
                return Fail("MR007", "가맹점 등록에 실패했습니다");

            return new MerchantResult
            {
                IsSuccess = true,
                ResultCode = "0000",
                ResultMessage = "가맹점 등록 완료 (심사 대기)",
                MerchantId = merchantId
            };
        }

        /// <summary>가맹점 심사 승인 처리 — CC: 9</summary>
        public MerchantResult Approve(string merchantId)
        {
            if (string.IsNullOrEmpty(merchantId))
                return Fail("MA001", "가맹점 ID가 없습니다");

            var merchant = _merchantRepo.GetById(merchantId);
            if (merchant == null)
                return Fail("MA002", "가맹점 정보를 찾을 수 없습니다");
            if (merchant.Status == MerchantStatus.Active)
                return Fail("MA003", "이미 승인된 가맹점입니다");
            if (merchant.Status == MerchantStatus.Terminated)
                return Fail("MA004", "해지된 가맹점은 재승인할 수 없습니다");
            if (merchant.Status == MerchantStatus.Suspended)
                return Fail("MA005", "정지 상태의 가맹점입니다. 정지 해제 후 승인하세요");

            _merchantRepo.UpdateStatus(merchantId, MerchantStatus.Active);

            var apiKey = IssueApiKey(merchantId);
            _merchantRepo.InsertApiKey(apiKey);

            return new MerchantResult
            {
                IsSuccess = true,
                ResultCode = "0000",
                ResultMessage = "가맹점 승인 완료",
                MerchantId = merchantId,
                ApiKey = apiKey
            };
        }

        /// <summary>API 키 재발급 — CC: 7</summary>
        public MerchantResult ReissueApiKey(string merchantId)
        {
            if (string.IsNullOrEmpty(merchantId))
                return Fail("MK001", "가맹점 ID가 없습니다");

            var merchant = _merchantRepo.GetById(merchantId);
            if (merchant == null)
                return Fail("MK002", "가맹점 정보를 찾을 수 없습니다");
            if (merchant.Status != MerchantStatus.Active)
                return Fail("MK003", "활성 상태의 가맹점만 API 키를 재발급할 수 있습니다");

            _merchantRepo.RevokeApiKey(merchantId);

            var newKey = IssueApiKey(merchantId);
            _merchantRepo.InsertApiKey(newKey);

            return new MerchantResult
            {
                IsSuccess = true,
                ResultCode = "0000",
                ResultMessage = "API 키 재발급 완료",
                MerchantId = merchantId,
                ApiKey = newKey
            };
        }

        private MerchantApiKey IssueApiKey(string merchantId)
        {
            return new MerchantApiKey
            {
                MerchantId = merchantId,
                ApiKey = "PL-" + GenerateRandomKey(32),
                SecretKey = GenerateRandomKey(64),
                IsActive = true,
                IssuedAt = DateTime.Now,
                ExpiredAt = DateTime.Now.AddYears(1)
            };
        }

        private string GenerateRandomKey(int length)
        {
            using (var rng = new RNGCryptoServiceProvider())
            {
                var bytes = new byte[length];
                rng.GetBytes(bytes);
                return Convert.ToBase64String(bytes)
                    .Replace("+", "")
                    .Replace("/", "")
                    .Replace("=", "")
                    .Substring(0, length);
            }
        }

        private string GenerateMerchantId(string businessNo)
        {
            var clean = Regex.Replace(businessNo, @"\D", "");
            return "MER" + clean;
        }

        private bool IsValidBusinessNo(string businessNo)
        {
            if (string.IsNullOrEmpty(businessNo)) return false;
            var digits = Regex.Replace(businessNo, @"\D", "");
            return digits.Length == 10;
        }

        private bool IsValidEmail(string email)
        {
            if (string.IsNullOrEmpty(email)) return false;
            return Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        }

        private bool IsValidPhone(string phone)
        {
            if (string.IsNullOrEmpty(phone)) return false;
            return Regex.IsMatch(phone, @"^0\d{1,2}-?\d{3,4}-?\d{4}$");
        }

        private MerchantResult Fail(string code, string message)
            => new MerchantResult { IsSuccess = false, ResultCode = code, ResultMessage = message };
    }
}
