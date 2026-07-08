using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace CorePlatform.Infrastructure.Security
{
    /// <summary>
    /// JWT/API 토큰 발급·검증·폐기 관리자
    /// 메모리 기반 revocation 목록 보관 — 분산 환경 시 Redis 교체 필요
    /// </summary>
    public class TokenManager
    {
        private readonly ConcurrentDictionary<string, TokenEntry> _activeTokens = new();
        private readonly ConcurrentDictionary<string, DateTime> _revokedJtis = new();
        private static readonly TimeSpan AccessTokenTtl = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan RefreshTokenTtl = TimeSpan.FromDays(7);

        public string IssueAccessToken(string merchantId, string[] roles)
        {
            var jti = Guid.NewGuid().ToString("N");
            var token = BuildToken(jti, merchantId, roles, AccessTokenTtl);
            _activeTokens[jti] = new TokenEntry
            {
                Jti = jti,
                MerchantId = merchantId,
                Roles = roles,
                IssuedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.Add(AccessTokenTtl),
                TokenType = "access"
            };
            return token;
        }

        public string IssueRefreshToken(string merchantId)
        {
            var jti = Guid.NewGuid().ToString("N");
            var token = BuildToken(jti, merchantId, Array.Empty<string>(), RefreshTokenTtl);
            _activeTokens[jti] = new TokenEntry
            {
                Jti = jti,
                MerchantId = merchantId,
                Roles = Array.Empty<string>(),
                IssuedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.Add(RefreshTokenTtl),
                TokenType = "refresh"
            };
            return token;
        }

        public TokenValidationResult Validate(string token)
        {
            if (string.IsNullOrEmpty(token))
                return TokenValidationResult.Fail("토큰이 비어있습니다.");

            var jti = ExtractJti(token);
            if (jti == null)
                return TokenValidationResult.Fail("토큰 형식이 올바르지 않습니다.");

            if (_revokedJtis.ContainsKey(jti))
                return TokenValidationResult.Fail("폐기된 토큰입니다.");

            if (!_activeTokens.TryGetValue(jti, out var entry))
                return TokenValidationResult.Fail("등록되지 않은 토큰입니다.");

            if (entry.ExpiresAt < DateTime.UtcNow)
            {
                Revoke(jti);
                return TokenValidationResult.Fail("만료된 토큰입니다.");
            }

            return TokenValidationResult.Success(entry);
        }

        public bool Revoke(string jti)
        {
            if (_activeTokens.TryRemove(jti, out _))
            {
                _revokedJtis[jti] = DateTime.UtcNow;
                return true;
            }
            return false;
        }

        public void RevokeAllForMerchant(string merchantId)
        {
            foreach (var kv in _activeTokens)
            {
                if (kv.Value.MerchantId == merchantId)
                    Revoke(kv.Key);
            }
        }

        public void PurgeExpiredRevocations(TimeSpan retentionPeriod)
        {
            var cutoff = DateTime.UtcNow - retentionPeriod;
            foreach (var kv in _revokedJtis)
            {
                if (kv.Value < cutoff)
                    _revokedJtis.TryRemove(kv.Key, out _);
            }
        }

        private static string BuildToken(string jti, string subject, string[] roles, TimeSpan ttl)
        {
            // 실제 구현 시 JwtSecurityTokenHandler 사용 — 여기서는 서명 포함 구조체 시뮬레이션
            var header = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{{\"alg\":\"HS256\",\"typ\":\"JWT\"}}"));
            var payload = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(
                $"{{\"jti\":\"{jti}\",\"sub\":\"{subject}\",\"roles\":\"{string.Join(",", roles)}\",\"exp\":{DateTimeOffset.UtcNow.Add(ttl).ToUnixTimeSeconds()}}}"));
            var signature = SecurityHelper.Sign($"{header}.{payload}", jti);
            return $"{header}.{payload}.{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(signature))}";
        }

        private static string ExtractJti(string token)
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return null;
            try
            {
                var payloadJson = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
                // 실제 구현은 JsonSerializer.Deserialize 사용
                var jtiStart = payloadJson.IndexOf("\"jti\":\"", StringComparison.Ordinal) + 7;
                var jtiEnd = payloadJson.IndexOf('"', jtiStart);
                return jtiStart >= 7 ? payloadJson[jtiStart..jtiEnd] : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public class TokenEntry
    {
        public string Jti { get; set; }
        public string MerchantId { get; set; }
        public string[] Roles { get; set; }
        public DateTime IssuedAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string TokenType { get; set; }
    }

    public class TokenValidationResult
    {
        public bool IsValid { get; private set; }
        public string ErrorMessage { get; private set; }
        public TokenEntry Entry { get; private set; }

        public static TokenValidationResult Success(TokenEntry entry) =>
            new() { IsValid = true, Entry = entry };

        public static TokenValidationResult Fail(string message) =>
            new() { IsValid = false, ErrorMessage = message };
    }
}
