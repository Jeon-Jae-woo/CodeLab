using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace CorePlatform.Infrastructure.Cache
{
    /// <summary>
    /// 인메모리 캐시 관리자 — TTL 기반 자동 만료, 태그 기반 일괄 무효화
    /// 분산 환경 전환 시 Redis IDistributedCache 어댑터로 교체
    /// </summary>
    public class CacheManager
    {
        private readonly ConcurrentDictionary<string, CacheEntry> _store = new();
        private readonly ConcurrentDictionary<string, HashSet<string>> _tagIndex = new();
        private static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(10);

        public void Set<T>(string key, T value, TimeSpan? ttl = null, string[] tags = null)
        {
            var entry = new CacheEntry
            {
                Value = value,
                ExpiresAt = DateTime.UtcNow.Add(ttl ?? DefaultTtl),
                Tags = tags ?? Array.Empty<string>()
            };
            _store[key] = entry;

            if (tags != null)
            {
                foreach (var tag in tags)
                {
                    _tagIndex.GetOrAdd(tag, _ => new HashSet<string>()).Add(key);
                }
            }
        }

        public bool TryGet<T>(string key, out T value)
        {
            if (_store.TryGetValue(key, out var entry) && entry.ExpiresAt > DateTime.UtcNow)
            {
                value = (T)entry.Value;
                return true;
            }
            _store.TryRemove(key, out _);
            value = default;
            return false;
        }

        public T GetOrSet<T>(string key, Func<T> factory, TimeSpan? ttl = null, string[] tags = null)
        {
            if (TryGet<T>(key, out var cached))
                return cached;

            var value = factory();
            Set(key, value, ttl, tags);
            return value;
        }

        public void Invalidate(string key) => _store.TryRemove(key, out _);

        public void InvalidateByTag(string tag)
        {
            if (!_tagIndex.TryGetValue(tag, out var keys)) return;
            foreach (var key in keys.ToList())
                _store.TryRemove(key, out _);
            _tagIndex.TryRemove(tag, out _);
        }

        public void InvalidateByPrefix(string prefix)
        {
            var keysToRemove = _store.Keys.Where(k => k.StartsWith(prefix)).ToList();
            foreach (var key in keysToRemove)
                _store.TryRemove(key, out _);
        }

        public void Clear() => _store.Clear();

        public int Count => _store.Count(kv => kv.Value.ExpiresAt > DateTime.UtcNow);

        public CacheStatistics GetStatistics()
        {
            var now = DateTime.UtcNow;
            var all = _store.Values.ToList();
            return new CacheStatistics
            {
                TotalEntries = all.Count,
                ActiveEntries = all.Count(e => e.ExpiresAt > now),
                ExpiredEntries = all.Count(e => e.ExpiresAt <= now),
                TagCount = _tagIndex.Count
            };
        }

        public void PurgeExpired()
        {
            var now = DateTime.UtcNow;
            var expired = _store.Where(kv => kv.Value.ExpiresAt <= now).Select(kv => kv.Key).ToList();
            foreach (var key in expired)
                _store.TryRemove(key, out _);
        }

        /// <summary>가맹점별 캐시 무효화 — 가맹점 정보 변경 시 관련 캐시 전체 제거</summary>
        public void InvalidateMerchantCache(string merchantId)
        {
            InvalidateByPrefix($"merchant:{merchantId}:");
            InvalidateByTag($"merchant_{merchantId}");
        }

        public void InvalidatePaymentCache(string merchantId, string paymentId = null)
        {
            if (paymentId != null)
                Invalidate($"payment:{merchantId}:{paymentId}");
            else
                InvalidateByPrefix($"payment:{merchantId}:");
        }
    }

    public class CacheEntry
    {
        public object Value { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string[] Tags { get; set; }
    }

    public class CacheStatistics
    {
        public int TotalEntries { get; set; }
        public int ActiveEntries { get; set; }
        public int ExpiredEntries { get; set; }
        public int TagCount { get; set; }
    }
}
