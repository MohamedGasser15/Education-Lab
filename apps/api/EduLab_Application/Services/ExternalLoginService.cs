using EduLab_Application.ServiceInterfaces;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Application.DTOs.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using EduLab_Application.Common.Constants;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Service for handling external authentication operations (Google, Facebook, etc.).
    /// </summary>
    public class ExternalLoginService : IExternalLoginService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<ApplicationRole>? _roleManager;
        private readonly ILogger<ExternalLoginService> _logger;
        private readonly ITokenService _tokenService;
        private readonly IEmailSender _emailSender;
        private readonly IEmailTemplateService _emailTemplateService;
        private readonly IIpService _ipService;
        private readonly ILinkBuilderService _linkBuilder;
        private readonly IRefreshTokenRepository? _refreshTokenRepository;
        private readonly IConfiguration? _configuration;
        private readonly IHttpClientFactory? _httpClientFactory;
        private readonly IGoogleTokenVerifier? _googleTokenVerifier;

        /// <summary>
        /// Initializes a new instance of the <see cref="ExternalLoginService"/> class.
        /// </summary>
        public ExternalLoginService(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ILogger<ExternalLoginService> logger,
            ITokenService tokenService,
            IEmailSender emailSender,
            IEmailTemplateService emailTemplateService,
            IIpService ipService,
            ILinkBuilderService linkBuilder,
            RoleManager<ApplicationRole>? roleManager = null,
            IRefreshTokenRepository? refreshTokenRepository = null,
            IConfiguration? configuration = null,
            IHttpClientFactory? httpClientFactory = null,
            IGoogleTokenVerifier? googleTokenVerifier = null)
        {
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _signInManager = signInManager ?? throw new ArgumentNullException(nameof(signInManager));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _tokenService = tokenService ?? throw new ArgumentNullException(nameof(tokenService));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _emailTemplateService = emailTemplateService ?? throw new ArgumentNullException(nameof(emailTemplateService));
            _ipService = ipService ?? throw new ArgumentNullException(nameof(ipService));
            _linkBuilder = linkBuilder ?? throw new ArgumentNullException(nameof(linkBuilder));
            _roleManager = roleManager;
            _refreshTokenRepository = refreshTokenRepository;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _googleTokenVerifier = googleTokenVerifier;
        }

        #region External Authentication Methods

        /// <summary>
        /// Handles the callback from an external authentication provider.
        /// </summary>
        /// <param name="remoteError">Error message from the external provider, if any.</param>
        /// <param name="returnUrl">The URL to return to after successful authentication.</param>
        /// <returns>An external login callback result containing authentication information.</returns>
        public async Task<ExternalLoginCallbackResultDTO> HandleExternalLoginCallbackAsync(string remoteError, string returnUrl)
        {
            try
            {
                if (!string.IsNullOrEmpty(remoteError))
                {
                    _logger.LogWarning("External login error from provider: {RemoteError}", remoteError);
                    return new ExternalLoginCallbackResultDTO
                    {
                        Message = $"Error from provider: {remoteError}"
                    };
                }

                var info = await _signInManager.GetExternalLoginInfoAsync();
                if (info == null)
                {
                    _logger.LogWarning("Unable to retrieve external login information");
                    return new ExternalLoginCallbackResultDTO
                    {
                        Message = "Unable to retrieve external login info."
                    };
                }

                var user = await _userManager.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
                if (user != null)
                {
                    if (user.IsBanned || await _userManager.IsLockedOutAsync(user))
                    {
                        _logger.LogWarning("Blocked external login for banned/locked user {UserId}", user.Id);
                        return new ExternalLoginCallbackResultDTO { Message = "Account is banned or locked." };
                    }

                    if (user.TwoFactorEnabled)
                    {
                        _logger.LogInformation("External login for user {UserId} requires 2FA", user.Id);
                        return new ExternalLoginCallbackResultDTO
                        {
                            IsNewUser = false,
                            Email = user.Email,
                            RequiresTwoFactor = true,
                            ReturnUrl = returnUrl,
                            Message = "Two-factor authentication is required."
                        };
                    }

                    var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, false);
                    if (result.RequiresTwoFactor)
                    {
                        return new ExternalLoginCallbackResultDTO
                        {
                            IsNewUser = false,
                            Email = user.Email,
                            RequiresTwoFactor = true,
                            ReturnUrl = returnUrl,
                            Message = "Two-factor authentication is required."
                        };
                    }
                    if (result.Succeeded)
                    {
                        await _signInManager.UpdateExternalAuthenticationTokensAsync(info);
                        _logger.LogInformation("User {UserId} logged in successfully via {Provider}", user.Id, info.LoginProvider);
                        return await BuildAuthResultAsync(user, false, returnUrl);
                    }

                    _logger.LogWarning("External login sign-in failed for user {UserId}", user.Id);
                    return new ExternalLoginCallbackResultDTO
                    {
                        Message = "External login sign-in failed"
                    };
                }

                var email = info.Principal.FindFirstValue(ClaimTypes.Email);
                var emailVerifiedClaim = info.Principal.FindFirstValue("email_verified");
                if (string.IsNullOrWhiteSpace(email) || string.Equals(emailVerifiedClaim, "false", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("External login rejected: missing or unverified email from {Provider}", info.LoginProvider);
                    return new ExternalLoginCallbackResultDTO { Message = "Verified email is required." };
                }

                var name = info.Principal.FindFirstValue(ClaimTypes.Name) ??
                           info.Principal.FindFirstValue(ClaimTypes.GivenName) ?? email;

                _logger.LogInformation("External user detected with email: {Email}", email);

                var existingUser = await _userManager.FindByEmailAsync(email);
                if (existingUser != null)
                {
                    if (existingUser.IsBanned || await _userManager.IsLockedOutAsync(existingUser))
                    {
                        _logger.LogWarning("Blocked external account-link for banned/locked user {UserId}", existingUser.Id);
                        return new ExternalLoginCallbackResultDTO { Message = "Account is banned or locked." };
                    }

                    if (existingUser.TwoFactorEnabled)
                    {
                        return new ExternalLoginCallbackResultDTO
                        {
                            IsNewUser = false,
                            Email = existingUser.Email,
                            RequiresTwoFactor = true,
                            ReturnUrl = returnUrl,
                            Message = "Two-factor authentication is required."
                        };
                    }

                    _logger.LogInformation("Email {Email} already exists. Linking external login.", email);
                    await _userManager.AddLoginAsync(existingUser, info);
                    return await BuildAuthResultAsync(existingUser, false, returnUrl);
                }

                _logger.LogInformation("Creating new user automatically for email: {Email}", email);
                var newUser = new ApplicationUser
                {
                    FullName = name,
                    Email = email,
                    UserName = email,
                    CreatedAt = DateTime.UtcNow,
                    EmailConfirmed = true,
                    PreferredLanguage = CultureInfo.CurrentUICulture.Name
                };

                var createResult = await _userManager.CreateAsync(newUser);
                if (createResult.Succeeded)
                {
                    await _userManager.AddToRoleAsync(newUser, SD.Student);
                    await _userManager.AddLoginAsync(newUser, info);
                    return await BuildAuthResultAsync(newUser, false, returnUrl);
                }
                else
                {
                    _logger.LogError("Failed to create user {Email}: {Errors}", email, string.Join(", ", createResult.Errors.Select(e => e.Description)));
                    return new ExternalLoginCallbackResultDTO
                    {
                        Message = "Failed to create account"
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during external login callback handling");
                return new ExternalLoginCallbackResultDTO
                {
                    Message = "An unexpected error occurred during external login."
                };
            }
        }

        /// <summary>
        /// Confirms and creates a new user from external authentication.
        /// </summary>
        /// <param name="model">The external login confirmation data.</param>
        /// <returns>An identity result indicating success or failure.</returns>
        /// <exception cref="ArgumentNullException">Thrown when model is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown when external login info is invalid or email is already registered.</exception>
        public async Task<ExternalLoginCallbackResultDTO> ConfirmExternalUserAsync(ExternalLoginConfirmationDto model)
        {
            try
            {
                if (model == null)
                    throw new ArgumentNullException(nameof(model));

                _logger.LogInformation("Confirming external user registration for email: {Email}", model.Email);

                var info = await _signInManager.GetExternalLoginInfoAsync();
                if (info == null)
                {
                    _logger.LogError("Invalid external login info during confirmation");
                    throw new InvalidOperationException("Invalid external login info.");
                }

                var existingUser = await _userManager.FindByEmailAsync(model.Email);
                if (existingUser != null)
                {
                    _logger.LogWarning("Email {Email} is already registered", model.Email);
                    throw new InvalidOperationException("Email is already registered.");
                }

                var user = new ApplicationUser
                {
                    FullName = model.Name,
                    Email = model.Email,
                    UserName = model.Email,
                    CreatedAt = DateTime.UtcNow,
                    EmailConfirmed = true,
                    PreferredLanguage = CultureInfo.CurrentUICulture.Name
                };

                var result = await _userManager.CreateAsync(user);
                if (!result.Succeeded)
                {
                    _logger.LogError("User creation failed for email {Email}: {Errors}", model.Email, string.Join(", ", result.Errors.Select(e => e.Description)));
                    return new ExternalLoginCallbackResultDTO { Message = "User creation failed" };
                }

                await _userManager.AddToRoleAsync(user, SD.Student);

                var loginResult = await _userManager.AddLoginAsync(user, info);
                if (!loginResult.Succeeded)
                {
                    _logger.LogError("Adding external login failed for user {UserId}: {Errors}", user.Id, string.Join(", ", loginResult.Errors.Select(e => e.Description)));
                    return new ExternalLoginCallbackResultDTO { Message = "Adding external login failed" };
                }

                await _userManager.UpdateAsync(user);

                _logger.LogInformation("External user confirmed and created successfully for email: {Email}", model.Email);

                var token = await _tokenService.GenerateAccessToken(user);
                await SendLoginNotificationEmailAsync(user);

                return new ExternalLoginCallbackResultDTO
                {
                    Email = user.Email,
                    Message = "External user confirmed",
                    Token = token,
                    IsNewUser = false
                };
            }
            catch (ArgumentNullException ex)
            {
                _logger.LogError(ex, "Null argument in ConfirmExternalUserAsync method");
                throw;
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogError(ex, "Invalid operation during external user confirmation");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during external user confirmation for email: {Email}", model?.Email);
                throw;
            }
        }

        /// <summary>
        /// Configures authentication properties for external authentication.
        /// </summary>
        /// <param name="provider">The authentication provider name.</param>
        /// <param name="redirectUrl">The redirect URL after authentication.</param>
        /// <returns>Authentication properties for the external provider.</returns>
        /// <exception cref="ArgumentException">Thrown when provider or redirectUrl is null or empty.</exception>
        public AuthenticationProperties ConfigureExternalAuthProperties(string provider, string redirectUrl)
        {
            try
            {
                if (string.IsNullOrEmpty(provider))
                    throw new ArgumentException("Provider cannot be null or empty.", nameof(provider));

                if (string.IsNullOrEmpty(redirectUrl))
                    throw new ArgumentException("Redirect URL cannot be null or empty.", nameof(redirectUrl));

                _logger.LogInformation("Configuring external auth properties for provider: {Provider}", provider);

                return _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
            }
            catch (ArgumentException ex)
            {
                _logger.LogError(ex, "Invalid argument in ConfigureExternalAuthProperties method");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error configuring external auth properties for provider: {Provider}", provider);
                throw;
            }
        }

        #endregion

        #region External Login Info Methods

        /// <summary>
        /// Retrieves external login information from the current context.
        /// </summary>
        /// <returns>External login information.</returns>
        public async Task<ExternalLoginInfo> GetExternalLoginInfoAsync()
        {
            try
            {
                _logger.LogDebug("Retrieving external login information");

                var info = await _signInManager.GetExternalLoginInfoAsync();

                if (info == null)
                    _logger.LogWarning("No external login information found");
                else
                    _logger.LogDebug("External login info retrieved for provider: {Provider}", info.LoginProvider);

                return info;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error retrieving external login information");
                throw;
            }
        }

        /// <summary>
        /// Finds a user by their external login information.
        /// </summary>
        /// <param name="provider">The authentication provider name.</param>
        /// <param name="key">The provider key.</param>
        /// <returns>The application user if found; otherwise, null.</returns>
        /// <exception cref="ArgumentException">Thrown when provider or key is null or empty.</exception>
        public async Task<ApplicationUser> FindByExternalLoginAsync(string provider, string key)
        {
            try
            {
                if (string.IsNullOrEmpty(provider))
                    throw new ArgumentException("Provider cannot be null or empty.", nameof(provider));

                if (string.IsNullOrEmpty(key))
                    throw new ArgumentException("Key cannot be null or empty.", nameof(key));

                _logger.LogDebug("Finding user by external login: Provider={Provider}, Key={Key}", provider, key);

                var user = await _userManager.FindByLoginAsync(provider, key);

                if (user == null)
                    _logger.LogDebug("No user found for external login: Provider={Provider}, Key={Key}", provider, key);
                else
                    _logger.LogDebug("User {UserId} found for external login", user.Id);

                return user;
            }
            catch (ArgumentException ex)
            {
                _logger.LogError(ex, "Invalid argument in FindByExternalLoginAsync method");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error finding user by external login: Provider={Provider}, Key={Key}", provider, key);
                throw;
            }
        }

        /// <summary>
        /// Signs in a user using external authentication.
        /// </summary>
        /// <param name="provider">The authentication provider name.</param>
        /// <param name="key">The provider key.</param>
        /// <param name="isPersistent">Whether the sign-in should be persistent.</param>
        /// <returns>The result of the sign-in operation.</returns>
        /// <exception cref="ArgumentException">Thrown when provider or key is null or empty.</exception>
        public async Task<SignInResult> ExternalLoginSignInAsync(string provider, string key, bool isPersistent)
        {
            try
            {
                if (string.IsNullOrEmpty(provider))
                    throw new ArgumentException("Provider cannot be null or empty.", nameof(provider));

                if (string.IsNullOrEmpty(key))
                    throw new ArgumentException("Key cannot be null or empty.", nameof(key));

                _logger.LogInformation("Signing in user via external login: Provider={Provider}, Key={Key}", provider, key);

                var result = await _signInManager.ExternalLoginSignInAsync(provider, key, isPersistent);

                _logger.LogInformation("External login sign-in result: {Succeeded}", result.Succeeded);

                return result;
            }
            catch (ArgumentException ex)
            {
                _logger.LogError(ex, "Invalid argument in ExternalLoginSignInAsync method");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during external login sign-in: Provider={Provider}, Key={Key}", provider, key);
                throw;
            }
        }

        /// <summary>
        /// Updates external authentication tokens for the current user.
        /// </summary>
        /// <param name="info">The external login information.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when info is null.</exception>
        public async Task UpdateExternalAuthTokensAsync(ExternalLoginInfo info)
        {
            try
            {
                if (info == null)
                    throw new ArgumentNullException(nameof(info));

                _logger.LogDebug("Updating external authentication tokens for provider: {Provider}", info.LoginProvider);

                await _signInManager.UpdateExternalAuthenticationTokensAsync(info);

                _logger.LogDebug("External authentication tokens updated successfully");
            }
            catch (ArgumentNullException ex)
            {
                _logger.LogError(ex, "Null argument in UpdateExternalAuthTokensAsync method");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error updating external authentication tokens");
                throw;
            }
        }

        /// <summary>
        /// Adds an external login to an existing user.
        /// </summary>
        /// <param name="user">The application user.</param>
        /// <param name="info">The external login information.</param>
        /// <returns>An identity result indicating success or failure.</returns>
        /// <exception cref="ArgumentNullException">Thrown when user or info is null.</exception>
        public async Task<IdentityResult> AddExternalLoginAsync(ApplicationUser user, ExternalLoginInfo info)
        {
            try
            {
                if (user == null)
                    throw new ArgumentNullException(nameof(user));

                if (info == null)
                    throw new ArgumentNullException(nameof(info));

                _logger.LogInformation("Adding external login for user {UserId} with provider: {Provider}", user.Id, info.LoginProvider);

                var result = await _userManager.AddLoginAsync(user, info);

                if (result.Succeeded)
                    _logger.LogInformation("External login added successfully for user {UserId}", user.Id);
                else
                    _logger.LogError("Failed to add external login for user {UserId}: {Errors}", user.Id, string.Join(", ", result.Errors.Select(e => e.Description)));

                return result;
            }
            catch (ArgumentNullException ex)
            {
                _logger.LogError(ex, "Null argument in AddExternalLoginAsync method");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error adding external login for user {UserId}", user?.Id);
                throw;
            }
        }

        private async Task SendLoginNotificationEmailAsync(ApplicationUser user)
        {
            try
            {
                var ipAddress = _ipService.GetClientIpAddress();
                var deviceName = System.Net.Dns.GetHostName();
                var requestTime = DateTime.Now;
                var passwordResetLink = _linkBuilder.GenerateResetPasswordLink(user.Id);

                var emailBody = _emailTemplateService.GenerateLoginEmail(
                    user, ipAddress, deviceName, requestTime, passwordResetLink, user.PreferredLanguage ?? "en"
                );

                await _emailSender.SendEmailAsync(user.Email, _emailTemplateService.GetLocalizedText("EmailSubjectLoginVerification", user.PreferredLanguage ?? "en"), emailBody);
                _logger.LogInformation("Login notification email sent to user {UserId}", user.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send login notification email to user {UserId}", user.Id);
            }
        }

        #endregion

        #region Mobile External Login Methods

        /// <summary>
        /// Handles Google login from a mobile app by validating the Google ID token.
        /// </summary>
        /// <param name="idToken">The Google ID token issued to the mobile client.</param>
        /// <returns>An external login callback result containing authentication information.</returns>
        public async Task<ExternalLoginCallbackResultDTO> HandleGoogleMobileLoginAsync(string idToken)
        {
            if (string.IsNullOrEmpty(idToken))
                return new ExternalLoginCallbackResultDTO { Message = "idToken is required." };

            try
            {
                var audiences = new List<string>();

                var googleClientId = _configuration?["Authentication:Google:ClientId"];
                if (!string.IsNullOrEmpty(googleClientId) && googleClientId != "YOUR_GOOGLE_CLIENT_ID")
                    audiences.Add(googleClientId);

                var mobileClientId = _configuration?["Authentication:Google:MobileClientId"];
                if (!string.IsNullOrEmpty(mobileClientId))
                    audiences.Add(mobileClientId);

                var validAudiences = _configuration?.GetSection("Authentication:Google:ValidAudiences").Get<string[]>();
                if (validAudiences != null && validAudiences.Length > 0)
                    audiences.AddRange(validAudiences);

                if (!audiences.Any())
                {
                    _logger.LogError("Google mobile login rejected: no Google client IDs / ValidAudiences configured.");
                    return new ExternalLoginCallbackResultDTO { Message = "Google authentication is not configured." };
                }

                if (_googleTokenVerifier == null)
                {
                    _logger.LogError("Google token verifier is not configured.");
                    return new ExternalLoginCallbackResultDTO { Message = "Google authentication is not configured." };
                }

                var payload = await _googleTokenVerifier.VerifyAsync(idToken, audiences.Distinct(StringComparer.Ordinal).ToArray());

                if (!payload.EmailVerified)
                {
                    _logger.LogWarning("Google mobile login rejected: email is not verified by Google.");
                    return new ExternalLoginCallbackResultDTO { Message = "Google email is not verified." };
                }

                if (string.IsNullOrWhiteSpace(payload.Subject) || string.IsNullOrWhiteSpace(payload.Email))
                {
                    _logger.LogWarning("Google mobile login rejected: required identity claims are missing.");
                    return new ExternalLoginCallbackResultDTO { Message = "Invalid Google token." };
                }

                var email = payload.Email;
                var name = payload.Name ?? email;
                var providerKey = payload.Subject;

                _logger.LogInformation("Google mobile login attempt for email: {Email}", email);

                var user = await _userManager.FindByLoginAsync("Google", providerKey);
                if (user != null)
                {
                    return await BuildAuthResultAsync(user, false, null);
                }

                if (!string.IsNullOrEmpty(email))
                {
                    var existingUser = await _userManager.FindByEmailAsync(email);
                    if (existingUser != null)
                    {
                        _logger.LogInformation("Email {Email} already exists. Linking Google login.", email);
                        await _userManager.AddLoginAsync(existingUser, new UserLoginInfo("Google", providerKey, "Google"));
                        return await BuildAuthResultAsync(existingUser, false, null);
                    }
                }

                var newUser = new ApplicationUser
                {
                    FullName = name ?? string.Empty,
                    Email = email,
                    UserName = email,
                    EmailConfirmed = !string.IsNullOrEmpty(email),
                    PreferredLanguage = CultureInfo.CurrentUICulture.Name,
                    CreatedAt = DateTime.UtcNow
                };

                var createResult = await _userManager.CreateAsync(newUser);
                if (!createResult.Succeeded)
                {
                    _logger.LogError("Google user creation failed for email {Email}: {Errors}", email, string.Join(", ", createResult.Errors.Select(e => e.Description)));
                    return new ExternalLoginCallbackResultDTO { Message = "User creation failed" };
                }

                if (_roleManager != null && !await _roleManager.RoleExistsAsync(SD.Student))
                {
                    await _roleManager.CreateAsync(new ApplicationRole { Name = SD.Student });
                }
                await _userManager.AddToRoleAsync(newUser, SD.Student);
                await _userManager.AddLoginAsync(newUser, new UserLoginInfo("Google", providerKey, "Google"));

                return await BuildAuthResultAsync(newUser, true, null);
            }
            catch (InvalidExternalTokenException)
            {
                _logger.LogWarning("Invalid Google ID token rejected.");
                return new ExternalLoginCallbackResultDTO { Message = "Invalid Google token." };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during Google mobile login");
                return new ExternalLoginCallbackResultDTO { Message = "Google login failed." };
            }
        }

        /// <summary>
        /// Handles Facebook login from a mobile app by validating the Facebook access token.
        /// </summary>
        /// <param name="accessToken">The Facebook access token issued to the mobile client.</param>
        /// <returns>An external login callback result containing authentication information.</returns>
        public async Task<ExternalLoginCallbackResultDTO> HandleFacebookMobileLoginAsync(string accessToken)
        {
            if (string.IsNullOrEmpty(accessToken))
                return new ExternalLoginCallbackResultDTO { Message = "accessToken is required." };

            try
            {
                var requestUrl = $"https://graph.facebook.com/v19.0/me?fields=id,name,email,picture.width(400)&access_token={Uri.EscapeDataString(accessToken)}";

                if (_httpClientFactory == null)
                {
                    _logger.LogError("Facebook HTTP client factory is not configured.");
                    return new ExternalLoginCallbackResultDTO { Message = "Facebook authentication is not configured." };
                }

                using var httpClient = _httpClientFactory.CreateClient();
                httpClient.Timeout = TimeSpan.FromSeconds(15);

                var response = await httpClient.GetAsync(requestUrl);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Facebook Graph API verification failed: {StatusCode}", response.StatusCode);
                    return new ExternalLoginCallbackResultDTO { Message = "Invalid Facebook access token." };
                }

                var jsonContent = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(jsonContent);
                var root = doc.RootElement;

                if (!root.TryGetProperty("id", out var idProp) || string.IsNullOrEmpty(idProp.GetString()))
                {
                    _logger.LogWarning("Facebook Graph API response missing user id");
                    return new ExternalLoginCallbackResultDTO { Message = "Failed to retrieve Facebook user information." };
                }

                var providerKey = idProp.GetString()!;
                var name = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                var email = root.TryGetProperty("email", out var emailProp) ? emailProp.GetString() : null;

                string? pictureUrl = null;
                if (root.TryGetProperty("picture", out var pictureProp) &&
                    pictureProp.TryGetProperty("data", out var dataProp) &&
                    dataProp.TryGetProperty("url", out var urlProp))
                {
                    pictureUrl = urlProp.GetString();
                }

                _logger.LogInformation("Facebook mobile login attempt for providerKey: {Key}, email: {Email}", providerKey, email);

                // 1. Check if user already linked with Facebook login
                var user = await _userManager.FindByLoginAsync("Facebook", providerKey);
                if (user != null)
                {
                    return await BuildAuthResultAsync(user, false, null);
                }

                // 2. Check if user exists by email (if email is provided)
                if (!string.IsNullOrEmpty(email))
                {
                    var existingUser = await _userManager.FindByEmailAsync(email);
                    if (existingUser != null)
                    {
                        _logger.LogInformation("Email {Email} already exists. Linking Facebook login.", email);
                        await _userManager.AddLoginAsync(existingUser, new UserLoginInfo("Facebook", providerKey, "Facebook"));
                        return await BuildAuthResultAsync(existingUser, false, null);
                    }
                }

                // 3. Register new user
                var resolvedEmail = !string.IsNullOrEmpty(email) ? email : $"fb_{providerKey}@facebook.edulab.app";
                var newUser = new ApplicationUser
                {
                    FullName = !string.IsNullOrWhiteSpace(name) ? name : "Facebook User",
                    Email = resolvedEmail,
                    UserName = resolvedEmail,
                    EmailConfirmed = !string.IsNullOrEmpty(email),
                    ProfileImageUrl = pictureUrl,
                    PreferredLanguage = CultureInfo.CurrentUICulture.Name,
                    CreatedAt = DateTime.UtcNow
                };

                var createResult = await _userManager.CreateAsync(newUser);
                if (!createResult.Succeeded)
                {
                    _logger.LogError("Facebook user creation failed for email {Email}: {Errors}", resolvedEmail, string.Join(", ", createResult.Errors.Select(e => e.Description)));
                    return new ExternalLoginCallbackResultDTO { Message = "User creation failed." };
                }

                if (_roleManager != null && !await _roleManager.RoleExistsAsync(SD.Student))
                {
                    await _roleManager.CreateAsync(new ApplicationRole { Name = SD.Student });
                }
                await _userManager.AddToRoleAsync(newUser, SD.Student);
                await _userManager.AddLoginAsync(newUser, new UserLoginInfo("Facebook", providerKey, "Facebook"));

                return await BuildAuthResultAsync(newUser, true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during Facebook mobile login");
                return new ExternalLoginCallbackResultDTO { Message = "Facebook login failed." };
            }
        }

        #endregion

        #region Private Helper Methods

        /// <summary>
        /// Builds the external login result with access + refresh tokens.
        /// </summary>
        private async Task<ExternalLoginCallbackResultDTO> BuildAuthResultAsync(
            ApplicationUser user,
            bool isNewUser,
            string? returnUrl)
        {
            if (user.IsBanned || await _userManager.IsLockedOutAsync(user))
            {
                _logger.LogWarning("Blocked external login for banned or locked user {UserId}", user.Id);
                return new ExternalLoginCallbackResultDTO
                {
                    Message = "Account is banned or locked."
                };
            }

            if (user.TwoFactorEnabled)
            {
                _logger.LogInformation("External login requires 2FA verification for user {UserId}", user.Id);
                return new ExternalLoginCallbackResultDTO
                {
                    IsNewUser = isNewUser,
                    Email = user.Email,
                    RequiresTwoFactor = true,
                    Message = "Two-factor authentication is required."
                };
            }

            var accessToken = await _tokenService.GenerateAccessToken(user);
            var refreshToken = _tokenService.GenerateRefreshToken();
            var refreshTokenExpiry = DateTime.UtcNow.AddDays(7);

            if (_refreshTokenRepository != null)
            {
                await _refreshTokenRepository.SaveRefreshTokenAsync(user.Id, refreshToken, refreshTokenExpiry);
            }
            await SendLoginNotificationEmailAsync(user);

            var roles = await _userManager.GetRolesAsync(user);
            var userDto = new UserDTO
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email ?? string.Empty,
                ProfileImageUrl = user.ProfileImageUrl,
                Role = roles.FirstOrDefault() ?? SD.Student,
                PreferredLanguage = user.PreferredLanguage,
                CreatedAt = user.CreatedAt
            };

            return new ExternalLoginCallbackResultDTO
            {
                IsNewUser = isNewUser,
                Email = user.Email,
                Message = "Logged in successfully via external provider",
                ReturnUrl = returnUrl,
                Token = accessToken,
                RefreshToken = refreshToken,
                RefreshTokenExpiry = refreshTokenExpiry,
                HasPassword = await _userManager.HasPasswordAsync(user),
                User = userDto
            };
        }

        #endregion
    }
}
