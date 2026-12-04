using System;
using System.Threading.Tasks;

namespace EduLab_Application.ServiceInterfaces
{
    /// <summary>
    /// Dedicated security-state store for OTP verification codes, attempt counters,
    /// resend rate limits, and short-lived verification markers.
    /// Isolated from shared IMemoryCache capacity eviction.
    /// </summary>
    public interface IOtpSecurityStore
    {
        (bool Allowed, string? ArabicMessage, string? EnglishMessage) TryReserveOtpSend(string purpose, string normalizedEmail);

        void StoreOtp(string purpose, string normalizedEmail, string code, string? userId);

        Task<(bool Success, string? ArabicMessage, string? EnglishMessage)> VerifyAndConsumeOtpAsync(
            string purpose,
            string normalizedEmail,
            string code,
            string? expectedUserId);

        void SetVerificationFlag(string key, string value, TimeSpan ttl);

        bool TryConsumeVerificationFlag(string key, out string? value);

        bool HasVerificationFlag(string key);

        void RemoveVerificationFlag(string key);
    }
}
