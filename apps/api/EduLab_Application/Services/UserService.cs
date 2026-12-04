using AutoMapper;
using EduLab_Application.Common;
using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Service for managing user operations including registration, authentication, and user management
    /// </summary>
    public class UserService : IUserService
    {
        #region Dependencies

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<ApplicationRole> _roleManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ITokenService _tokenService;
        private readonly IMapper _mapper;
        private readonly IMemoryCache _cache;
        private readonly IEmailSender _emailSender;
        private readonly IEmailTemplateService _emailTemplateService;
        private readonly ICurrentUserService _currentUserService;
        private readonly IInstructorApplicationRepository _instructorApplicationRepository;
        private readonly ILogger<UserService> _logger;
        private readonly IOtpSecurityStore _otpSecurityStore;
        private readonly IUserRoleQuery? _userRoleQuery;
        private const int OtpExpiryMinutes = 10;

        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the UserService class
        /// </summary>
        public UserService(
            UserManager<ApplicationUser> userManager,
            RoleManager<ApplicationRole> roleManager,
            SignInManager<ApplicationUser> signInManager,
            ITokenService tokenService,
            IMapper mapper,
            IMemoryCache cache,
            IEmailSender emailSender,
            IEmailTemplateService emailTemplateService,
            ICurrentUserService currentUserService,
            IInstructorApplicationRepository instructorApplicationRepository,
            ILogger<UserService> logger,
            IConfiguration? configuration = null,
            IHostEnvironment? hostEnvironment = null,
            IOtpSecurityStore? otpSecurityStore = null,
            IUserRoleQuery? userRoleQuery = null)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _signInManager = signInManager;
            _tokenService = tokenService;
            _mapper = mapper;
            _cache = cache;
            _emailSender = emailSender;
            _emailTemplateService = emailTemplateService;
            _currentUserService = currentUserService;
            _instructorApplicationRepository = instructorApplicationRepository;
            _logger = logger;
            _otpSecurityStore = otpSecurityStore ?? new OtpSecurityStore(configuration, hostEnvironment);
            _userRoleQuery = userRoleQuery;
        }

        #endregion

        #region Authentication & Registration

        /// <summary>
        /// Initiates the forgot password process by sending a reset code
        /// </summary>
        public async Task<ApiResponse<object>> ForgotPasswordAsync(string email)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(email);
                if (string.IsNullOrEmpty(normalizedEmail))
                {
                    return ApiResponse<object>.FailResponse("البريد الإلكتروني مطلوب", new List<string> { "Email is required" });
                }

                _logger.LogInformation("Forgot password request received.");

                var user = await _userManager.FindByEmailAsync(normalizedEmail);
                if (user == null)
                {
                    // For security reasons, we don't reveal if the email exists or not
                    _logger.LogWarning("Forgot password attempt for non-existent account.");
                    return ApiResponse<object>.SuccessResponse(
                        "إذا كان البريد الإلكتروني مسجلاً لدينا، فسيتم إرسال رمز التحقق",
                        "Request processed"
                    );
                }

                var rateCheck = TryReserveOtpSend("PasswordReset", normalizedEmail);
                if (!rateCheck.Allowed)
                {
                    return ApiResponse<object>.FailResponse(rateCheck.ArabicMessage!, new List<string> { rateCheck.EnglishMessage! });
                }

                var resetCode = GenerateRandomCode();
                StoreOtpEntry("PasswordReset", normalizedEmail, resetCode, user.Id);

                var emailBody = _emailTemplateService.GeneratePasswordResetEmail(resetCode, user.PreferredLanguage ?? "en");
                await _emailSender.SendEmailAsync(normalizedEmail, _emailTemplateService.GetLocalizedText("EmailSubjectPasswordReset", user.PreferredLanguage ?? "en"), emailBody);

                _logger.LogInformation("Password reset code sent for user {UserId}.", user.Id);
                return ApiResponse<object>.SuccessResponse(
                    "إذا كان البريد الإلكتروني مسجلاً لدينا، فسيتم إرسال رمز التحقق",
                    "Reset code sent"
                );
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء معالجة طلب استعادة كلمة المرور");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ أثناء معالجة طلبك",
                    new List<string> { "An error occurred while processing your request." }
                );
            }
        }

        /// <summary>
        /// Verifies the password reset code
        /// </summary>
        public async Task<ApiResponse<object>> VerifyResetCodeAsync(string email, string code)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(email);
                if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrWhiteSpace(code))
                {
                    return ApiResponse<object>.FailResponse("بيانات التحقق غير صالحة", new List<string> { "Invalid verification payload" });
                }

                var user = await _userManager.FindByEmailAsync(normalizedEmail);
                var result = await VerifyAndConsumeOtpAsync("PasswordReset", normalizedEmail, code, user?.Id);
                if (!result.Success)
                {
                    return ApiResponse<object>.FailResponse(result.ArabicMessage!, new List<string> { result.EnglishMessage! });
                }

                _otpSecurityStore.SetVerificationFlag($"passwordResetVerified:{normalizedEmail}", user!.Id, TimeSpan.FromMinutes(OtpExpiryMinutes));
                return ApiResponse<object>.SuccessResponse("تم التحقق من الكود بنجاح", "Code verified");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء التحقق من كود استعادة كلمة المرور");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ أثناء التحقق من الكود",
                    new List<string> { "An error occurred while verifying the code." }
                );
            }
        }

        /// <summary>
        /// Resets the user's password
        /// </summary>
        public async Task<ApiResponse<object>> ResetPasswordAsync(ResetPasswordDTO dto)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(dto.Email);
                var verifiedKey = $"passwordResetVerified:{normalizedEmail}";
                if (!_otpSecurityStore.TryConsumeVerificationFlag(verifiedKey, out var expectedUserId))
                {
                    return ApiResponse<object>.FailResponse(
                        "يجب التحقق من الكود أولاً",
                        new List<string> { "Code not verified" }
                    );
                }

                var user = await _userManager.FindByEmailAsync(normalizedEmail);
                if (user == null || (expectedUserId != null && !string.Equals(expectedUserId, user.Id, StringComparison.Ordinal)))
                {
                    return ApiResponse<object>.FailResponse(
                        "المستخدم غير موجود",
                        new List<string> { "User not found" }
                    );
                }

                var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
                var result = await _userManager.ResetPasswordAsync(user, resetToken, dto.NewPassword);

                if (result.Succeeded)
                {
                    var emailBody = _emailTemplateService.GeneratePasswordResetConfirmationEmail(user.PreferredLanguage ?? "en");
                    await _emailSender.SendEmailAsync(normalizedEmail, _emailTemplateService.GetLocalizedText("EmailSubjectPasswordChanged", user.PreferredLanguage ?? "en"), emailBody);

                    _logger.LogInformation("Password reset successful for user {UserId}", user.Id);
                    return ApiResponse<object>.SuccessResponse("تم تغيير كلمة المرور بنجاح", "Password reset");
                }

                var errors = result.Errors.Select(e => e.Description).ToList();
                _logger.LogWarning("Password reset failed for user {UserId}: {Errors}", user.Id, string.Join(", ", errors));
                return ApiResponse<object>.FailResponse("فشل تغيير كلمة المرور", errors);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء إعادة تعيين كلمة المرور");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ أثناء إعادة تعيين كلمة المرور",
                    new List<string> { "An error occurred while resetting the password." }
                );
            }
        }

        /// <summary>
        /// Registers a new user in the system
        /// </summary>
        public async Task<ApiResponse<object>> Register(RegisterRequestDTO request, string? preferredLanguage = null)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(request.Email);
                var confirmedKey = $"emailConfirmed:{normalizedEmail}";
                if (!_otpSecurityStore.HasVerificationFlag(confirmedKey))
                {
                    return ApiResponse<object>.FailResponse(
                        "يجب تأكيد البريد الإلكتروني أولاً قبل التسجيل.",
                        new List<string> { "Email not confirmed" }
                    );
                }

                if (await IsEmailExistsAsync(normalizedEmail))
                {
                    return ApiResponse<object>.FailResponse(
                        "هذا البريد الإلكتروني مستخدم مسبقاً",
                        new List<string> { "Duplicate email" }
                    );
                }

                if (await IsFullNameExistsAsync(request.FullName))
                {
                    return ApiResponse<object>.FailResponse(
                        "هذا الاسم مستخدم مسبقاً",
                        new List<string> { "Duplicate full name" }
                    );
                }

                var user = new ApplicationUser
                {
                    UserName = normalizedEmail,
                    Email = normalizedEmail,
                    FullName = request.FullName,
                    EmailConfirmed = true,
                    PreferredLanguage = preferredLanguage
                };

                var result = await CreateUserAsync(user, request.Password);
                if (!result.Succeeded)
                {
                    return ApiResponse<object>.FailResponse(
                        "فشل إنشاء المستخدم",
                        result.Errors.Select(e => e.Description).ToList()
                    );
                }

                _otpSecurityStore.RemoveVerificationFlag(confirmedKey);

                var userDto = _mapper.Map<UserDTO>(user);
                return ApiResponse<object>.SuccessResponse(userDto, "Registration successful");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء تسجيل المستخدم");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ غير متوقع أثناء التسجيل",
                    new List<string> { "An unexpected error occurred during registration." }
                );
            }
        }

        /// <summary>
        /// Verifies email confirmation code
        /// </summary>
        public async Task<ApiResponse<object>> VerifyEmailCodeAsync(string email, string code)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(email);
                if (string.IsNullOrEmpty(normalizedEmail) || string.IsNullOrWhiteSpace(code))
                {
                    return ApiResponse<object>.FailResponse("بيانات التحقق غير صالحة", new List<string> { "Invalid verification payload" });
                }

                var result = await VerifyAndConsumeOtpAsync("EmailVerification", normalizedEmail, code, null);
                if (!result.Success)
                {
                    return ApiResponse<object>.FailResponse(result.ArabicMessage!, new List<string> { result.EnglishMessage! });
                }

                _otpSecurityStore.SetVerificationFlag($"emailConfirmed:{normalizedEmail}", "1", TimeSpan.FromMinutes(30));
                return ApiResponse<object>.SuccessResponse("تم تأكيد البريد الإلكتروني بنجاح", "Email confirmed");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء التحقق من كود البريد الإلكتروني");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ غير متوقع أثناء التحقق من الكود",
                    new List<string> { "An unexpected error occurred while verifying the code." }
                );
            }
        }

        /// <summary>
        /// Sends verification code to user email
        /// </summary>
        public async Task<ApiResponse<object>> SendVerificationCodeAsync(string email)
        {
            try
            {
                var normalizedEmail = NormalizeEmail(email);
                if (string.IsNullOrEmpty(normalizedEmail))
                {
                    return ApiResponse<object>.FailResponse("البريد الإلكتروني مطلوب", new List<string> { "Email is required" });
                }

                if (await IsEmailExistsAsync(normalizedEmail))
                {
                    return ApiResponse<object>.FailResponse(
                        "هذا البريد الإلكتروني مستخدم مسبقاً",
                        new List<string> { "Email already exists" }
                    );
                }

                var rateCheck = TryReserveOtpSend("EmailVerification", normalizedEmail);
                if (!rateCheck.Allowed)
                {
                    return ApiResponse<object>.FailResponse(rateCheck.ArabicMessage!, new List<string> { rateCheck.EnglishMessage! });
                }

                var code = GenerateRandomCode();
                StoreOtpEntry("EmailVerification", normalizedEmail, code, null);

                var emailBody = _emailTemplateService.GenerateVerificationEmail(code, CultureInfo.CurrentUICulture.Name);
                await _emailSender.SendEmailAsync(normalizedEmail, _emailTemplateService.GetLocalizedText("EmailSubjectVerificationCode", CultureInfo.CurrentUICulture.Name ?? "en"), emailBody);

                return ApiResponse<object>.SuccessResponse("تم إرسال كود التفعيل إلى بريدك الإلكتروني", "Code sent");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء إرسال كود التحقق");
                return ApiResponse<object>.FailResponse(
                    "حدث خطأ غير متوقع أثناء إرسال كود التحقق",
                    new List<string> { "An unexpected error occurred while sending the verification code." }
                );
            }
        }

        #endregion

        #region User Management

        /// <summary>
        /// Retrieves all users with their roles
        /// </summary>
        public async Task<List<UserDTO>> GetAllUsersWithRolesAsync()
        {
            try
            {
                const string cacheKey = "AllUsersWithRoles";
                if (_cache.TryGetValue(cacheKey, out List<UserDTO> cachedUsers))
                {
                    return cachedUsers;
                }

                var users = await _userManager.Users
                    .Include(u => u.Enrollments)
                    .Include(u => u.CoursesCreated)
                    .AsNoTracking()
                    .ToListAsync();

                // Batch role lookup: one query per ROLE (~6) instead of one per user (~200).
                var roles = await _roleManager.Roles.ToListAsync();
                var rolesByUserId = new Dictionary<string, List<string>>();
                foreach (var role in roles)
                {
                    var usersInRole = await _userManager.GetUsersInRoleAsync(role.Name);
                    foreach (var userInRole in usersInRole)
                    {
                        if (!rolesByUserId.TryGetValue(userInRole.Id, out var roleList))
                        {
                            roleList = new List<string>();
                            rolesByUserId[userInRole.Id] = roleList;
                        }
                        roleList.Add(role.Name);
                    }
                }

                var userDtos = new List<UserDTO>(users.Count);

                foreach (var user in users)
                {
                    userDtos.Add(new UserDTO
                    {
                        Id = user.Id,
                        ProfileImageUrl = user.ProfileImageUrl,
                        FullName = user.FullName,
                        Email = user.Email,
                        Role = rolesByUserId.TryGetValue(user.Id, out var userRoles) && userRoles.Count > 0
                            ? string.Join(", ", userRoles)
                            : "None",
                        IsLocked = user.IsLocked,
                        HasEnrollments = user.Enrollments?.Any() ?? false,
                        HasCourses = user.CoursesCreated?.Any() ?? false,
                        CreatedAt = user.CreatedAt
                    });
                }

                _cache.Set(cacheKey, userDtos, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return userDtos;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب جميع المستخدمين مع أدوارهم");
                return new List<UserDTO>();
            }
        }

        /// <summary>
        /// Retrieves a deterministic SQL-paginated page of users with their roles
        /// </summary>
        public async Task<List<UserDTO>> GetUsersPageWithRolesAsync(
            int page,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            if (page < 1)
                throw new ArgumentOutOfRangeException(nameof(page), "Page must be >= 1.");

            var clampedPageSize = Math.Clamp(pageSize, 1, 100);
            var offsetLong = (long)(page - 1) * clampedPageSize;
            if (offsetLong > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(page), "Page offset overflow.");

            var skip = (int)offsetLong;
            var pageRows = await _userManager.Users
                .AsNoTracking()
                .OrderBy(u => u.Email ?? u.Id)
                .ThenBy(u => u.Id)
                .Skip(skip)
                .Take(clampedPageSize)
                .Select(u => new
                {
                    User = u,
                    HasEnrollments = u.Enrollments.Any(),
                    HasCourses = u.CoursesCreated.Any()
                })
                .ToListAsync(cancellationToken);

            Dictionary<string, List<string>>? batchedRoles = null;
            if (_userRoleQuery != null && pageRows.Count > 0)
            {
                var pageIds = pageRows.Select(r => r.User.Id).ToList();
                batchedRoles = await _userRoleQuery.GetRolesForUsersAsync(pageIds, cancellationToken);
            }

            var result = new List<UserDTO>(pageRows.Count);
            foreach (var row in pageRows)
            {
                var roles = batchedRoles != null
                    ? (batchedRoles.TryGetValue(row.User.Id, out var r) ? (IList<string>)r : Array.Empty<string>())
                    : await _userManager.GetRolesAsync(row.User);
                result.Add(new UserDTO
                {
                    Id = row.User.Id,
                    ProfileImageUrl = row.User.ProfileImageUrl,
                    FullName = row.User.FullName,
                    Email = row.User.Email,
                    Role = roles.Count > 0 ? string.Join(", ", roles) : "None",
                    IsLocked = row.User.IsLocked,
                    HasEnrollments = row.HasEnrollments,
                    HasCourses = row.HasCourses,
                    CreatedAt = row.User.CreatedAt
                });
            }

            return result;
        }

        /// <summary>
        /// Deletes a user by ID
        /// </summary>
        public async Task<ApiResponse<object>> DeleteUserAsync(string id)
        {
            try
            {
                var currentUserId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(currentUserId) && currentUserId == id)
                {
                    _logger.LogWarning("فشل حذف المستخدم: لا يمكن للمستخدم حذف نفسه [ID: {UserId}]", id);
                    return ApiResponse<object>.FailResponse("لا يمكنك حذف حسابك الشخصي.");
                }

                // Fetch user with necessary navigation properties
                var user = await _userManager.Users
                    .Include(u => u.CoursesCreated)
                    .Include(u => u.Enrollments)
                    .FirstOrDefaultAsync(u => u.Id == id);

                if (user == null)
                {
                    _logger.LogWarning("فشل حذف المستخدم: المستخدم غير موجود [ID: {UserId}]", id);
                    return ApiResponse<object>.FailResponse("المستخدم غير موجود.");
                }

                if (user.CoursesCreated != null && user.CoursesCreated.Any())
                {
                    _logger.LogWarning("فشل حذف المستخدم [ID: {UserId}] لأنه مرتبط بكورسات (مدرب).", id);
                    return ApiResponse<object>.FailResponse("لا يمكن حذف المستخدم لأنه مرتبط بكورسات كمدرب.");
                }

                if (user.Enrollments != null && user.Enrollments.Any())
                {
                    _logger.LogWarning("فشل حذف المستخدم [ID: {UserId}] لأنه مسجل في كورسات (طالب).", id);
                    return ApiResponse<object>.FailResponse("لا يمكن حذف المستخدم لأنه مسجل في كورسات بالفعل.");
                }

                var result = await _userManager.DeleteAsync(user);
                if (result.Succeeded)
                {
                    _cache.Remove("AllUsersWithRoles");
                    _logger.LogInformation("تم حذف المستخدم بنجاح [ID: {UserId}]", id);
                    return ApiResponse<object>.SuccessResponse(null, "تم حذف المستخدم بنجاح");
                }

                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                _logger.LogWarning("فشل حذف المستخدم [ID: {UserId}]. الأخطاء: {Errors}", id, errors);
                return ApiResponse<object>.FailResponse("فشل حذف المستخدم بسبب خطأ داخلي.");
            }
            catch (DbUpdateException dbEx)
            {
                _logger.LogError(dbEx, "فشل حذف المستخدم {UserId} بسبب وجود بيانات مرتبطة", id);
                return ApiResponse<object>.FailResponse("لا يمكن حذف هذا المستخدم لأنه مرتبط بكورسات أو بيانات أخرى.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ غير متوقع أثناء حذف المستخدم {UserId}", id);
                return ApiResponse<object>.FailResponse("حدث خطأ داخلي أثناء الحذف، برجاء المحاولة لاحقًا.");
            }
        }

        /// <summary>
        /// Deletes multiple users by their IDs
        /// </summary>
        public async Task<ApiResponse<object>> DeleteRangeUserAsync(List<string> userIds)
        {
            var failedUsers = new List<string>();
            try
            {
                var deletedUserNames = new List<string>();
                var currentUserId = await _currentUserService.GetUserIdAsync();

                foreach (var id in userIds)
                {
                    var user = await _userManager.Users
                        .Include(u => u.CoursesCreated)
                        .Include(u => u.Enrollments)
                        .FirstOrDefaultAsync(u => u.Id == id);

                    if (user == null)
                    {
                        failedUsers.Add($"المستخدم {id} غير موجود.");
                        continue;
                    }

                    if (!string.IsNullOrEmpty(currentUserId) && currentUserId == id)
                    {
                        failedUsers.Add($"لا يمكنك حذف حسابك الشخصي ({user.FullName}).");
                        continue;
                    }

                    if (user.CoursesCreated != null && user.CoursesCreated.Any())
                    {
                        failedUsers.Add($"لا يمكن حذف المستخدم \"{user.FullName}\" لأنه مرتبط بكورسات كمدرب.");
                        continue;
                    }

                    if (user.Enrollments != null && user.Enrollments.Any())
                    {
                        failedUsers.Add($"لا يمكن حذف المستخدم \"{user.FullName}\" لأنه مسجل في كورسات بالفعل.");
                        continue;
                    }

                    var result = await _userManager.DeleteAsync(user);
                    if (result.Succeeded)
                    {
                        deletedUserNames.Add(user.FullName);
                    }
                    else
                    {
                        failedUsers.Add($"فشل حذف المستخدم \"{user.FullName}\".");
                    }
                }

                if (deletedUserNames.Any())
                {
                    _cache.Remove("AllUsersWithRoles");
                }

                if (failedUsers.Any())
                {
                    var summary = $"تم حذف {deletedUserNames.Count} مستخدم، وفشل حذف {failedUsers.Count} مستخدم.";
                    if (deletedUserNames.Any())
                    {
                        // If some were deleted, treat it as success while explaining the details
                        return ApiResponse<object>.SuccessResponse(new { failed = failedUsers, deleted = deletedUserNames }, summary);
                    }
                    else
                    {
                        // If all failed, treat it as a failure
                        return ApiResponse<object>.FailResponse("فشل حذف جميع المستخدمين المحددين", failedUsers);
                    }
                }
                return ApiResponse<object>.SuccessResponse(null, "تم حذف جميع المستخدمين المحددين بنجاح");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء حذف مجموعة المستخدمين");
                return ApiResponse<object>.FailResponse("حدث خطأ غير متوقع أثناء الحذف.", new List<string> { ex.Message });
            }
        }

        /// <summary>
        /// Updates user information
        /// </summary>
        public async Task<ApiResponse<object>> UpdateUserAsync(UpdateUserDTO dto)
        {
            try
            {
                var existingUser = await _userManager.FindByIdAsync(dto.Id);
                if (existingUser == null)
                {
                    _logger.LogWarning("User not found for update: {UserId}", dto.Id);
                    return ApiResponse<object>.FailResponse("المستخدم غير موجود.");
                }

                if (!await _roleManager.RoleExistsAsync(dto.Role))
                {
                    _logger.LogWarning("Role does not exist: {Role}", dto.Role);
                    return ApiResponse<object>.FailResponse($"الدور {dto.Role} غير موجود.");
                }

                existingUser.FullName = dto.FullName;
                var updateResult = await _userManager.UpdateAsync(existingUser);
                if (!updateResult.Succeeded)
                {
                    var errors = updateResult.Errors.Select(e => e.Description).ToList();
                    _logger.LogError("Failed to update user: {Errors}", string.Join(", ", errors));
                    return ApiResponse<object>.FailResponse("فشل تحديث بيانات المستخدم", errors);
                }

                var currentRoles = await _userManager.GetRolesAsync(existingUser);
                if (currentRoles.Any() && !currentRoles.Contains(dto.Role))
                {
                    await _userManager.RemoveFromRolesAsync(existingUser, currentRoles);
                }
                if (!currentRoles.Contains(dto.Role))
                {
                    await _userManager.AddToRoleAsync(existingUser, dto.Role);
                }

                // Delete InstructorApplications when downgrading from Instructor/InstructorPending
                var instructorRoles = new[] { SD.Instructor, SD.InstructorPending };
                var newRoleIsInstructor = instructorRoles.Contains(dto.Role);
                var wasInstructor = currentRoles.Any(r => instructorRoles.Contains(r));
                if (wasInstructor && !newRoleIsInstructor)
                {
                    _logger.LogInformation("User {UserId} downgraded from instructor role, deleting applications", dto.Id);
                    var applications = await _instructorApplicationRepository.GetAllAsync(
                        a => a.UserId == dto.Id,
                        cancellationToken: System.Threading.CancellationToken.None);
                    if (applications != null && applications.Count > 0)
                    {
                        await _instructorApplicationRepository.DeleteRangeAsync(applications);
                        _logger.LogInformation("Deleted {Count} instructor applications for user {UserId}", applications.Count, dto.Id);
                    }
                }

                _cache.Remove("AllUsersWithRoles");
                _cache.Remove($"UserById:{dto.Id}");

                return ApiResponse<object>.SuccessResponse(null, "تم تحديث المستخدم بنجاح");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء تحديث المستخدم: {UserId}", dto.Id);
                return ApiResponse<object>.FailResponse("حدث خطأ أثناء تحديث المستخدم", new List<string> { ex.Message });
            }
        }

        /// <summary>
        /// Retrieves user information by ID
        /// </summary>
        public async Task<UserInfoDTO?> GetUserByIdAsync(string id)
        {
            try
            {
                var cacheKey = $"UserById:{id}";
                if (_cache.TryGetValue(cacheKey, out UserInfoDTO cachedUser))
                {
                    return cachedUser;
                }

                var user = await _userManager.FindByIdAsync(id);
                if (user == null) return null;

                var roles = await _userManager.GetRolesAsync(user);
                var userInfo = new UserInfoDTO
                {
                    Id = user.Id,
                    FullName = user.FullName,
                    Email = user.Email,
                    PhoneNumber = user.PhoneNumber,
                    About = user.About,
                    ProfileImageUrl = user.ProfileImageUrl,
                    Role = roles.Count > 0 ? string.Join(", ", roles) : "None",
                    IsLocked = await _userManager.IsLockedOutAsync(user),
                    CreatedAt = user.CreatedAt,
                    PreferredLanguage = user.PreferredLanguage
                };

                _cache.Set(cacheKey, userInfo, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return userInfo;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب بيانات المستخدم: {UserId}", id);
                return null;
            }
        }

        #endregion

        #region Role-based User Retrieval

        /// <summary>
        /// Retrieves all instructors
        /// </summary>
        public async Task<List<UserDTO>> GetInstructorsAsync()
        {
            try
            {
                const string cacheKey = "AllInstructors";
                if (_cache.TryGetValue(cacheKey, out List<UserDTO> cachedInstructors))
                {
                    return cachedInstructors;
                }

                var usersInRole = await _userManager.GetUsersInRoleAsync(SD.Instructor);
                var instructorList = usersInRole.Select(user => new UserDTO
                {
                    Id = user.Id,
                    FullName = user.FullName,
                    ProfileImageUrl = user.ProfileImageUrl,
                    Email = user.Email,
                    Role = SD.Instructor,
                    IsLocked = user.IsLocked,
                    HasEnrollments = user.Enrollments?.Any() ?? false,
                    HasCourses = user.CoursesCreated?.Any() ?? false,
                    CreatedAt = user.CreatedAt
                }).ToList();

                _cache.Set(cacheKey, instructorList, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return instructorList;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب المدربين");
                return new List<UserDTO>();
            }
        }

        /// <summary>
        /// Retrieves all administrators
        /// </summary>
        public async Task<List<UserDTO>> GetAdminsAsync()
        {
            try
            {
                const string cacheKey = "AllAdmins";
                if (_cache.TryGetValue(cacheKey, out List<UserDTO> cachedAdmins))
                {
                    return cachedAdmins;
                }

                var usersInRole = await _userManager.GetUsersInRoleAsync(SD.Admin);
                var adminList = usersInRole.Select(user => new UserDTO
                {
                    Id = user.Id,
                    FullName = user.FullName,
                    ProfileImageUrl = user.ProfileImageUrl,
                    Email = user.Email,
                    Role = SD.Admin,
                    IsLocked = user.IsLocked,
                    HasEnrollments = user.Enrollments?.Any() ?? false,
                    HasCourses = user.CoursesCreated?.Any() ?? false,
                    CreatedAt = user.CreatedAt
                }).ToList();

                _cache.Set(cacheKey, adminList, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return adminList;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب المشرفين");
                return new List<UserDTO>();
            }
        }

        /// <summary>
        /// Retrieves an instructor with their courses
        /// </summary>
        public async Task<ApplicationUser?> GetInstructorWithCoursesAsync(string id)
        {
            try
            {
                var cacheKey = $"InstructorWithCourses:{id}";
                if (_cache.TryGetValue(cacheKey, out ApplicationUser cachedInstructor))
                {
                    return cachedInstructor;
                }

                var instructor = await _userManager.Users
                    .Include(u => u.CoursesCreated)
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == id);

                if (instructor == null) return null;

                var roles = await _userManager.GetRolesAsync(instructor);
                if (!roles.Contains(SD.Instructor)) return null;

                _cache.Set(cacheKey, instructor, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return instructor;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب المدرب مع دوراته: {UserId}", id);
                return null;
            }
        }

        /// <summary>
        /// Retrieves all instructors with their courses
        /// </summary>
        public async Task<List<ApplicationUser>> GetAllInstructorsWithCoursesAsync()
        {
            try
            {
                const string cacheKey = "AllInstructorsWithCourses";
                if (_cache.TryGetValue(cacheKey, out List<ApplicationUser> cachedInstructors))
                {
                    return cachedInstructors;
                }

                var usersInRole = await _userManager.GetUsersInRoleAsync(SD.Instructor);
                var userIds = usersInRole.Select(u => u.Id).ToList();

                var instructorsWithCourses = await _userManager.Users
                    .Where(u => userIds.Contains(u.Id))
                    .Include(u => u.CoursesCreated)
                    .AsNoTracking()
                    .ToListAsync();

                _cache.Set(cacheKey, instructorsWithCourses, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5), Size = 1 });
                return instructorsWithCourses;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء جلب جميع المدربين مع دوراتهم");
                return new List<ApplicationUser>();
            }
        }

        #endregion

        #region Account Locking/Unlocking

        /// <summary>
        /// Locks user accounts for a specified duration
        /// </summary>
        public async Task<ApiResponse<object>> LockUsersAsync(List<string> userIds, int minutes)
        {
            var lockedUsers = new List<UserDTO>();
            try
            {
                var currentUserId = await _currentUserService.GetUserIdAsync();

                foreach (var userId in userIds)
                {
                    if (userId == currentUserId) continue;

                    var user = await _userManager.FindByIdAsync(userId);
                    if (user != null)
                    {
                        var lockoutDate = DateTimeOffset.UtcNow.AddMinutes(minutes);
                        await _userManager.SetLockoutEnabledAsync(user, true);
                        await _userManager.SetLockoutEndDateAsync(user, lockoutDate);
                        bool isLocked = await _userManager.IsLockedOutAsync(user);

                        // Send lockout email
                        try
                        {
                            var emailBody = _emailTemplateService.GenerateAccountLockoutEmail(user, lockoutDate, user.PreferredLanguage ?? "en");
                            await _emailSender.SendEmailAsync(user.Email, _emailTemplateService.GetLocalizedText("EmailSubjectAdminLocked", user.PreferredLanguage ?? "en"), emailBody);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to send admin lockout email to {Email}", user.Email);
                        }

                        lockedUsers.Add(new UserDTO
                        {
                            Id = user.Id,
                            FullName = user.FullName,
                            Email = user.Email,
                            IsLocked = isLocked
                        });
                    }
                }

                if (lockedUsers.Any())
                {
                    _cache.Remove("AllUsersWithRoles");
                }
                return ApiResponse<object>.SuccessResponse(lockedUsers, "تم قفل الحسابات المحددة");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء قفل حسابات المستخدمين");
                return ApiResponse<object>.FailResponse("حدث خطأ أثناء قفل الحسابات", new List<string> { ex.Message });
            }
        }

        /// <summary>
        /// Unlocks user accounts
        /// </summary>
        public async Task<ApiResponse<object>> UnlockUsersAsync(List<string> userIds)
        {
            var unlockedUsers = new List<UserDTO>();
            try
            {
                foreach (var userId in userIds)
                {
                    var user = await _userManager.FindByIdAsync(userId);
                    if (user != null)
                    {
                        await _userManager.SetLockoutEndDateAsync(user, null);
                        await _userManager.SetLockoutEnabledAsync(user, false);
                        bool isLocked = await _userManager.IsLockedOutAsync(user);

                        // Send unlock email
                        try
                        {
                            var emailBody = _emailTemplateService.GenerateAccountUnlockEmail(user, user.PreferredLanguage ?? "en");
                            await _emailSender.SendEmailAsync(user.Email, _emailTemplateService.GetLocalizedText("EmailSubjectAdminUnlocked", user.PreferredLanguage ?? "en"), emailBody);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to send admin unlock email to {Email}", user.Email);
                        }

                        unlockedUsers.Add(new UserDTO
                        {
                            Id = user.Id,
                            FullName = user.FullName,
                            Email = user.Email,
                            IsLocked = isLocked
                        });
                    }
                }

                if (unlockedUsers.Any())
                {
                    _cache.Remove("AllUsersWithRoles");
                }
                return ApiResponse<object>.SuccessResponse(unlockedUsers, "تم فك القفل عن الحسابات المحددة");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء فتح قفل حسابات المستخدمين");
                return ApiResponse<object>.FailResponse("حدث خطأ أثناء فك القفل", new List<string> { ex.Message });
            }
        }

        #endregion

        #region Helper Methods

        /// <summary>
        /// Creates a new user with the specified password
        /// </summary>
        private async Task<IdentityResult> CreateUserAsync(ApplicationUser user, string password)
        {
            try
            {
                var rolesToCreate = new[] { SD.Admin, SD.Instructor, SD.Student, SD.Support, SD.Moderator };
                foreach (var role in rolesToCreate)
                {
                    if (!await _roleManager.RoleExistsAsync(role))
                    {
                        await _roleManager.CreateAsync(new ApplicationRole { Name = role });
                    }
                }

                user.CreatedAt = DateTime.UtcNow;
                var result = await _userManager.CreateAsync(user, password);
                if (!result.Succeeded) return result;

                await _userManager.AddToRoleAsync(user, SD.Student);
                return IdentityResult.Success;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء إنشاء المستخدم: {Email}", user.Email);
                return IdentityResult.Failed(new IdentityError
                {
                    Description = "حدث خطأ غير متوقع أثناء إنشاء المستخدم"
                });
            }
        }

        /// <summary>
        /// Checks if an email address already exists in the system
        /// </summary>
        private async Task<bool> IsEmailExistsAsync(string email)
        {
            try
            {
                var emailUser = await _userManager.FindByEmailAsync(email);
                return emailUser != null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء التحقق من وجود البريد الإلكتروني: {Email}", email);
                return false;
            }
        }

        /// <summary>
        /// Checks if a full name already exists in the system
        /// </summary>
        private async Task<bool> IsFullNameExistsAsync(string fullName)
        {
            try
            {
                var user = await _userManager.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.FullName == fullName);
                return user != null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "حدث خطأ أثناء التحقق من وجود الاسم: {FullName}", fullName);
                return false;
            }
        }

        /// <summary>
        /// Generates a cryptographically secure 6-digit verification code.
        /// </summary>
        private static string GenerateRandomCode() =>
            RandomNumberGenerator.GetInt32(100000, 1000000).ToString(CultureInfo.InvariantCulture);

        private static string NormalizeEmail(string? email) =>
            string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();

        private (bool Allowed, string? ArabicMessage, string? EnglishMessage) TryReserveOtpSend(string purpose, string normalizedEmail) =>
            _otpSecurityStore.TryReserveOtpSend(purpose, normalizedEmail);

        private void StoreOtpEntry(string purpose, string normalizedEmail, string code, string? userId) =>
            _otpSecurityStore.StoreOtp(purpose, normalizedEmail, code, userId);

        private Task<(bool Success, string? ArabicMessage, string? EnglishMessage)> VerifyAndConsumeOtpAsync(
            string purpose,
            string normalizedEmail,
            string code,
            string? expectedUserId) =>
            _otpSecurityStore.VerifyAndConsumeOtpAsync(purpose, normalizedEmail, code, expectedUserId);

        /// <summary>
        /// Updates the preferred language for a user
        /// </summary>
        public async Task<ApiResponse<object>> UpdatePreferredLanguageAsync(string userId, string language)
        {
            try
            {
                var user = await _userManager.FindByIdAsync(userId);
                if (user == null)
                {
                    return ApiResponse<object>.FailResponse("User not found");
                }

                var supportedCultures = new[] { "ar", "en", "zh", "nl", "fr", "de", "hi", "id", "it", "ja", "ko", "ms", "pt", "ru", "es", "vi", "tr", "uk", "ur", "pl" };
                if (!supportedCultures.Contains(language))
                {
                    return ApiResponse<object>.FailResponse("Unsupported language", new List<string> { $"Language '{language}' is not supported" });
                }

                user.PreferredLanguage = language;
                var result = await _userManager.UpdateAsync(user);

                if (!result.Succeeded)
                {
                    return ApiResponse<object>.FailResponse("Failed to update language", result.Errors.Select(e => e.Description).ToList());
                }

                return ApiResponse<object>.SuccessResponse(new { preferredLanguage = language }, "Language updated successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating preferred language for user {UserId}", userId);
                return ApiResponse<object>.FailResponse("An error occurred while updating language preference", new List<string> { ex.Message });
            }
        }

        #endregion
    }
}