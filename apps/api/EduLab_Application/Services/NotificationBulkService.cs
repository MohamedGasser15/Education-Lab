using EduLab_Application.DTOs.Notification;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Focused service for Admin and Instructor bulk notification targeting, validation, and multi-channel dispatch.
    /// Extracted from NotificationService to separate bulk campaign orchestration from per-user notification lifecycle.
    /// </summary>
    public class NotificationBulkService : INotificationBulkService
    {
        private readonly IStudentRepository _studentRepository;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEmailSender _emailSender;
        private readonly IEmailTemplateService _emailTemplateService;
        private readonly ILogger _logger;
        private readonly Func<CreateNotificationDto, CancellationToken, Task<NotificationDto>> _createNotificationAsync;

        public NotificationBulkService(
            IStudentRepository studentRepository,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IEmailTemplateService emailTemplateService,
            INotificationRepository notificationRepository,
            ILogger<NotificationBulkService> logger)
            : this(
                studentRepository,
                userManager,
                emailSender,
                emailTemplateService,
                logger,
                async (dto, ct) =>
                {
                    var entity = new Notification
                    {
                        Title = dto.Title,
                        Message = dto.Message,
                        Type = (NotificationType)dto.Type,
                        UserId = dto.UserId,
                        RelatedEntityId = dto.RelatedEntityId,
                        RelatedEntityType = dto.RelatedEntityType,
                        Status = NotificationStatus.Unread,
                        CreatedAt = DateTime.UtcNow
                    };
                    await notificationRepository.CreateAsync(entity, ct);
                    return new NotificationDto { Id = entity.Id, Title = entity.Title, Message = entity.Message };
                })
        {
        }

        internal NotificationBulkService(
            IStudentRepository studentRepository,
            UserManager<ApplicationUser> userManager,
            IEmailSender emailSender,
            IEmailTemplateService emailTemplateService,
            ILogger logger,
            Func<CreateNotificationDto, CancellationToken, Task<NotificationDto>> createNotificationAsync)
        {
            _studentRepository = studentRepository;
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _emailTemplateService = emailTemplateService ?? throw new ArgumentNullException(nameof(emailTemplateService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _createNotificationAsync = createNotificationAsync ?? throw new ArgumentNullException(nameof(createNotificationAsync));
        }

        public async Task<BulkNotificationResultDto> SendBulkNotificationAsync(AdminNotificationRequestDto request)
        {
            const string operationName = nameof(SendBulkNotificationAsync);
            using var activity = Activity.Current?.Source.StartActivity(operationName);

            var result = new BulkNotificationResultDto();
            var errors = new List<string>();

            try
            {
                _logger.LogInformation("Starting bulk notification for target: {Target}", request.Target);

                if (string.IsNullOrWhiteSpace(request.Title))
                    errors.Add("عنوان الإشعار مطلوب");
                if (string.IsNullOrWhiteSpace(request.Message))
                    errors.Add("محتوى الإشعار مطلوب");

                if (errors.Any())
                {
                    result.Errors = errors;
                    return result;
                }

                var userIds = await GetUsersByTargetAsync(request.Target);
                result.TotalUsers = userIds.Count;

                if (result.TotalUsers == 0)
                {
                    errors.Add("لم يتم العثور على مستخدمين مستهدفين");
                    result.Errors = errors;
                    return result;
                }

                if (request.SendNotification && userIds.Any())
                {
                    var notificationResults = await SendBatchNotificationsAsync(
                        userIds,
                        request.Title.Trim(),
                        request.Message.Trim(),
                        (NotificationTypeDto)request.Type,
                        "AdminNotification",
                        null,
                        errors);
                    result.NotificationsSent = notificationResults.SuccessCount;
                    result.FailedNotifications = notificationResults.FailedCount;
                }

                if (request.SendEmail && userIds.Any())
                {
                    var emailResults = await SendEmailsToUsersAsync(userIds, request, errors);
                    result.EmailsSent = emailResults.SuccessCount;
                    result.FailedEmails = emailResults.FailedCount;
                }

                result.Errors = errors;
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in bulk notification process");
                errors.Add($"خطأ في عملية الإرسال: {ex.Message}");
                result.Errors = errors;
                return result;
            }
        }

        public async Task<List<string>> GetUsersByTargetAsync(NotificationTargetDto target)
        {
            const string operationName = nameof(GetUsersByTargetAsync);
            using var activity = Activity.Current?.Source.StartActivity(operationName);

            try
            {
                _logger.LogInformation("Getting users for target: {Target}", target);

                return target switch
                {
                    NotificationTargetDto.StudentsOnly => (await _userManager.GetUsersInRoleAsync("Student")).Select(u => u.Id).ToList(),
                    NotificationTargetDto.InstructorsOnly => (await _userManager.GetUsersInRoleAsync("Instructor")).Select(u => u.Id).ToList(),
                    _ => await _userManager.Users.AsNoTracking().Select(u => u.Id).ToListAsync()
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting users by target {Target}", target);
                return new List<string>();
            }
        }

        public async Task<BulkNotificationResultDto> SendInstructorNotificationAsync(InstructorNotificationRequestDto request, string instructorId)
        {
            const string operationName = nameof(SendInstructorNotificationAsync);
            using var activity = Activity.Current?.Source.StartActivity(operationName);

            var result = new BulkNotificationResultDto();
            var errors = new List<string>();

            try
            {
                _logger.LogInformation("Starting instructor notification for instructor: {InstructorId}", instructorId);

                if (string.IsNullOrWhiteSpace(request.Title))
                    errors.Add("عنوان الإشعار مطلوب");
                if (string.IsNullOrWhiteSpace(request.Message))
                    errors.Add("محتوى الإشعار مطلوب");

                if (errors.Any())
                {
                    result.Errors = errors;
                    return result;
                }

                if (request.StudentIds != null && request.StudentIds.Any())
                {
                    var isValid = await _studentRepository.ValidateStudentsBelongToInstructorAsync(instructorId, request.StudentIds);
                    if (!isValid)
                    {
                        errors.Add("بعض الطلاب المحددين لا ينتمون لدوراتك");
                        result.Errors = errors;
                        return result;
                    }
                }

                var studentIds = request.StudentIds != null && request.StudentIds.Any()
                    ? request.StudentIds
                    : (await _studentRepository.GetStudentsByInstructorAsync(instructorId)).Select(s => s.Id).ToList();

                result.TotalUsers = studentIds.Count;
                if (result.TotalUsers == 0)
                {
                    errors.Add("لم يتم العثور على طلاب مستهدفين");
                    result.Errors = errors;
                    return result;
                }

                if (request.SendNotification && studentIds.Any())
                {
                    var notificationResults = await SendBatchNotificationsAsync(
                        studentIds,
                        request.Title.Trim(),
                        request.Message.Trim(),
                        request.Type,
                        "InstructorNotification",
                        instructorId,
                        errors);
                    result.NotificationsSent = notificationResults.SuccessCount;
                    result.FailedNotifications = notificationResults.FailedCount;
                }

                if (request.SendEmail && studentIds.Any())
                {
                    var emailResults = await SendEmailsToStudentsAsync(studentIds, request, instructorId, errors);
                    result.EmailsSent = emailResults.SuccessCount;
                    result.FailedEmails = emailResults.FailedCount;
                }

                result.Errors = errors;
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in instructor notification process for instructor {InstructorId}", instructorId);
                errors.Add($"خطأ في عملية الإرسال: {ex.Message}");
                result.Errors = errors;
                return result;
            }
        }

        public async Task<List<StudentNotificationDto>> GetInstructorStudentsForNotificationAsync(
            string instructorId,
            List<string>? selectedStudentIds = null)
        {
            try
            {
                var students = await _studentRepository.GetStudentsForNotificationAsync(instructorId);
                return students.Select(s => new StudentNotificationDto
                {
                    StudentId = s.Id,
                    FullName = s.FullName,
                    Email = s.Email,
                    ProfileImageUrl = s.ProfileImageUrl,
                    IsSelected = selectedStudentIds != null && selectedStudentIds.Contains(s.Id)
                }).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting students for notification for instructor: {InstructorId}", instructorId);
                throw;
            }
        }

        public async Task<InstructorNotificationSummaryDto> GetInstructorNotificationSummaryAsync(
            string instructorId,
            List<string>? selectedStudentIds = null)
        {
            try
            {
                var totalStudents = await _studentRepository.GetTotalStudentsByInstructorAsync(instructorId);
                return new InstructorNotificationSummaryDto
                {
                    TotalStudents = totalStudents,
                    SelectedStudents = selectedStudentIds?.Count ?? 0,
                    SendToAll = selectedStudentIds == null || !selectedStudentIds.Any()
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting notification summary for instructor: {InstructorId}", instructorId);
                throw;
            }
        }

        private async Task<(int SuccessCount, int FailedCount)> SendBatchNotificationsAsync(
            List<string> userIds,
            string title,
            string message,
            NotificationTypeDto type,
            string relatedEntityType,
            string? relatedEntityId,
            List<string> errors)
        {
            int successCount = 0;
            int failedCount = 0;

            foreach (var userId in userIds)
            {
                try
                {
                    await _createNotificationAsync(new CreateNotificationDto
                    {
                        Title = title,
                        Message = message,
                        Type = type,
                        UserId = userId,
                        RelatedEntityType = relatedEntityType,
                        RelatedEntityId = relatedEntityId
                    }, CancellationToken.None);
                    successCount++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send notification to user {UserId}", userId);
                    errors.Add($"فشل إرسال إشعار للمستخدم {userId}: {ex.Message}");
                    failedCount++;
                }
            }

            return (successCount, failedCount);
        }

        private async Task<(int SuccessCount, int FailedCount)> SendEmailsToStudentsAsync(
            List<string> studentIds, InstructorNotificationRequestDto request, string instructorId, List<string> errors)
        {
            int successCount = 0;
            int failedCount = 0;

            var users = await _userManager.Users
                .Where(u => studentIds.Contains(u.Id) && !string.IsNullOrEmpty(u.Email))
                .ToListAsync();
            var instructor = await _userManager.FindByIdAsync(instructorId);

            foreach (var user in users)
            {
                try
                {
                    var emailContent = _emailTemplateService.GenerateInstructorNotificationEmail(user, request, instructor, user.PreferredLanguage ?? "en");
                    await _emailSender.SendEmailAsync(user.Email!, request.Title.Trim(), emailContent);
                    successCount++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send email to student {Email}", user.Email);
                    errors.Add($"فشل إرسال بريد إلكتروني لـ {user.Email}: {ex.Message}");
                    failedCount++;
                }
            }

            return (successCount, failedCount);
        }

        private async Task<(int SuccessCount, int FailedCount)> SendEmailsToUsersAsync(
            List<string> userIds, AdminNotificationRequestDto request, List<string> errors)
        {
            int successCount = 0;
            int failedCount = 0;

            var users = await _userManager.Users
                .Where(u => userIds.Contains(u.Id) && !string.IsNullOrEmpty(u.Email))
                .ToListAsync();

            foreach (var user in users)
            {
                try
                {
                    var emailContent = _emailTemplateService.GenerateAdminNotificationEmail(user, request, user.PreferredLanguage ?? "en");
                    await _emailSender.SendEmailAsync(user.Email!, request.Title.Trim(), emailContent);
                    successCount++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send email to user {Email}", user.Email);
                    errors.Add($"فشل إرسال بريد إلكتروني لـ {user.Email}: {ex.Message}");
                    failedCount++;
                }
            }

            return (successCount, failedCount);
        }
    }
}
