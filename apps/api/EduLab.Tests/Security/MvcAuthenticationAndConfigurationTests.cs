using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EduLab_MVC.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace EduLab.Tests.Security;

public class MvcAuthenticationAndConfigurationTests
{
    private const string ValidKey = "Phase8MvcTestSigningKey_AtLeast32BytesLong!";
    private const string ValidIssuer = "https://edulabapi.runasp.net";
    private const string ValidAudience = "https://edulabapi.runasp.net";

    private static IConfiguration BuildConfig(string? key = ValidKey)
    {
        var dict = new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = ValidIssuer,
            ["Jwt:Audience"] = ValidAudience
        };
        if (key != null)
            dict["Jwt:Key"] = key;

        return new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
    }

    private static string CreateSignedJwt(
        string signingKey = ValidKey,
        string issuer = ValidIssuer,
        string audience = ValidAudience,
        DateTime? expires = null,
        params Claim[] claims)
    {
        var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var creds = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: expires ?? DateTime.UtcNow.AddMinutes(15),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public void ValidateToken_ValidTokenWithSubClaim_PopulatesNameIdentifierAndRole()
    {
        var jwt = CreateSignedJwt(
            claims: new[]
            {
                new Claim("sub", "student-123"),
                new Claim("role", "Student")
            });

        var principal = JwtTokenValidator.ValidateToken(jwt, BuildConfig());

        Assert.NotNull(principal);
        Assert.Equal("student-123", principal!.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.True(principal.IsInRole("Student"));
    }

    [Fact]
    public void ValidateToken_MissingOrShortJwtKey_ReturnsNull()
    {
        var jwt = CreateSignedJwt(claims: new[] { new Claim("sub", "user-1") });

        Assert.Null(JwtTokenValidator.ValidateToken(jwt, BuildConfig(key: null)));
        Assert.Null(JwtTokenValidator.ValidateToken(jwt, BuildConfig(key: "too-short")));
    }

    [Fact]
    public void ValidateToken_ExpiredOrWrongIssuerToken_ReturnsNull()
    {
        var expiredJwt = CreateSignedJwt(
            expires: DateTime.UtcNow.AddMinutes(-5),
            claims: new[] { new Claim("sub", "user-1") });

        var wrongIssuerJwt = CreateSignedJwt(
            issuer: "https://evil.example.com",
            claims: new[] { new Claim("sub", "user-1") });

        var config = BuildConfig();
        Assert.Null(JwtTokenValidator.ValidateToken(expiredJwt, config));
        Assert.Null(JwtTokenValidator.ValidateToken(wrongIssuerJwt, config));
    }

    [Fact]
    public void ValidateToken_UnsignedAlgNoneToken_ReturnsNull()
    {
        var header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncoder.Encode("{\"sub\":\"admin-1\",\"role\":\"Admin\",\"exp\":4102444800}");
        var unsignedToken = $"{header}.{payload}.";

        Assert.Null(JwtTokenValidator.ValidateToken(unsignedToken, BuildConfig()));
    }
}
