using EduLab_Application.Common;
using EduLab_Application.DTOs.Certificates;
using EduLab_Application.DTOs.Notification;
using EduLab_Application.Resources;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Service implementation for managing course completion certificate eligibility and persistence.
    /// Native rendering is delegated to <see cref="ICertificateRenderer"/> in Infrastructure.
    /// </summary>
    public class CertificateService : ICertificateService
    {
        private readonly ICourseCertificateRepository _certificateRepository;
        private readonly IEnrollmentRepository _enrollmentRepository;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ICertificateRenderer _certificateRenderer;
        private readonly IEmailSender _emailSender;
        private readonly IEmailTemplateService _emailTemplateService;
        private readonly INotificationService _notificationService;
        private readonly ILinkBuilderService _linkBuilderService;
        private readonly IStringLocalizer<SharedResources> _localizer;
        private readonly ILogger<CertificateService> _logger;

        public CertificateService(
            ICourseCertificateRepository certificateRepository,
            IEnrollmentRepository enrollmentRepository,
            UserManager<ApplicationUser> userManager,
            ICertificateRenderer certificateRenderer,
            IEmailSender emailSender,
            IEmailTemplateService emailTemplateService,
            INotificationService notificationService,
            ILinkBuilderService linkBuilderService,
            IStringLocalizer<SharedResources> localizer,
            ILogger<CertificateService> logger)
        {
            _certificateRepository = certificateRepository;
            _enrollmentRepository = enrollmentRepository;
            _userManager = userManager;
            _certificateRenderer = certificateRenderer;
            _emailSender = emailSender;
            _emailTemplateService = emailTemplateService;
            _notificationService = notificationService;
            _linkBuilderService = linkBuilderService;
            _localizer = localizer;
            _logger = logger;
        }

        public async Task<CertificateDto> GetByEnrollmentAsync(int enrollmentId, CancellationToken cancellationToken = default)
        {
            var certificate = await _certificateRepository.GetByEnrollmentIdAsync(enrollmentId, cancellationToken);
            return certificate == null ? null! : MapToDto(certificate);
        }

        public async Task<CertificateDto> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
        {
            var certificate = await _certificateRepository.GetByCodeAsync(code, cancellationToken);
            return certificate == null ? null! : MapToDto(certificate);
        }

        public async Task<List<CertificateDto>> GetMyCertificatesAsync(string userId, CancellationToken cancellationToken = default)
        {
            var certificates = await _certificateRepository.GetByUserIdAsync(userId, cancellationToken);
            var result = new List<CertificateDto>(certificates.Count());
            foreach (var cert in certificates)
            {
                result.Add(MapToDto(cert));
            }
            return result;
        }

        public string GetCertificateFilePath(string code)
        {
            return _certificateRenderer.GetCertificateFilePath(code);
        }

        public async Task<CertificateDto> GenerateCertificateAsync(int enrollmentId, CancellationToken cancellationToken = default)
        {
            var existing = await _certificateRepository.GetByEnrollmentIdAsync(enrollmentId, cancellationToken);
            if (existing != null)
            {
                _logger.LogInformation("Certificate already exists for enrollment {EnrollmentId}, skipping generation", enrollmentId);
                return MapToDto(existing);
            }

            var enrollment = await _enrollmentRepository.GetEnrollmentByIdAsync(enrollmentId, cancellationToken);
            if (enrollment?.Course == null)
            {
                _logger.LogWarning("Enrollment {EnrollmentId} or its course not found, certificate not generated", enrollmentId);
                return null!;
            }

            var user = enrollment.User ?? await _userManager.FindByIdAsync(enrollment.UserId);
            if (user == null)
            {
                _logger.LogWarning("User not found for enrollment {EnrollmentId}, certificate not generated", enrollmentId);
                return null!;
            }

            var code = GenerateCertificateCode();
            var verifyUrl = _linkBuilderService.GenerateCertificateVerifyLink(code);
            var language = user.PreferredLanguage ?? "en";

            try
            {
                var relativePdfPath = await _certificateRenderer.RenderCertificatePngAsync(
                    code,
                    user.FullName,
                    enrollment.Course.Title,
                    DateTime.UtcNow,
                    verifyUrl,
                    language,
                    enrollment.Course.Instructor?.FullName,
                    cancellationToken);

                var certificate = new CourseCertificate
                {
                    EnrollmentId = enrollmentId,
                    CertificateCode = code,
                    PdfPath = relativePdfPath,
                    IssuedDate = DateTime.UtcNow
                };

                var created = await _certificateRepository.CreateAsync(certificate, cancellationToken);

                await NotifyStudentAsync(user, enrollment.Course.Title, code, language);

                _logger.LogInformation("Certificate {Code} generated for enrollment {EnrollmentId}", code, enrollmentId);
                return MapToDto(created);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to generate certificate for enrollment {EnrollmentId}", enrollmentId);
                throw;
            }
        }

        private async Task NotifyStudentAsync(ApplicationUser user, string courseTitle, string certificateCode, string language)
        {
            var userLang = string.IsNullOrWhiteSpace(language)
                ? (string.IsNullOrWhiteSpace(user.PreferredLanguage) ? "en" : user.PreferredLanguage.ToLower())
                : language.ToLower();
            var certTitle = _emailTemplateService.GetLocalizedText(NotificationMessages.CertificateEarned_Title, userLang);
            var certMsg = _emailTemplateService.GetFormattedText(NotificationMessages.CertificateEarned_Msg, userLang, courseTitle);

            try
            {
                await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                {
                    Title = certTitle,
                    Message = certMsg,
                    TitleKey = NotificationMessages.CertificateEarned_Title,
                    MessageKey = NotificationMessages.CertificateEarned_Msg,
                    Parameters = System.Text.Json.JsonSerializer.Serialize(new { courseTitle, certificateCode }),
                    Type = NotificationTypeDto.Course,
                    UserId = user.Id,
                    RelatedEntityId = certificateCode,
                    RelatedEntityType = "Certificate"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create certificate notification for user {UserId}", user.Id);
            }

            if (!string.IsNullOrEmpty(user.Email))
            {
                try
                {
                    var body = _emailTemplateService.GenerateCertificateEmail(
                        user, courseTitle, certificateCode,
                        _linkBuilderService.GenerateCertificateVerifyLink(certificateCode), language);
                    await _emailSender.SendEmailWithAttachmentAsync(
                        user.Email,
                        _emailTemplateService.GetLocalizedText("EmailCertificateSubject", language),
                        body,
                        GetCertificateFilePath(certificateCode),
                        $"Certificate_{certificateCode}.png");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to send certificate email for user {UserId}", user.Id);
                }
            }
        }

        private static string GenerateCertificateCode()
        {
            return $"EL-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}"[..^16].ToUpperInvariant();
        }

        private CertificateDto MapToDto(CourseCertificate certificate)
        {
            return new CertificateDto
            {
                Id = certificate.Id,
                EnrollmentId = certificate.EnrollmentId,
                CertificateCode = certificate.CertificateCode,
                PdfPath = certificate.PdfPath,
                IssuedDate = certificate.IssuedDate,
                StudentName = certificate.Enrollment?.User?.FullName,
                CourseTitle = certificate.Enrollment?.Course?.Title,
                VerifyUrl = _linkBuilderService.GenerateCertificateVerifyLink(certificate.CertificateCode)
            };
        }
    }
}
