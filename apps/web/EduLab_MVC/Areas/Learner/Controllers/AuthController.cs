using EduLab_MVC.Common;
using EduLab_MVC.Resources;
using Microsoft.Extensions.Localization;
using EduLab_MVC.Models.DTOs.Auth;
using EduLab_MVC.Models.DTOs.Token;
using EduLab_MVC.Services;
using EduLab_MVC.Services.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace EduLab_MVC.Areas.Learner.Controllers
{
    /// <summary>
    /// Controller for handling authentication operations in the Learner area.
    /// </summary>
    [Area("Learner")]
    [AllowAnonymous]
    public class AuthController : Controller
    {
        private readonly IAuthService _authService;
        private readonly ILogger<AuthController> _logger;
        private readonly IStringLocalizer<SharedResources> _localizer;
        private readonly ICartService _cartService;

        /// <summary>
        /// Initializes a new instance of the <see cref="AuthController"/> class.
        /// </summary>
        /// <param name="authService">The authentication service.</param>
        /// <param name="logger">The logger instance.</param>
        /// <param name="localizer">The string localizer.</param>
        public AuthController(IAuthService authService, ILogger<AuthController> logger, IStringLocalizer<SharedResources> localizer, ICartService cartService)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
            _cartService = cartService ?? throw new ArgumentNullException(nameof(cartService));
        }

        #region Authentication Views

        /// <summary>
        /// Displays the login view.
        /// </summary>
        /// <returns>The login view.</returns>
        [HttpGet]
        public IActionResult Login(string returnUrl = null)
        {
            // If the user is already signed in, redirect them to the appropriate page
            var token = Request.Cookies["AuthToken"];
            if (!string.IsNullOrEmpty(token) && !_authService.IsTokenExpired(token))
            {
                var role = Request.Cookies["UserRole"] ?? "";
                _logger.LogInformation("Authenticated user tried to access Login page, redirecting by role.");
                return RedirectByRole(role);
            }
            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        /// <summary>
        /// Displays the registration view.
        /// </summary>
        /// <returns>The registration view.</returns>
        [HttpGet]
        public IActionResult Register()
        {
            // If the user is already signed in, redirect them to the appropriate page
            var token = Request.Cookies["AuthToken"];
            if (!string.IsNullOrEmpty(token) && !_authService.IsTokenExpired(token))
            {
                var role = Request.Cookies["UserRole"] ?? "";
                _logger.LogInformation("Authenticated user tried to access Register page, redirecting by role.");
                return RedirectByRole(role);
            }
            return View();
        }

        #endregion

        #region Authentication Operations

        /// <summary>
        /// Handles user login.
        /// </summary>
        /// <param name="model">The login request data.</param>
        /// <returns>Redirect to home page on success, or login view with errors on failure.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginRequestDTO model, string? returnUrl = null, bool rememberMe = true)
        {
            try
            {
                _logger.LogInformation("Login attempt");

                if (!ModelState.IsValid)
                {
                    _logger.LogWarning("Invalid model state for login");
                    return View(model);
                }

                var response = await _authService.Login(model);

                if (!string.IsNullOrWhiteSpace(response?.Token) && response.User != null)
                {
                    _logger.LogInformation("Login successful");

                    // Extract claims from JWT token
                    var handler = new JwtSecurityTokenHandler();
                    var jwtToken = handler.ReadJwtToken(response.Token);

                    var roleClaim = jwtToken.Claims.FirstOrDefault(c => c.Type == "role")?.Value ?? "";
                    var fullNameClaim = jwtToken.Claims.FirstOrDefault(c => c.Type == "UserFullName")?.Value ?? response.User.FullName ?? "";
                    var profileImage = response.User.ProfileImageUrl ?? "";

                    // Save tokens to cookies
                    _authService.SaveTokensToCookies(
                        response.Token,
                        response.RefreshToken,
                        response.RefreshTokenExpiry,
                        rememberMe
                    );

                    // Sync language preference from user profile
                    if (!string.IsNullOrEmpty(response.User.PreferredLanguage))
                    {
                        Response.Cookies.Append(
                            CookieRequestCultureProvider.DefaultCookieName,
                            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(response.User.PreferredLanguage)),
                            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true }
                        );
                    }

                    // Set user information cookies
                    SetUserInfoCookies(fullNameClaim, roleClaim, profileImage, rememberMe);

                    // Store user information in session
                    SetUserSession(response.Token, fullNameClaim, roleClaim, profileImage);

                    // Migrate the guest cart to the user's cart and clear the guest ID
                    await MigrateGuestCartAndCleanupAsync(response.Token);

                    TempData["SuccessMessage"] = _localizer["LoginSuccess"].Value;
                    _logger.LogInformation("User {FullName} logged in successfully", fullNameClaim);

                    if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    {
                        return Redirect(returnUrl);
                    }

                    return RedirectByRole(roleClaim);
                }

                _logger.LogWarning("Login failed");
                TempData["ErrorMessage"] = response?.ErrorMessage ?? _localizer["InvalidCredentials"].Value;
                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during login");
                TempData["ErrorMessage"] = _localizer["ErrorDuringLogin"].Value;
                return View(model);
            }
        }
        /// <summary>
        /// Displays the forgot password view
        /// </summary>
        /// <returns>The forgot password view</returns>
        [HttpGet]
        public IActionResult ForgotPassword()
        {
            // If the user is already signed in, redirect them to the appropriate page
            var token = Request.Cookies["AuthToken"];
            if (!string.IsNullOrEmpty(token) && !_authService.IsTokenExpired(token))
            {
                var role = Request.Cookies["UserRole"] ?? "";
                _logger.LogInformation("Authenticated user tried to access ForgotPassword page, redirecting by role.");
                return RedirectByRole(role);
            }
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendResetCode([FromBody] ForgotPasswordDTO dto)
        {
            try
            {
                _logger.LogInformation("Send reset code request");

                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    _logger.LogWarning("Invalid model state for send reset code: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }

                var response = await _authService.ForgotPasswordAsync(dto);

                if (response.IsSuccess)
                {
                    _logger.LogInformation("Reset code sent successfully");
                    return Json(new { isSuccess = true, message = _localizer["VerificationCodeSent"].Value });
                }
                else
                {
                    var errors = response.ErrorMessages ?? new List<string>();
                    _logger.LogWarning("Failed to send reset code: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error sending reset code");
                return Json(new { isSuccess = false, errorMessages = new List<string> { _localizer["ErrorSendingVerificationCode"].Value } });
            }
        }


        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VerifyResetCode([FromBody] VerifyEmailDTO dto)
        {
            try
            {
                _logger.LogInformation("Verify reset code");

                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    _logger.LogWarning("Invalid model state for verify reset code: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }

                var response = await _authService.VerifyResetCodeAsync(dto);

                if (response.IsSuccess)
                {
                    _logger.LogInformation("Reset code verified successfully");
                    return Json(new { isSuccess = true, message = _localizer["CodeVerified"].Value });
                }
                else
                {
                    var errors = response.ErrorMessages ?? new List<string>();
                    _logger.LogWarning("Reset code verification failed: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error verifying reset code");
                return Json(new { isSuccess = false, errorMessages = new List<string> { _localizer["ErrorVerifyingCode"].Value } });
            }
        }


        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDTO dto)
        {
            try
            {
                _logger.LogInformation("Reset password");

                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    _logger.LogWarning("Invalid model state for reset password: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }

                var response = await _authService.ResetPasswordAsync(dto);

                if (response.IsSuccess)
                {
                    _logger.LogInformation("Password reset successful");
                    return Json(new { isSuccess = true, message = _localizer["PasswordChangedSuccessfully"].Value });
                }
                else
                {
                    var errors = response.ErrorMessages ?? new List<string>();
                    _logger.LogWarning("Password reset failed: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error resetting password");
                return Json(new { isSuccess = false, errorMessages = new List<string> { _localizer["ErrorResettingPassword"].Value } });
            }
        }
        /// <summary>
        /// Refreshes the authentication token.
        /// </summary>
        /// <param name="request">The refresh token request data.</param>
        /// <returns>JSON response with new tokens or error message.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequestDTO request)
        {
            try
            {
                _logger.LogInformation("Refresh token request received");

                var result = await _authService.RefreshToken(request);
                if (result != null)
                {
                    _authService.SaveTokensToCookies(
                        result.AccessToken,
                        result.RefreshToken,
                        result.RefreshTokenExpiry
                    );

                    _logger.LogInformation("Token refreshed successfully");
                    return Json(new { success = true, accessToken = result.AccessToken });
                }

                _logger.LogWarning("Token refresh failed");
                return Json(new { success = false, error = "Failed to refresh token" });
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Unauthorized access during token refresh");
                return Json(new { success = false, error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during token refresh");
                return Json(new { success = false, error = "An error occurred" });
            }
        }

        /// <summary>
        /// Handles user registration.
        /// </summary>
        /// <param name="model">The registration request data.</param>
        /// <returns>JSON response indicating success or failure.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register([FromBody] RegisterRequestDTO model)
        {
            try
            {
                _logger.LogInformation("Registration attempt");

                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    _logger.LogWarning("Invalid model state for registration: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }

                var response = await _authService.Register(model);

                if (response.IsSuccess)
                {
                    _logger.LogInformation("Registration successful");
                    TempData["SuccessMessage"] = _localizer["AccountCreatedPleaseLogin"].Value;
                    return Json(new { isSuccess = true });
                }
                else
                {
                    var errors = response.ErrorMessages ?? new List<string>();
                    _logger.LogWarning("Registration failed: {Errors}", string.Join(", ", errors));
                    return Json(new { isSuccess = false, errorMessages = errors });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during registration");
                return Json(new
                {
                    isSuccess = false,
                    errorMessages = new List<string> { _localizer["ErrorDuringRegistration"].Value }
                });
            }
        }

        #endregion

        #region Email Verification Operations

        /// <summary>
        /// Verifies an email address using a verification code.
        /// </summary>
        /// <param name="dto">The email verification data.</param>
        /// <returns>JSON response indicating success or failure.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailDTO dto)
        {
            try
            {
                _logger.LogInformation("Email verification attempt");

                if (!ModelState.IsValid)
                {
                    _logger.LogWarning("Invalid model state for email verification");
                    return BadRequest(new { message = _localizer["InvalidInputData"].Value });
                }

                var response = await _authService.VerifyEmailCode(dto);

                if (response.IsSuccess)
                {
                    _logger.LogInformation("Email verification successful");
                    return Ok(new { message = _localizer["EmailConfirmed"].Value });
                }
                else
                {
                    var errorMessage = response.ErrorMessages?.FirstOrDefault() ?? _localizer["InvalidCode"].Value;
                    _logger.LogWarning("Email verification failed: {Error}", errorMessage);
                    return BadRequest(new { message = errorMessage });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during email verification");
                return BadRequest(new { message = _localizer["ErrorVerifyingEmail"].Value });
            }
        }

        /// <summary>
        /// Sends a verification code to the specified email address.
        /// </summary>
        /// <param name="dto">The email address to send the code to.</param>
        /// <returns>JSON response indicating success or failure.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendCode([FromBody] SendCodeDTO dto)
        {
            try
            {
                _logger.LogInformation("Send verification code request");

                var response = await _authService.SendVerificationCode(dto);
                return Json(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error sending verification code");
                return BadRequest(new { message = _localizer["ErrorSendingCode"].Value });
            }
        }

        #endregion

        #region External Authentication Operations

        /// <summary>
        /// Handles the callback from external authentication providers.
        /// </summary>
        /// <param name="email">The user's email address.</param>
        /// <param name="isNewUser">Indicates whether the user is new.</param>
        /// <returns>Redirect to confirmation page for new users, or home page for existing users.</returns>
        [HttpGet]
        public async Task<IActionResult> ExternalLoginCallbackFromApi(string email, bool isNewUser, string? code = null, string? tx = null, string? token = null, bool popup = false, string? error = null, string? attempt = null)
        {
            var correlationId = HttpContext.TraceIdentifier;
            var safeAttemptId = SanitizeAttemptId(attempt);
            var targetOrigin = $"{Request.Scheme}://{Request.Host}";

            IActionResult BuildPopupOrLoginFailure(bool isCancelled, string? message = null)
            {
                if (popup)
                {
                    return View("ExternalLoginPopupResult", new ExternalLoginPopupResultViewModel
                    {
                        Status = isCancelled ? "cancelled" : "error",
                        Message = isCancelled
                            ? _localizer["Cancelled"].Value
                            : (string.IsNullOrWhiteSpace(message) ? _localizer["ErrorProcessingLogin"].Value : message),
                        AttemptId = safeAttemptId,
                        TargetOrigin = targetOrigin
                    });
                }

                if (!isCancelled)
                {
                    TempData["ErrorMessage"] = string.IsNullOrWhiteSpace(message)
                        ? _localizer["ErrorProcessingLogin"].Value
                        : message;
                }
                return RedirectToAction("Login");
            }

            try
            {
                _logger.LogInformation(
                    "External login callback received. CorrelationId: {CorrelationId}, IsNewUser: {IsNewUser}, HasCode: {HasCode}, HasTx: {HasTx}, Popup: {Popup}, HasError: {HasError}",
                    correlationId, isNewUser, !string.IsNullOrWhiteSpace(code), !string.IsNullOrWhiteSpace(tx), popup, !string.IsNullOrEmpty(error));

                if (!string.IsNullOrEmpty(error))
                {
                    var isCancelled = string.Equals(error, "external_login_cancelled", StringComparison.OrdinalIgnoreCase);
                    _logger.LogWarning("External login callback returned provider error. CorrelationId: {CorrelationId}, IsCancelled: {IsCancelled}", correlationId, isCancelled);
                    return BuildPopupOrLoginFailure(isCancelled);
                }

                if (isNewUser)
                {
                    var model = new ExternalLoginConfirmationDto
                    {
                        Email = email
                    };
                    _logger.LogInformation("Redirecting new external user to confirmation page. CorrelationId: {CorrelationId}", correlationId);
                    return View("ExternalLoginConfirmation", model);
                }

                string? refreshToken = "";
                DateTime refreshExpiry = DateTime.UtcNow.AddDays(7);

                if (!string.IsNullOrWhiteSpace(code))
                {
                    var httpFactory = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
                    var apiClient = httpFactory.CreateClient("EduLabAPI");
                    var exchangeResp = await apiClient.PostAsJsonAsync("Auth/exchange-external-code", new { Code = code, TransactionId = tx });
                    _logger.LogInformation(
                        "External login code exchange completed. CorrelationId: {CorrelationId}, StatusCode: {StatusCode}",
                        correlationId, (int)exchangeResp.StatusCode);

                    if (exchangeResp.IsSuccessStatusCode)
                    {
                        var raw = await exchangeResp.Content.ReadAsStringAsync();
                        using var doc = System.Text.Json.JsonDocument.Parse(raw);
                        if (doc.RootElement.TryGetProperty("data", out var dataEl) || doc.RootElement.TryGetProperty("Data", out dataEl))
                        {
                            if (dataEl.ValueKind == System.Text.Json.JsonValueKind.Object)
                            {
                                token = dataEl.TryGetProperty("token", out var tEl) || dataEl.TryGetProperty("Token", out tEl)
                                    ? tEl.GetString()
                                    : null;
                                refreshToken = dataEl.TryGetProperty("refreshToken", out var rtEl) || dataEl.TryGetProperty("RefreshToken", out rtEl)
                                    ? (rtEl.GetString() ?? "")
                                    : "";
                                if ((dataEl.TryGetProperty("refreshTokenExpiry", out var expEl) || dataEl.TryGetProperty("RefreshTokenExpiry", out expEl))
                                    && expEl.TryGetDateTime(out var parsedExp))
                                {
                                    refreshExpiry = parsedExp;
                                }
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(token))
                {
                    _logger.LogWarning("External login callback missing token after code exchange. CorrelationId: {CorrelationId}", correlationId);
                    return BuildPopupOrLoginFailure(isCancelled: false);
                }

                var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
                var validatedPrincipal = EduLab_MVC.Common.JwtTokenValidator.ValidateToken(token, config, _logger);
                if (validatedPrincipal == null)
                {
                    _logger.LogWarning("External login callback rejected invalid or forged JWT. CorrelationId: {CorrelationId}", correlationId);
                    return BuildPopupOrLoginFailure(isCancelled: false);
                }

                var roleClaim = validatedPrincipal.Claims.FirstOrDefault(c => c.Type == "role" || c.Type == ClaimTypes.Role)?.Value ?? "Student";
                var fullNameClaim = validatedPrincipal.Claims.FirstOrDefault(c => c.Type == "UserFullName" || c.Type == "FullName" || c.Type == ClaimTypes.Name)?.Value ?? email;
                var profileImage = validatedPrincipal.Claims.FirstOrDefault(c => c.Type == "ProfileImageUrl" || c.Type == "ProfileImage")?.Value ?? "/assets/images/users/default.png";

                // Save tokens to cookies for AuthorizedHttpClientService
                _authService.SaveTokensToCookies(token, refreshToken ?? "", refreshExpiry);

                SetUserInfoCookies(fullNameClaim, roleClaim, profileImage);
                SetUserSession(token, fullNameClaim, roleClaim, profileImage);

                // Migrate the guest cart to the user's cart and clear the guest ID
                await MigrateGuestCartAndCleanupAsync(token);

                TempData["SuccessMessage"] = _localizer["LoginSuccessful"].Value;
                _logger.LogInformation("External login successful. CorrelationId: {CorrelationId}, Role: {Role}, Popup: {Popup}", correlationId, roleClaim, popup);

                if (popup)
                {
                    var redirectUrl = GetRedirectUrlByRole(roleClaim);
                    return View("ExternalLoginPopupResult", new ExternalLoginPopupResultViewModel
                    {
                        Status = "success",
                        RedirectUrl = redirectUrl,
                        Message = _localizer["LoginSuccessful"].Value,
                        AttemptId = safeAttemptId,
                        TargetOrigin = targetOrigin
                    });
                }

                return RedirectByRole(roleClaim);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during external login callback. CorrelationId: {CorrelationId}", correlationId);
                return BuildPopupOrLoginFailure(isCancelled: false);
            }
        }

        private static string SanitizeAttemptId(string? attempt)
        {
            if (string.IsNullOrWhiteSpace(attempt))
                return string.Empty;

            var trimmed = attempt.Trim();
            if (trimmed.Length > 64)
                trimmed = trimmed[..64];

            return System.Text.RegularExpressions.Regex.IsMatch(trimmed, @"^[a-zA-Z0-9_-]+$")
                ? trimmed
                : string.Empty;
        }

        /// <summary>
        /// Confirms external user registration.
        /// </summary>
        /// <param name="model">The external login confirmation data.</param>
        /// <returns>Redirect to home page on success, or confirmation view with errors on failure.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ExternalLoginConfirmation(ExternalLoginConfirmationDto model)
        {
            try
            {
                _logger.LogInformation("External login confirmation");

                if (!ModelState.IsValid)
                {
                    _logger.LogWarning("Invalid model state for external login confirmation");
                    return View(model);
                }

                var response = await _authService.ConfirmExternalUser(model);

                if (!response.IsSuccess)
                {
                    foreach (var error in response.ErrorMessages)
                    {
                        ModelState.AddModelError(string.Empty, error);
                    }
                    _logger.LogWarning("External login confirmation failed");
                    return View(model);
                }

                if (response.Data != null && !string.IsNullOrEmpty(response.Data.Token))
                {
                    var token = response.Data.Token;
                    var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();
                    var jwtToken = handler.ReadJwtToken(token);

                    var roleClaim = jwtToken.Claims.FirstOrDefault(c => c.Type == "role" || c.Type == ClaimTypes.Role)?.Value ?? "Student";
                    var fullNameClaim = jwtToken.Claims.FirstOrDefault(c => c.Type == "UserFullName" || c.Type == "FullName" || c.Type == ClaimTypes.Name)?.Value ?? model.Email;
                    var profileImage = jwtToken.Claims.FirstOrDefault(c => c.Type == "ProfileImageUrl" || c.Type == "ProfileImage")?.Value ?? "/assets/images/users/default.png";

                    SetUserInfoCookies(fullNameClaim, roleClaim, profileImage);
                    SetUserSession(token, fullNameClaim, roleClaim, profileImage);

                    // Migrate the guest cart to the user's cart and clear the guest ID
                    await MigrateGuestCartAndCleanupAsync(token);

                    TempData["SuccessMessage"] = _localizer["AccountCreated"].Value;
                    _logger.LogInformation("External login confirmation successful");
                    return RedirectByRole(roleClaim);
                }

                TempData["SuccessMessage"] = _localizer["AccountCreatedPleaseLogin2"].Value;
                _logger.LogInformation("External login confirmation successful (no token)");
                return RedirectToAction("Login");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during external login confirmation");
                TempData["ErrorMessage"] = _localizer["ErrorConfirmingAccount"].Value;
                return View(model);
            }
        }

        #endregion

        #region Logout Operation

        /// <summary>
        /// Handles user logout.
        /// </summary>
        /// <returns>Redirect to home page.</returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout([FromServices] IUserService userService)
        {
            try
            {
                _logger.LogInformation("Logout request received");

                try
                {
                    userService.InvalidateCurrentUserCache();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to invalidate user cache during logout");
                }

                var refreshToken = Request.Cookies["RefreshToken"];
                if (!string.IsNullOrEmpty(refreshToken))
                {
                    await _authService.RevokeToken(refreshToken);
                }

                ClearAuthenticationCookies();
                HttpContext.Session.Clear();

                _logger.LogInformation("User logged out successfully");
                TempData["SuccessMessage"] = _localizer["LogoutSuccess"].Value;

                return RedirectToAction("Index", "Home");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during logout");
                TempData["ErrorMessage"] = _localizer["ErrorDuringLogout"].Value;
                return RedirectToAction("Index", "Home");
            }
        }

        #endregion

        #region Private Helper Methods

        /// <summary>
        /// Migrates the guest cart to the user's cart after successful authentication.
        /// </summary>
        /// <param name="token">The freshly issued access token, used for the migration API call.</param>
        private async Task MigrateGuestCartAndCleanupAsync(string token = null)
        {
            try
            {
                if (!string.IsNullOrEmpty(token))
                {
                    HttpContext.Items["AuthToken"] = token;
                }

                await _cartService.MigrateGuestCartAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to migrate guest cart after login");
            }

            Response.Cookies.Delete("GuestId");
        }

        /// <summary>
        /// Sets user information cookies.
        /// </summary>
        /// <param name="fullName">The user's full name.</param>
        /// <param name="role">The user's role.</param>
        /// <param name="profileImage">The user's profile image URL.</param>
        private void SetUserInfoCookies(string fullName, string role, string profileImage, bool rememberMe = true)
        {
            var cookieOptions = new CookieOptions
            {
                Path = "/",
                Expires = rememberMe ? DateTimeOffset.UtcNow.AddDays(7) : null,
                IsEssential = true,
                HttpOnly = false,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax
            };

            Response.Cookies.Append("UserFullName", fullName, cookieOptions);
            Response.Cookies.Append("UserRole", role, cookieOptions);
            Response.Cookies.Append("ProfileImageUrl", profileImage, cookieOptions);
        }

        /// <summary>
        /// Sets user information in session.
        /// </summary>
        /// <param name="token">The JWT token.</param>
        /// <param name="fullName">The user's full name.</param>
        /// <param name="role">The user's role.</param>
        /// <param name="profileImage">The user's profile image URL.</param>
        private void SetUserSession(string token, string fullName, string role, string profileImage)
        {
            HttpContext.Session.SetString("AuthToken", token);   // Consistent with AuthorizedHttpClientService
            HttpContext.Session.SetString("UserFullName", fullName);
            HttpContext.Session.SetString("UserRole", role);
            HttpContext.Session.SetString("ProfileImageUrl", profileImage);
        }

        /// <summary>
        /// Clears authentication cookies.
        /// </summary>
        private void ClearAuthenticationCookies()
        {
            var options = new CookieOptions
            {
                Path = "/",
                Expires = DateTimeOffset.UnixEpoch,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax
            };

            Response.Cookies.Delete("AuthToken", options);
            Response.Cookies.Delete("RefreshToken", options);
            Response.Cookies.Delete("RefreshTokenExpiry", options);
            Response.Cookies.Delete("UserFullName", options);
            Response.Cookies.Delete("UserRole", options);
            Response.Cookies.Delete("ProfileImageUrl", options);
        }

        private string GetRedirectUrlByRole(string role)
        {
            if (role == SD.Admin) return Url.Action("Index", "Dashboard", new { area = "Admin" });
            if (role == SD.Instructor) return "/Instructor/Dashboard/index";
            return Url.Action("Index", "Home", new { area = "Learner" });
        }

        /// <summary>
        /// Redirects the user to the appropriate page based on their role.
        /// </summary>
        /// <param name="role">The user's role.</param>
        /// <returns>A redirect action result.</returns>
        private IActionResult RedirectByRole(string role)
        {
            if (role == SD.Admin)
            {
                return RedirectToAction("Index", "Dashboard", new { area = "Admin" });
            }
            else if (role == SD.Instructor)
            {
                return LocalRedirect("/Instructor/Dashboard/index");
            }

            return RedirectToAction("Index", "Home", new { area = "Learner" });
        }

        #endregion
    }
}