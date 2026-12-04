namespace EduLab_Application.ServiceInterfaces;

public sealed record VerifiedGoogleIdentity(string Subject, string Email, string? Name, bool EmailVerified);

public sealed class InvalidExternalTokenException : Exception
{
    public InvalidExternalTokenException() : base("External identity token is invalid.") { }
}

public interface IGoogleTokenVerifier
{
    Task<VerifiedGoogleIdentity> VerifyAsync(string idToken, IReadOnlyCollection<string> validAudiences);
}
