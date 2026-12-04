using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Common;
using EduLab_Domain.Entities;
using EduLab_Application.DTOs.InstructorApplication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System;
using System.ComponentModel;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EduLab_Application.Common.Constants;
using EduLab_API.Models;

namespace EduLab_API.Controllers.Admin
{
    /// <summary>
    /// API controller for managing instructor applications (Admin)
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Policy = "ViewInstructorApplications")]
    [Produces("application/json")]
    public class InstructorApplicationsController : ControllerBase
    {
        private readonly IInstructorApplicationService _instructorApplicationService;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ICurrentUserService _currentUserService;
        private readonly IHistoryService _historyService;
        private readonly ILogger<InstructorApplicationsController> _logger;

        /// <summary>
        /// Initializes a new instance of the InstructorApplicationsController class
        /// </summary>
        /// <param name="instructorApplicationService">Instructor application service</param>
        /// <param name="httpContextAccessor">HTTP context accessor</param>
        /// <param name="userManager">User manager</param>
        /// <param name="logger">Logger instance</param>
        public InstructorApplicationsController(
            IInstructorApplicationService instructorApplicationService,
            IHttpContextAccessor httpContextAccessor,
            UserManager<ApplicationUser> userManager,
            ICurrentUserService currentUserService,
            IHistoryService historyService,
            ILogger<InstructorApplicationsController> logger)
        {
            _instructorApplicationService = instructorApplicationService;
            _httpContextAccessor = httpContextAccessor;
            _userManager = userManager;
            _currentUserService = currentUserService;
            _historyService = historyService;
            _logger = logger;
        }

        #region GET Operations

        /// <summary>
        /// Gets all instructor applications
        /// </summary>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of all applications</returns>
        /// <response code="200">Returns the list of applications</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpGet]
        [ProducesResponseType(typeof(List<AdminInstructorApplicationDto>), 200)]
        [ProducesResponseType(500)]
        public async Task<IActionResult> GetAllApplications(CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting all instructor applications");
                var apps = await _instructorApplicationService.GetAllApplicationsForAdmin(cancellationToken);

                var userId = await _currentUserService.GetUserIdAsync();
                if (!string.IsNullOrEmpty(userId))
                    await _historyService.LogOperationAsync(userId, "قام المستخدم بعرض جميع طلبات الانضمام كمدرب.", OperationType.View, HistoryMessages.ApplicationsViewed, null, CancellationToken.None);

                return Ok(apps);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation cancelled while getting all applications");
                return StatusCode(499, "Request cancelled"); // Client closed request
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while getting all applications");
                return StatusCode(500, "حدث خطأ أثناء جلب الطلبات");
            }
        }

        /// <summary>
        /// Gets application details by ID
        /// </summary>
        /// <param name="id">Application identifier</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Application details</returns>
        /// <response code="200">Returns the application details</response>
        /// <response code="404">If the application is not found</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpGet("{id}")]
        [ProducesResponseType(typeof(AdminInstructorApplicationDto), 200)]
        [ProducesResponseType(404)]
        [ProducesResponseType(500)]
        public async Task<IActionResult> GetApplicationDetails(string id, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting application details for {ApplicationId}", id);

                var allApps = await _instructorApplicationService.GetAllApplicationsForAdmin(cancellationToken);
                var app = allApps.FirstOrDefault(a => a.Id == id);

                if (app == null)
                {
                    _logger.LogWarning("Application {ApplicationId} not found", id);
                    return NotFound("الطلب غير موجود");
                }

                return Ok(app);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation cancelled while getting application details for {ApplicationId}", id);
                return StatusCode(499, "Request cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while getting application details for {ApplicationId}", id);
                return StatusCode(500, "حدث خطأ أثناء جلب تفاصيل الطلب");
            }
        }

        #endregion

        #region PUT Operations

        /// <summary>
        /// Approves an instructor application
        /// </summary>
        /// <param name="id">Application identifier</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Operation result</returns>
        /// <response code="200">If the application was approved successfully</response>
        /// <response code="400">If the application could not be approved</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpPut("{id}/approve")]
        [Authorize(Policy = "HandleInstructorApplications")]
        [ProducesResponseType(200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(500)]
        public async Task<IActionResult> ApproveApplication(string id, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Approving application {ApplicationId}", id);

                var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

                var result = await _instructorApplicationService.ApproveApplication(
                    id, currentUserId ?? "System", cancellationToken);

                if (!result.Success)
                {
                    _logger.LogWarning("Failed to approve application {ApplicationId}: {Message}", id, result.Message);
                    return BadRequest(result.Message);
                }

                var apps = await _instructorApplicationService.GetAllApplicationsForAdmin(cancellationToken);
                var app = apps.FirstOrDefault(a => a.Id == id);
                if (!string.IsNullOrEmpty(currentUserId) && app != null)
                    await _historyService.LogOperationAsync(currentUserId, $"قام المستخدم بالموافقة على طلب الانضمام كمدرب للعضو \"{app.FullName}\".", OperationType.Approve, HistoryMessages.InstructorApproved,
                        JsonSerializer.Serialize(new { fullName = app.FullName }), CancellationToken.None);

                return Ok(result.Message);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation cancelled while approving application {ApplicationId}", id);
                return StatusCode(499, "Request cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while approving application {ApplicationId}", id);
                return StatusCode(500, "حدث خطأ أثناء الموافقة على الطلب");
            }
        }

        /// <summary>
        /// Rejects an instructor application
        /// </summary>
        /// <param name="id">Application identifier</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Operation result</returns>
        /// <response code="200">If the application was rejected successfully</response>
        /// <response code="400">If the application could not be rejected</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpPut("{id}/reject")]
        [Authorize(Policy = "HandleInstructorApplications")]
        [ProducesResponseType(200)]
        [ProducesResponseType(400)]
        [ProducesResponseType(500)]
        public async Task<IActionResult> RejectApplication(string id, [FromBody] RejectApplicationRequest? request = null, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Rejecting application {ApplicationId}", id);

                var currentUserId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

                var result = await _instructorApplicationService.RejectApplication(
                    id, currentUserId ?? "System", request?.RejectionReason, cancellationToken);

                if (!result.Success)
                {
                    _logger.LogWarning("Failed to reject application {ApplicationId}: {Message}", id, result.Message);
                    return BadRequest(result.Message);
                }

                var apps = await _instructorApplicationService.GetAllApplicationsForAdmin(cancellationToken);
                var app = apps.FirstOrDefault(a => a.Id == id);
                if (!string.IsNullOrEmpty(currentUserId) && app != null)
                    await _historyService.LogOperationAsync(currentUserId, $"قام المستخدم برفض طلب الانضمام كمدرب للعضو \"{app.FullName}\"." + (string.IsNullOrEmpty(request?.RejectionReason) ? "" : $" السبب: {request.RejectionReason}"), OperationType.Reject, HistoryMessages.InstructorRejected,
                        JsonSerializer.Serialize(new { fullName = app.FullName, reason = request?.RejectionReason }), CancellationToken.None);

                return Ok(result.Message);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation cancelled while rejecting application {ApplicationId}", id);
                return StatusCode(499, "Request cancelled");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while rejecting application {ApplicationId}", id);
                return StatusCode(500, "حدث خطأ أثناء رفض الطلب");
            }
        }

        /// <summary>
        /// Authorized download for an instructor application CV (Admin/DownloadInstructorCV or the applicant owner).
        /// </summary>
        [HttpGet("{id:guid}/cv")]
        [AllowAnonymous]
        public async Task<IActionResult> DownloadCv(
            Guid id,
            [FromServices] EduLab_Infrastructure.DB.ApplicationDbContext db,
            [FromServices] IWebHostEnvironment env,
            CancellationToken cancellationToken = default)
        {
            if (User.Identity?.IsAuthenticated != true)
                return Unauthorized();

            var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                         ?? User.FindFirst("sub")?.Value;
            var appRecord = await db.InstructorApplications.FindAsync(new object[] { id }, cancellationToken);
            if (appRecord == null || string.IsNullOrWhiteSpace(appRecord.CvUrl))
                return NotFound();

            var isAllowed = User.IsInRole(EduLab_Application.Common.Constants.SD.Admin)
                || User.HasClaim(c => (c.Type == "DownloadInstructorCV" || c.Type == "ViewInstructorApplications") &&
                                      string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(userId) && string.Equals(appRecord.UserId, userId, StringComparison.Ordinal));

            if (!isAllowed)
                return Forbid();

            var root = env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var safePath = EduLab_Application.Common.FileValidationHelper.ResolveSafePath(root, appRecord.CvUrl);
            if (safePath == null || !System.IO.File.Exists(safePath))
                return NotFound();

            Response.Headers["Cache-Control"] = "private, no-store";
            Response.Headers["Pragma"] = "no-cache";
            var fileName = Path.GetFileName(safePath);
            return PhysicalFile(safePath, "application/pdf", fileName);
        }

        #endregion
    }
}