using System;
using System.Text.RegularExpressions;

namespace PayCore.Services
{
    /// <summary>결제 입력값 검증 헬퍼 — CC: 8</summary>
    public static class ValidationHelper
    {
        private static readonly Regex EmailRegex = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        private static readonly Regex PhoneRegex = new Regex(@"^01[0-9]-?\d{3,4}-?\d{4}$");

        public static bool IsValidAmount(long amount, long minAmount = 100, long maxAmount = 50_000_000)
        {
            return amount >= minAmount && amount <= maxAmount;
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return false;
            return EmailRegex.IsMatch(email);
        }

        public static bool IsValidPhone(string phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return false;
            return PhoneRegex.IsMatch(phone);
        }

        public static bool IsValidMerchantId(string merchantId)
        {
            if (string.IsNullOrWhiteSpace(merchantId)) return false;
            if (merchantId.Length < 8 || merchantId.Length > 20) return false;
            return Regex.IsMatch(merchantId, @"^[A-Z0-9_]+$");
        }

        public static bool IsValidOrderNo(string orderNo)
        {
            if (string.IsNullOrWhiteSpace(orderNo)) return false;
            if (orderNo.Length > 64) return false;
            return Regex.IsMatch(orderNo, @"^[A-Za-z0-9\-_]+$");
        }

        public static string MaskCardNo(string cardNo)
        {
            if (string.IsNullOrEmpty(cardNo)) return string.Empty;
            var digits = Regex.Replace(cardNo, @"\D", "");
            if (digits.Length < 8) return "****";
            return digits.Substring(0, 6) + new string('*', digits.Length - 10) + digits.Substring(digits.Length - 4);
        }

        public static long CalcVat(long amount)
        {
            return (long)Math.Round(amount / 11.0);
        }
    }
}
