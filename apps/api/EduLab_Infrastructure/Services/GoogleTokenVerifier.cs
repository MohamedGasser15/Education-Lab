using EduLab_Application.ServiceInterfaces;
using Google.Apis.Auth;

namespace EduLab_Infrastructure.Services;

public sealed class GoogleTokenVerifier : IGoogleTokenVerifier
{
    public async Task<VerifiedGoogleIdentity> VerifyAsync(string idToken, IReadOnlyCollection<string> validAudiences)
    {
        if (validAudiences.Count == 0) throw new ArgumentException("An audience must be configured.", nameof(validAudiences));

        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = validAudiences.Distinct(StringComparer.Ordinal).ToList()
            };
            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
            return new VerifiedGoogleIdentity(payload.Subject, payload.Email, payload.Name, payload.EmailVerified);
        }
        catch (InvalidJwtException)
        {
            throw new InvalidExternalTokenException();
        }
    }
}
