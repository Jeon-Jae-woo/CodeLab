using System;
using System.Security.Cryptography;
using System.Text;

namespace CorePlatform.Infrastructure.Security
{
    /// <summary>
    /// 암호화/해시/서명 유틸리티 — 보안 민감 코드 [PR-6]
    /// AES-256-CBC 암호화, SHA-256 해시, HMAC-SHA256 서명
    /// </summary>
    public static class SecurityHelper
    {
        private static readonly byte[] _encryptionKey = new byte[32];
        private static readonly byte[] _signingKey = new byte[64];

        static SecurityHelper()
        {
            // Key는 환경변수 또는 KeyVault에서 로드 — 하드코딩 절대 금지
            var rawKey = Environment.GetEnvironmentVariable("ENCRYPT_KEY") ?? string.Empty;
            if (!string.IsNullOrEmpty(rawKey))
            {
                var keyBytes = Encoding.UTF8.GetBytes(rawKey);
                Buffer.BlockCopy(keyBytes, 0, _encryptionKey, 0, Math.Min(keyBytes.Length, 32));
            }
        }

        /// <summary>AES-256-CBC로 평문 암호화 — Base64 반환</summary>
        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return string.Empty;
            using var aes = Aes.Create();
            aes.Key = _encryptionKey;
            aes.GenerateIV();
            using var encryptor = aes.CreateEncryptor();
            var plainBytes = Encoding.UTF8.GetBytes(plainText);
            var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
            var result = new byte[aes.IV.Length + cipherBytes.Length];
            Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
            Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);
            return Convert.ToBase64String(result);
        }

        /// <summary>AES-256-CBC 복호화</summary>
        public static string Decrypt(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText)) return string.Empty;
            var fullBytes = Convert.FromBase64String(cipherText);
            using var aes = Aes.Create();
            aes.Key = _encryptionKey;
            var iv = new byte[16];
            Buffer.BlockCopy(fullBytes, 0, iv, 0, 16);
            aes.IV = iv;
            var cipherBytes = new byte[fullBytes.Length - 16];
            Buffer.BlockCopy(fullBytes, 16, cipherBytes, 0, cipherBytes.Length);
            using var decryptor = aes.CreateDecryptor();
            var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }

        /// <summary>SHA-256 해시 — Hex 문자열 반환</summary>
        public static string Hash(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes).ToLower();
        }

        /// <summary>HMAC-SHA256 서명 생성</summary>
        public static string Sign(string data, string secret)
        {
            var keyBytes = Encoding.UTF8.GetBytes(secret);
            var dataBytes = Encoding.UTF8.GetBytes(data);
            using var hmac = new HMACSHA256(keyBytes);
            var signatureBytes = hmac.ComputeHash(dataBytes);
            return Convert.ToBase64String(signatureBytes);
        }

        /// <summary>서명 검증</summary>
        public static bool VerifySignature(string data, string secret, string signature)
        {
            var expected = Sign(data, secret);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(signature)
            );
        }

        /// <summary>카드번호 마스킹 — 앞 6자리 + **** + 뒤 4자리</summary>
        public static string MaskCardNumber(string cardNumber)
        {
            if (string.IsNullOrEmpty(cardNumber) || cardNumber.Length < 10)
                return "****";
            return cardNumber[..6] + "******" + cardNumber[^4..];
        }

        /// <summary>안전한 랜덤 토큰 생성 (32바이트 = 256비트)</summary>
        public static string GenerateSecureToken(int byteLength = 32)
        {
            var randomBytes = RandomNumberGenerator.GetBytes(byteLength);
            return Convert.ToBase64String(randomBytes)
                .Replace("+", "-").Replace("/", "_").TrimEnd('=');
        }
    }
}
