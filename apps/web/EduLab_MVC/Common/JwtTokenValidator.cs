using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace EduLab_MVC.Common
{
    /// <summary>
    /// Cryptographically validates JWT tokens using configured HMAC-SHA256 signing parameters.
    /// Never accepts unsigned (alg:none) or unverified tokens.
    /// </summary>
    public static class JwtTokenValidator
    {
        public static ClaimsPrincipal? ValidateToken(string? token, IConfiguration configuration, ILogger? logger = null)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var key = configuration["Jwt:Key"] ?? configuration["JWT:Key"];
            if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
            {
                logger?.LogError("MVC JWT validation cannot proceed: 'Jwt:Key' is missing or shorter than 32 bytes.");
                return null;
            }

            var issuer = configuration["Jwt:Issuer"] ?? configuration["JWT:Issuer"] ?? "https://edulabapi.runasp.net";
            var audience = configuration["Jwt:Audience"] ?? configuration["JWT:Audience"] ?? "https://edulabapi.runasp.net";

            var handler = new JwtSecurityTokenHandler
            {
                MapInboundClaims = false
            };

            var parameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                ClockSkew = TimeSpan.FromMinutes(1),
                NameClaimType = ClaimTypes.Name,
                RoleClaimType = "role"
            };

            try
            {
                var principal = handler.ValidateToken(token, parameters, out _);

                // Ensure ClaimTypes.NameIdentifier is populated from "sub" if present
                var identity = principal.Identity as ClaimsIdentity;
                if (identity != null && !identity.HasClaim(c => c.Type == ClaimTypes.NameIdentifier))
                {
                    var sub = identity.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                    if (!string.IsNullOrEmpty(sub))
                    {
                        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, sub));
                    }
                }

                return principal;
            }
            catch (SecurityTokenException ex)
            {
                logger?.LogWarning(ex, "Rejected invalid or forged JWT token.");
                return null;
            }
            catch (ArgumentException ex)
            {
                logger?.LogWarning(ex, "Rejected malformed JWT token.");
                return null;
            }
        }
    }
}
