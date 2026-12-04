using EduLab_MVC.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace EduLab_MVC.Middlewares
{
    /// <summary>
    /// Middleware for cryptographically validating JWT tokens from cookies (or refreshed request items)
    /// and setting the authenticated user principal.
    /// </summary>
    public class JwtCookieMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly IConfiguration _configuration;
        private readonly ILogger<JwtCookieMiddleware> _logger;

        public JwtCookieMiddleware(
            RequestDelegate next,
            IConfiguration configuration,
            ILogger<JwtCookieMiddleware> logger)
        {
            _next = next ?? throw new ArgumentNullException(nameof(next));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var token = context.Items["AuthToken"] as string ?? context.Request.Cookies["AuthToken"];

            if (!string.IsNullOrEmpty(token))
            {
                var principal = JwtTokenValidator.ValidateToken(token, _configuration, _logger);
                if (principal != null)
                {
                    context.User = principal;
                    _logger.LogDebug("JWT token validated and user principal set.");
                }
                else
                {
                    _logger.LogWarning("Invalid, expired, or forged JWT token rejected; clearing auth cookies.");
                    context.Response.Cookies.Delete("AuthToken", new CookieOptions
                    {
                        Path = "/",
                        HttpOnly = true,
                        Secure = context.Request.IsHttps,
                        SameSite = SameSiteMode.Lax
                    });
                }
            }

            await _next(context);
        }
    }
}
