using EduLab_Application.ServiceInterfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Thread-safe, eviction-isolated in-memory security store for OTPs and rate limits.
    /// Registered as a singleton so striped locks and attempt counters are shared across scopes
    /// and never evicted by shared IMemoryCache SizeLimit pressure.
    /// </summary>
    public sealed class OtpSecurityStore : IOtpSecurityStore
    {
        private const int OtpExpiryMinutes = 10;
        private const int OtpMaxFailedAttempts = 5;
        private const int OtpResendCooldownSeconds = 60;
        private const int OtpMaxRequestsPerWindow = 5;
        private const int OtpRateWindowMinutes = 15;
        private const int OtpLockStripeCount = 256;
        private const int DefaultMaxSecurityEntries = 100_000;

        private static readonly byte[] EphemeralFallbackHmacKey = RandomNumberGenerator.GetBytes(32);

        private readonly byte[] _otpHmacKey;
        private readonly int _maxSecurityEntries;
        private readonly object _capacityLock = new();
        private readonly SemaphoreSlim[] _otpLockStripes = Enumerable.Range(0, OtpLockStripeCount)
            .Select(_ => new SemaphoreSlim(1, 1))
            .ToArray();

        private readonly ConcurrentDictionary<string, OtpEntry> _otps = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, OtpRateEntry> _rates = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, (string Value, DateTimeOffset ExpiresAtUtc)> _flags = new(StringComparer.Ordinal);

        private sealed class OtpEntry
        {
            public required byte[] CodeHash { get; init; }
            public required string Purpose { get; init; }
            public required string TargetEmail { get; init; }
            public string? UserId { get; init; }
            public DateTimeOffset ExpiresAtUtc { get; init; }
            public int FailedAttempts { get; set; }
        }

        private sealed class OtpRateEntry
        {
            public DateTimeOffset WindowStartUtc { get; init; }
            public DateTimeOffset LastSentUtc { get; set; }
            public int RequestCount { get; set; }
        }

        public OtpSecurityStore(IConfiguration? configuration = null, IHostEnvironment? hostEnvironment = null, int maxSecurityEntries = DefaultMaxSecurityEntries)
        {
            _maxSecurityEntries = maxSecurityEntries > 0 ? maxSecurityEntries : throw new ArgumentOutOfRangeException(nameof(maxSecurityEntries));
            var configuredKey = configuration?["Otp:HmacKey"] ?? configuration?["Jwt:Key"] ?? configuration?["JWT:Key"];
            if (!string.IsNullOrWhiteSpace(configuredKey))
            {
                _otpHmacKey = SHA256.HashData(Encoding.UTF8.GetBytes($"EduLab.OtpHmac.v1:{configuredKey}"));
            }
            else if (hostEnvironment != null &&
                     !hostEnvironment.IsDevelopment() &&
                     !hostEnvironment.IsEnvironment("Testing"))
            {
                throw new InvalidOperationException("Configuration error: 'Jwt:Key' must be configured to derive OTP HMAC protection.");
            }
            else
            {
                _otpHmacKey = EphemeralFallbackHmacKey;
            }
        }

        public (bool Allowed, string? ArabicMessage, string? EnglishMessage) TryReserveOtpSend(string purpose, string normalizedEmail)
        {
            var rateKey = GetRateKey(purpose, normalizedEmail);
            var now = DateTimeOffset.UtcNow;

            var lockStripe = GetLockStripe(rateKey);
            lockStripe.Wait();
            try
            {
                if (_rates.TryGetValue(rateKey, out var rate) &&
                    rate.WindowStartUtc.AddMinutes(OtpRateWindowMinutes) > now)
                {
                    if ((now - rate.LastSentUtc).TotalSeconds < OtpResendCooldownSeconds)
                    {
                        return (false, "يرجى الانتظار دقيقة قبل إعادة إرسال رمز التحقق", "Please wait before requesting another code.");
                    }

                    if (rate.RequestCount >= OtpMaxRequestsPerWindow)
                    {
                        return (false, "تم تجاوز الحد الأقصى لطلبات رمز التحقق، يرجى المحاولة لاحقاً", "Too many verification code requests. Please try again later.");
                    }

                    rate.LastSentUtc = now;
                    rate.RequestCount++;
                    return (true, null, null);
                }

                lock (_capacityLock)
                {
                    if (!HasCapacityForNewEntry(_rates, rateKey, now))
                        return (false, "خدمة التحقق مشغولة، يرجى المحاولة لاحقاً", "Verification is temporarily unavailable. Please try again later.");
                    _rates[rateKey] = new OtpRateEntry
                    {
                        WindowStartUtc = now,
                        LastSentUtc = now,
                        RequestCount = 1
                    };
                }
                return (true, null, null);
            }
            finally
            {
                lockStripe.Release();
            }
        }

        public void StoreOtp(string purpose, string normalizedEmail, string code, string? userId)
        {
            var now = DateTimeOffset.UtcNow;
            var expiresAt = now.AddMinutes(OtpExpiryMinutes);
            var otpKey = GetOtpKey(purpose, normalizedEmail);
            var sem = GetLockStripe(otpKey);
            sem.Wait();
            try
            {
                lock (_capacityLock)
                {
                    if (!HasCapacityForNewEntry(_otps, otpKey, now))
                        throw new InvalidOperationException("Verification is temporarily unavailable.");
                    _otps[otpKey] = new OtpEntry
                    {
                        CodeHash = HashOtp(purpose, normalizedEmail, userId, code),
                        Purpose = purpose,
                        TargetEmail = normalizedEmail,
                        UserId = userId,
                        ExpiresAtUtc = expiresAt,
                        FailedAttempts = 0
                    };
                }
            }
            finally { sem.Release(); }
        }

        public async Task<(bool Success, string? ArabicMessage, string? EnglishMessage)> VerifyAndConsumeOtpAsync(
            string purpose,
            string normalizedEmail,
            string code,
            string? expectedUserId)
        {
            var otpKey = GetOtpKey(purpose, normalizedEmail);
            var sem = GetLockStripe(otpKey);
            await sem.WaitAsync();
            try
            {
                if (!_otps.TryGetValue(otpKey, out var entry) || entry.ExpiresAtUtc <= DateTimeOffset.UtcNow)
                {
                    _otps.TryRemove(otpKey, out _);
                    return (false, "انتهت صلاحية الكود أو غير موجود", "Invalid or expired code");
                }

                if (!string.Equals(entry.Purpose, purpose, StringComparison.Ordinal) ||
                    !string.Equals(entry.TargetEmail, normalizedEmail, StringComparison.Ordinal) ||
                    !string.Equals(entry.UserId, expectedUserId, StringComparison.Ordinal))
                {
                    return (false, "الكود غير صالح لهذا الطلب", "Code is not valid for this request");
                }

                var candidateHash = HashOtp(purpose, normalizedEmail, expectedUserId, code);
                if (!CryptographicOperations.FixedTimeEquals(entry.CodeHash, candidateHash))
                {
                    entry.FailedAttempts++;
                    if (entry.FailedAttempts >= OtpMaxFailedAttempts)
                    {
                        _otps.TryRemove(otpKey, out _);
                        return (false, "تم تجاوز الحد الأقصى لمحاولات التحقق", "Maximum verification attempts exceeded");
                    }

                    return (false, "الكود غير صحيح", "Code mismatch");
                }

                _otps.TryRemove(otpKey, out _);
                return (true, null, null);
            }
            finally
            {
                sem.Release();
            }
        }

        public void SetVerificationFlag(string key, string value, TimeSpan ttl)
        {
            var now = DateTimeOffset.UtcNow;
            lock (_capacityLock)
            {
                if (!HasCapacityForNewEntry(_flags, key, now))
                    throw new InvalidOperationException("Verification is temporarily unavailable.");
                _flags[key] = (value, now.Add(ttl));
            }
        }

        public bool TryConsumeVerificationFlag(string key, out string? value)
        {
            if (_flags.TryRemove(key, out var entry) && entry.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                value = entry.Value;
                return true;
            }
            value = null;
            return false;
        }

        public bool HasVerificationFlag(string key)
        {
            if (_flags.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAtUtc > DateTimeOffset.UtcNow)
                    return true;
                _flags.TryRemove(key, out _);
            }
            return false;
        }

        public void RemoveVerificationFlag(string key)
        {
            _flags.TryRemove(key, out _);
        }

        private bool HasCapacityForNewEntry<T>(ConcurrentDictionary<string, T> target, string key, DateTimeOffset now)
        {
            if (target.ContainsKey(key)) return true;
            if (_otps.Count + _rates.Count + _flags.Count < _maxSecurityEntries) return true;

            foreach (var kv in _otps)
            {
                if (kv.Value.ExpiresAtUtc <= now) _otps.TryRemove(kv.Key, out _);
            }
            foreach (var kv in _rates)
            {
                if (kv.Value.WindowStartUtc.AddMinutes(OtpRateWindowMinutes) <= now) _rates.TryRemove(kv.Key, out _);
            }
            foreach (var kv in _flags)
            {
                if (kv.Value.ExpiresAtUtc <= now) _flags.TryRemove(kv.Key, out _);
            }
            return _otps.Count + _rates.Count + _flags.Count < _maxSecurityEntries;
        }

        private SemaphoreSlim GetLockStripe(string key)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
            var index = (uint)BitConverter.ToInt32(hash, 0) % OtpLockStripeCount;
            return _otpLockStripes[index];
        }

        private byte[] HashOtp(string purpose, string normalizedEmail, string? userId, string code)
        {
            var payload = Encoding.UTF8.GetBytes($"{purpose}|{normalizedEmail}|{userId ?? string.Empty}|{code.Trim()}");
            return HMACSHA256.HashData(_otpHmacKey, payload);
        }

        private static string GetOtpKey(string purpose, string normalizedEmail) => $"otp:{purpose}:{normalizedEmail}";
        private static string GetRateKey(string purpose, string normalizedEmail) => $"otpRate:{purpose}:{normalizedEmail}";

        public byte[]? GetStoredOtpHashForTesting(string purpose, string normalizedEmail) =>
            _otps.TryGetValue(GetOtpKey(purpose, normalizedEmail), out var entry) ? entry.CodeHash : null;
    }
}
