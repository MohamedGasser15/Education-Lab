using EduLab_Application.Common;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.DTOs.Token;
using EduLab_Application.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EduLab_API.Controllers.Customer
{
    /// <summary>
    /// Controller for handling authentication operations including login, registration, and token management.
    /// All endpoints use the unified ApiResponse{T} format.
    /// </summary>
    [Route("api/[Controller]")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private readonly IUserService _userService;
        private readonly IAuthService _authService;
        private readonly IExternalLoginService _externalLoginService;
        private readonly ILogger<AuthController> _logger;

        public AuthController(
            IAuthService authService,
            IUserService userService,
            IExternalLoginService externalLoginService,
            ILogger<AuthController> logger)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _userService = userService ?? throw new ArgumentNullException(nameof(userService));
            _externalLoginService = externalLoginService ?? throw new ArgumentNullException(nameof(externalLoginService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        #region Authentication Endpoints

        /// <summary>
        /// Authenticates a user and returns access and refresh tokens.
        /// </summary>
        [HttpPost("Login")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<LoginResponseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Login([FromBody] LoginRequestDTO model)
        {
            try
            {
                _logger.LogInformation("Login attempt");

                if (model == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _authService.Login(model);
                if (response == null)
                {
                    return Unauthorized(ApiResponse<object>.FailResponse("البريد الإلكتروني أو كلمة المرور غير صحيحة"));
                }

                if (!string.IsNullOrEmpty(response.ErrorMessage))
                {
                    return Unauthorized(ApiResponse<object>.FailResponse(response.ErrorMessage));
                }

                _logger.LogInformation("Login successful");
                return Ok(ApiResponse<LoginResponseDTO>.SuccessResponse(response, "Login successful"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during login");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while processing your login request."
                });
            }
        }

        /// <summary>
        /// Initiates the forgot password process.
        /// </summary>
        [HttpPost("forgot-password")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordDTO dto)
        {
            try
            {
                _logger.LogInformation("Forgot password request");

                if (dto == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _userService.ForgotPasswordAsync(dto.Email);
                return StatusCode((int)response.StatusCode, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during forgot password");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while processing your request."
                });
            }
        }

        /// <summary>
        /// Verifies the password reset code.
        /// </summary>
        [HttpPost("verify-reset-code")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> VerifyResetCode([FromBody] VerifyEmailDTO dto)
        {
            try
            {
                _logger.LogInformation("Reset code verification");

                if (dto == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _userService.VerifyResetCodeAsync(dto.Email, dto.Code);
                return StatusCode((int)response.StatusCode, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during reset code verification");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while verifying the reset code."
                });
            }
        }

        /// <summary>
        /// Resets the user's password.
        /// </summary>
        [HttpPost("reset-password")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDTO dto)
        {
            try
            {
                _logger.LogInformation("Password reset");

                if (dto == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _userService.ResetPasswordAsync(dto);
                return StatusCode((int)response.StatusCode, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during password reset");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while resetting your password."
                });
            }
        }

        /// <summary>
        /// Refreshes an access token using a valid refresh token.
        /// </summary>
        [HttpPost("refresh")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<TokenResponseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequestDTO request)
        {
            try
            {
                _logger.LogInformation("Refresh token request received");

                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var result = await _authService.RefreshToken(request);
                if (result == null)
                {
                    return Unauthorized(ApiResponse<object>.FailResponse("Invalid or expired refresh token"));
                }

                _logger.LogInformation("Token refresh successful");
                return Ok(ApiResponse<TokenResponseDTO>.SuccessResponse(result, "Token refreshed successfully"));
            }
            catch (SecurityTokenException ex)
            {
                _logger.LogWarning(ex, "Security token exception");
                return Unauthorized(ApiResponse<object>.FailResponse("Invalid token", new List<string> { ex.Message }));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during token refresh");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while refreshing your token."
                });
            }
        }

        /// <summary>
        /// Revokes a refresh token for the authenticated user.
        /// </summary>
        [HttpPost("revoke")]
        [Authorize]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RevokeToken([FromBody] string refreshToken)
        {
            try
            {
                _logger.LogInformation("Revoke token request received");

                if (string.IsNullOrEmpty(refreshToken))
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Refresh token is required"));
                }

                var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
                if (string.IsNullOrEmpty(userId))
                {
                    return Unauthorized(ApiResponse<object>.FailResponse("User not authenticated"));
                }

                await _authService.RevokeRefreshToken(userId, refreshToken);
                _logger.LogInformation("Refresh token revoked successfully for user {UserId}", userId);
                return Ok(ApiResponse<object>.SuccessResponse(new { message = "Token revoked successfully" }, "Token revoked"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during token revocation");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while revoking your token."
                });
            }
        }

        #endregion

        #region Registration Endpoints

        /// <summary>
        /// Registers a new user.
        /// </summary>
        [HttpPost("Register")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Register([FromBody] RegisterRequestDTO model)
        {
            try
            {
                _logger.LogInformation("Registration attempt");

                if (model == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var preferredLanguage = CultureInfo.CurrentUICulture.Name;
                var response = await _userService.Register(model, preferredLanguage);
                if (response == null)
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Registration failed"));
                }

                _logger.LogInformation("Registration successful");
                return Ok(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during registration");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while processing your registration."
                });
            }
        }

        #endregion

        #region Email Verification Endpoints

        /// <summary>
        /// Verifies a user's email using a verification code.
        /// </summary>
        [HttpPost("verify-email")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailDTO dto)
        {
            try
            {
                _logger.LogInformation("Email verification attempt");

                if (dto == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _userService.VerifyEmailCodeAsync(dto.Email, dto.Code);
                return StatusCode((int)response.StatusCode, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during email verification");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while verifying your email."
                });
            }
        }

        /// <summary>
        /// Sends a verification code to the specified email.
        /// </summary>
        [HttpPost("send-code")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SendVerificationCodeAsync([FromBody] SendCodeDTO dto)
        {
            try
            {
                _logger.LogInformation("Send verification code request");

                if (dto == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var response = await _userService.SendVerificationCodeAsync(dto.Email);
                if (response == null)
                {
                    return StatusCode(500, ApiResponse<object>.FailResponse("حدث خطأ أثناء إرسال كود التفعيل"));
                }

                return StatusCode((int)response.StatusCode, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error sending verification code");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while sending the verification code."
                });
            }
        }

        #endregion

        #region External Authentication Endpoints

        /// <summary>
        /// Initiates external authentication with the specified provider.
        /// </summary>
        [HttpGet("ExternalLogin")]
        [ProducesResponseType(StatusCodes.Status302Found)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        public IActionResult ExternalLogin([FromQuery] string provider, [FromQuery] string? returnUrl = null)
        {
            try
            {
                _logger.LogInformation("External login initiated with provider: {Provider}", provider);

                if (string.IsNullOrEmpty(provider))
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Provider is required"));
                }

                var txId = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
                    System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
                Response.Cookies.Append("edulab_ext_tx", txId, new CookieOptions
                {
                    Path = "/",
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
                    Secure = Request.IsHttps,
                    Expires = DateTimeOffset.UtcNow.AddMinutes(10)
                });
                var redirectUrl = Url.Action(nameof(ExternalLoginCallback), "Auth", new { returnUrl, tx = txId }, Request.Scheme) ?? string.Empty;
                _logger.LogInformation("Initiating external login challenge. Provider: {Provider}, CorrelationId: {CorrelationId}", provider, HttpContext.TraceIdentifier);
                var properties = _externalLoginService.ConfigureExternalAuthProperties(provider, redirectUrl);
                return Challenge(properties, provider);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initiating external login");
                return BadRequest(ApiResponse<object>.FailResponse("External login failed", new List<string> { ex.Message }));
            }
        }

        /// <summary>
        /// Handles the callback from external authentication providers.
        /// </summary>
        [HttpGet("ExternalLoginCallback")]
        [ProducesResponseType(StatusCodes.Status302Found)]
        public async Task<IActionResult> ExternalLoginCallback(
            [FromQuery] string? returnUrl = null,
            [FromQuery] string? remoteError = null,
            [FromQuery] string? tx = null,
            [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache? memoryCache = null,
            [FromServices] IConfiguration? configuration = null)
        {
            var safeReturnUrl = ResolveAllowedReturnUrl(returnUrl, configuration);
            var errSep = safeReturnUrl.Contains("?") ? "&" : "?";
            try
            {
                _logger.LogInformation("External login callback received");

                if (!string.IsNullOrEmpty(tx))
                {
                    var cookieTx = Request.Cookies["edulab_ext_tx"];
                    Response.Cookies.Delete("edulab_ext_tx");
                    if (string.IsNullOrEmpty(cookieTx) || !System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                            System.Text.Encoding.UTF8.GetBytes(cookieTx),
                            System.Text.Encoding.UTF8.GetBytes(tx)))
                    {
                        _logger.LogWarning("External login callback rejected due to transaction cookie mismatch");
                        return Redirect($"{safeReturnUrl}{errSep}error=external_login_failed");
                    }
                }

                var result = await _externalLoginService.HandleExternalLoginCallbackAsync(remoteError ?? string.Empty, safeReturnUrl);
                if (!string.IsNullOrEmpty(remoteError) || result == null || string.IsNullOrEmpty(result.Email))
                {
                    var isCancelled = IsExternalCancellationError(remoteError);
                    var errorCode = isCancelled ? "external_login_cancelled" : "external_login_failed";
                    _logger.LogWarning(
                        "External login callback failed. HasRemoteError: {HasRemoteError}, IsCancelled: {IsCancelled}, ResultNull: {ResultNull}, Reason: {Reason}",
                        !string.IsNullOrEmpty(remoteError), isCancelled, result == null, result?.Message);
                    return Redirect($"{safeReturnUrl}{errSep}error={errorCode}");
                }

                if (result.RequiresTwoFactor)
                {
                    return Redirect($"{safeReturnUrl}{errSep}error=two_factor_required");
                }

                var separator = safeReturnUrl.Contains("?") ? "&" : "?";
                var url = $"{safeReturnUrl}{separator}email={Uri.EscapeDataString(result.Email)}&isNewUser={result.IsNewUser.ToString().ToLower()}";
                if (!string.IsNullOrEmpty(result.Token) && memoryCache != null)
                {
                    var opaqueCode = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
                        System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                    var txBinding = string.IsNullOrEmpty(tx)
                        ? Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
                        : tx;
                    memoryCache.Set($"ext_code:{opaqueCode}", new ExternalCodePayload(
                        result.Email,
                        result.IsNewUser,
                        result.Token,
                        result.RefreshToken,
                        result.RefreshTokenExpiry,
                        txBinding), new Microsoft.Extensions.Caching.Memory.MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60),
                        Size = 1
                    });
                    url += $"&code={Uri.EscapeDataString(opaqueCode)}&tx={Uri.EscapeDataString(txBinding)}";
                }
                return Redirect(url);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in external login callback");
                return Redirect($"{safeReturnUrl}{errSep}error=external_login_failed");
            }
        }

        private static readonly object _extCodeLock = new();
        private sealed record ExternalCodePayload(string Email, bool IsNewUser, string Token, string? RefreshToken, DateTime RefreshTokenExpiry, string TransactionId);
        public sealed record ExchangeExternalCodeRequest(string Code, string? TransactionId = null);

        [HttpPost("exchange-external-code")]
        [AllowAnonymous]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("AuthPolicy")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public IActionResult ExchangeExternalCode(
            [FromBody] ExchangeExternalCodeRequest? request,
            [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache memoryCache)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Code))
                return BadRequest(ApiResponse<object>.FailResponse("Invalid exchange code"));

            var key = $"ext_code:{request.Code.Trim()}";
            ExternalCodePayload? payload;
            lock (_extCodeLock)
            {
                if (!memoryCache.TryGetValue(key, out payload) || payload == null)
                    return BadRequest(ApiResponse<object>.FailResponse("Invalid or expired exchange code"));

                if (!string.IsNullOrEmpty(payload.TransactionId) &&
                    !string.Equals(payload.TransactionId, request.TransactionId?.Trim(), StringComparison.Ordinal))
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Exchange code transaction mismatch"));
                }

                memoryCache.Remove(key);
            }

            return Ok(ApiResponse<object>.SuccessResponse(new
            {
                email = payload.Email,
                isNewUser = payload.IsNewUser,
                token = payload.Token,
                refreshToken = payload.RefreshToken,
                refreshTokenExpiry = payload.RefreshTokenExpiry
            }, "Exchange successful"));
        }

        private static bool IsExternalCancellationError(string? remoteError)
        {
            if (string.IsNullOrWhiteSpace(remoteError))
                return false;

            return remoteError.Contains("access_denied", StringComparison.OrdinalIgnoreCase)
                || remoteError.Contains("user_cancelled", StringComparison.OrdinalIgnoreCase)
                || remoteError.Contains("cancel", StringComparison.OrdinalIgnoreCase)
                || remoteError.Contains("denied", StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveAllowedReturnUrl(string? returnUrl, IConfiguration? configuration)
        {
            const string fallback = "/Learner/Auth/ExternalLoginCallbackFromApi";
            if (string.IsNullOrWhiteSpace(returnUrl))
                return fallback;

            if (returnUrl.StartsWith("/", StringComparison.Ordinal) && !returnUrl.StartsWith("//", StringComparison.Ordinal))
                return returnUrl;

            if (Uri.TryCreate(returnUrl, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                var configuredOrigins = configuration?.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
                var extraOrigins = configuration?.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
                var mvcPublicUrl = configuration?["AppUrls:MvcPublicUrl"];
                var allowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "https://edulab.runasp.net",
                    "http://edulab.runasp.net",
                    "https://localhost:7204",
                    "http://localhost:5154",
                    "https://localhost:7002",
                    "http://127.0.0.1:5199"
                };
                foreach (var o in configuredOrigins.Concat(extraOrigins))
                {
                    if (!string.IsNullOrWhiteSpace(o)) allowedHosts.Add(o.TrimEnd('/'));
                }
                if (!string.IsNullOrWhiteSpace(mvcPublicUrl))
                    allowedHosts.Add(mvcPublicUrl.TrimEnd('/'));

                var origin = $"{uri.Scheme}://{uri.Authority}";
                if (allowedHosts.Contains(origin))
                    return returnUrl;
            }

            return fallback;
        }

        /// <summary>
        /// Confirms and completes external user registration.
        /// </summary>
        [HttpPost("ExternalLoginConfirmation")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> ExternalLoginConfirmation([FromBody] ExternalLoginConfirmationDto model)
        {
            try
            {
                _logger.LogInformation("External login confirmation");

                if (model == null || !ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    return BadRequest(ApiResponse<object>.FailResponse("Validation failed", errors));
                }

                var result = await _externalLoginService.ConfirmExternalUserAsync(model);
                if (string.IsNullOrEmpty(result.Token))
                {
                    return BadRequest(ApiResponse<object>.FailResponse(
                        "External login confirmation failed",
                        new List<string> { result.Message ?? "External login confirmation failed" }
                    ));
                }

                return Ok(ApiResponse<object>.SuccessResponse(new { 
                    message = "User registered via external provider",
                    token = result.Token
                }, "External user confirmed"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in external login confirmation");
                return BadRequest(ApiResponse<object>.FailResponse("External login confirmation error", new List<string> { ex.Message }));
            }
        }

        /// <summary>
        /// Handles Google login from a mobile app by validating the Google ID token.
        /// </summary>
        [HttpPost("GoogleMobile")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GoogleMobileLogin([FromBody] GoogleMobileLoginDto dto)
        {
            try
            {
                _logger.LogInformation("Google mobile login attempt");

                if (dto == null || string.IsNullOrEmpty(dto.IdToken))
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Id token is required"));
                }

                var result = await _externalLoginService.HandleGoogleMobileLoginAsync(dto.IdToken);
                if (string.IsNullOrEmpty(result.Token))
                {
                    return BadRequest(ApiResponse<object>.FailResponse(
                        "Google login failed",
                        new List<string> { result.Message ?? "Unknown error" }
                    ));
                }

                return Ok(ApiResponse<object>.SuccessResponse(new
                {
                    email = result.Email,
                    isNewUser = result.IsNewUser,
                    hasPassword = result.HasPassword,
                    token = result.Token,
                    refreshToken = result.RefreshToken,
                    user = result.User
                }, result.Message ?? "Google login successful"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Google mobile login");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while processing Google login."
                });
            }
        }

        /// <summary>
        /// Handles Facebook login from a mobile app by validating the Facebook access token.
        /// </summary>
        [HttpPost("FacebookMobile")]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status400BadRequest)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> FacebookMobileLogin([FromBody] FacebookMobileLoginDto dto)
        {
            try
            {
                _logger.LogInformation("Facebook mobile login attempt");

                if (dto == null || string.IsNullOrEmpty(dto.AccessToken))
                {
                    return BadRequest(ApiResponse<object>.FailResponse("Access token is required"));
                }

                var result = await _externalLoginService.HandleFacebookMobileLoginAsync(dto.AccessToken);
                if (string.IsNullOrEmpty(result.Token))
                {
                    return BadRequest(ApiResponse<object>.FailResponse(
                        "Facebook login failed",
                        new List<string> { result.Message ?? "Unknown error" }
                    ));
                }

                return Ok(ApiResponse<object>.SuccessResponse(new
                {
                    email = result.Email,
                    isNewUser = result.IsNewUser,
                    hasPassword = result.HasPassword,
                    token = result.Token,
                    refreshToken = result.RefreshToken,
                    user = result.User
                }, result.Message ?? "Facebook login successful"));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Facebook mobile login");
                return StatusCode(500, new ProblemDetails
                {
                    Title = "Internal server error",
                    Detail = "An error occurred while processing Facebook login."
                });
            }
        }

        /// <summary>
        /// Issues a short-lived (60-second), SignalR-scoped token so browser clients
        /// never need to embed the primary AuthToken in HTML/JavaScript.
        /// </summary>
        [HttpPost("signalr-ticket")]
        [Authorize]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public IActionResult GetSignalRTicket([FromServices] IConfiguration configuration)
        {
            var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                         ?? User.FindFirst("sub")?.Value;
            if (string.IsNullOrEmpty(userId))
                return Unauthorized();

            var jwtKey = configuration["Jwt:Key"] ?? configuration["JWT:Key"];
            if (string.IsNullOrWhiteSpace(jwtKey))
                return StatusCode(500, new { message = "JWT configuration missing" });

            var issuer = configuration["Jwt:Issuer"] ?? configuration["JWT:Issuer"] ?? "https://edulabapi.runasp.net";
            var creds = new Microsoft.IdentityModel.Tokens.SigningCredentials(
                new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(jwtKey)),
                Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256);

            var claims = new List<System.Security.Claims.Claim>
            {
                new(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub, userId),
                new(System.Security.Claims.ClaimTypes.NameIdentifier, userId),
                new("purpose", "signalr"),
                new("hub", "/hubs/support")
            };
            foreach (var role in User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value)
                         .Concat(User.FindAll("role").Select(c => c.Value)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                claims.Add(new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, role));
            }
            foreach (var perm in User.Claims.Where(c =>
                         (string.Equals(c.Type, "ViewSupport", StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(c.Type, "HandleSupport", StringComparison.OrdinalIgnoreCase)) &&
                         string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase)))
            {
                claims.Add(new System.Security.Claims.Claim(perm.Type, "true"));
            }

            var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: issuer,
                audience: "edulab-signalr",
                claims: claims,
                expires: DateTime.UtcNow.AddSeconds(60),
                signingCredentials: creds);

            var ticket = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(token);
            return Ok(new { token = ticket });
        }

        #endregion
    }
}