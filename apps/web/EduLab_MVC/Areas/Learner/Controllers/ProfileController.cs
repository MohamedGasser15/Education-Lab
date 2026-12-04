using EduLab_Contracts.DTOs.Profile;
using EduLab_Contracts.DTOs.Enrollment;
using EduLab_MVC.Models.DTOs.Profile;
using EduLab_MVC.Resources;
using Microsoft.Extensions.Localization;
using EduLab_MVC.Services.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using EduLab_MVC.Common;

namespace EduLab_MVC.Areas.Learner.Controllers
{
    /// <summary>
    /// Controller for managing user profiles in the Learner area
    /// </summary>
    [Area("Learner")]
    [Authorize]
    public class ProfileController : Controller
    {
        #region Fields
        private readonly IProfileService _profileService;
        private readonly IWebHostEnvironment _webHostEnvironment;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ICourseService _courseService;
        private readonly ILogger<ProfileController> _logger;
        private readonly IEnrollmentService _enrollmentService;
        private readonly ICourseProgressService _courseProgressService;
        private readonly IInstructorService _instructorService;
        private readonly IStringLocalizer<SharedResources> _localizer;
        #endregion

        #region Constructor
        /// <summary>
        /// Initializes a new instance of the ProfileController class
        /// </summary>
        /// <param name="profileService">Profile service instance</param>
        /// <param name="webHostEnvironment">Web host environment instance</param>
        /// <param name="httpContextAccessor">HTTP context accessor instance</param>
        /// <param name="courseService">Course service instance</param>
        /// <param name="logger">Logger instance</param>
        /// <param name="localizer">The string localizer</param>
        public ProfileController(
            IProfileService profileService,
            IWebHostEnvironment webHostEnvironment,
            IHttpContextAccessor httpContextAccessor,
            ICourseService courseService,
            ILogger<ProfileController> logger,
            IEnrollmentService enrollmentService,
            ICourseProgressService courseProgressService,
            IInstructorService instructorService,
            IStringLocalizer<SharedResources> localizer)
        {
            _profileService = profileService ?? throw new ArgumentNullException(nameof(profileService));
            _webHostEnvironment = webHostEnvironment ?? throw new ArgumentNullException(nameof(webHostEnvironment));
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
            _courseService = courseService ?? throw new ArgumentNullException(nameof(courseService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _enrollmentService = enrollmentService;
            _courseProgressService = courseProgressService;
            _instructorService = instructorService ?? throw new ArgumentNullException(nameof(instructorService));
            _localizer = localizer ?? throw new ArgumentNullException(nameof(localizer));
        }
        #endregion

        #region User Profile Actions
        /// <summary>
        /// Displays the current user's profile
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>The profile view</returns>
        public async Task<IActionResult> Index(CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(Index);

            try
            {
                _logger.LogDebug("Starting {OperationName}", operationName);

                var profileTask = _profileService.GetProfileAsync(cancellationToken);
                var enrollmentsTask = _enrollmentService.GetUserEnrollmentsAsync(cancellationToken);

                await Task.WhenAll(profileTask, enrollmentsTask);

                var profile = await profileTask;
                if (profile == null)
                {
                    _logger.LogWarning("Profile not found, creating default profile");

                    profile = new ProfileDTO
                    {
                        FullName = User.FindFirstValue(ClaimTypes.Name) ?? _localizer["DefaultUserName"].Value,
                        Email = User.FindFirstValue(ClaimTypes.Email) ?? _localizer["DefaultEmail"].Value,
                        Title = _localizer["DefaultStudentTitle"].Value,
                        Location = _localizer["DefaultLocation"].Value,
                        About = _localizer["DefaultStudentAbout"].Value,
                        SocialLinks = new SocialLinksDTO()
                    };
                }

                // Load the user's enrollments (limited to two courses)
                PopulateLimitedEnrollments(await enrollmentsTask);

                _logger.LogInformation("Successfully loaded profile page with limited enrollments");
                return View(profile);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled", operationName);
                return RedirectToAction("Index", "Home");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName}", operationName);
                TempData["ErrorMessage"] = _localizer["ErrorLoadingProfile"].Value;
                return RedirectToAction("Index", "Home");
            }
        }

        /// <summary>
        /// Populates limited user enrollments (2 courses) with guaranteed progress
        /// </summary>
        /// <param name="allEnrollments">The user's enrollments</param>
        private void PopulateLimitedEnrollments(IEnumerable<EnrollmentDto>? allEnrollments)
        {
            try
            {
                _logger.LogDebug("Populating limited user enrollments and progress");

                allEnrollments ??= Enumerable.Empty<EnrollmentDto>();

                // Take only the first two courses
                var limitedEnrollments = allEnrollments.Take(2).ToList();

                // Update the default images for the limited enrollments
                foreach (var enrollment in limitedEnrollments)
                {
                    if (string.IsNullOrEmpty(enrollment.ThumbnailUrl))
                    {
                        enrollment.ThumbnailUrl = "/images/default-course.jpg";
                    }

                    if (string.IsNullOrEmpty(enrollment.ProfileImageUrl))
                    {
                        enrollment.ProfileImageUrl = "/images/default-instructor.jpg";
                    }
                }

                // Set progress for each course in the limited list using preloaded ProgressPercentage
                var courseProgressDict = new Dictionary<int, decimal>();
                int progressCounter = 30;

                foreach (var enrollment in limitedEnrollments)
                {
                    var percentage = enrollment.ProgressPercentage > 0 ? (decimal)enrollment.ProgressPercentage : progressCounter;
                    courseProgressDict[enrollment.CourseId] = percentage;
                    progressCounter += 35;
                }

                // Store the data in ViewBag for use in the view
                ViewBag.Enrollments = limitedEnrollments;
                ViewBag.Enrollmentcount = allEnrollments.Count();
                ViewBag.CourseProgress = courseProgressDict;

                _logger.LogInformation("Successfully loaded {Count} limited enrollments with progress", limitedEnrollments.Count);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading limited user enrollments and progress");
            }
        }

        /// <summary>
        /// Displays a public instructor profile
        /// </summary>
        /// <param name="id">The instructor ID</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>The instructor profile view</returns>
        [Route("instructor/{id}")]
        [AllowAnonymous]
        public async Task<IActionResult> InstructorProfile(string id, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(InstructorProfile);

            try
            {
                _logger.LogDebug("Starting {OperationName} for instructor ID: {InstructorId}", operationName, id);

                if (string.IsNullOrEmpty(id))
                {
                    _logger.LogWarning("Instructor ID is null or empty in {OperationName}", operationName);
                    return RedirectToAction("Index", "Home");
                }

                var profileTask = _profileService.GetPublicInstructorProfileAsync(id, cancellationToken);
                var ratingsTask = _instructorService.GetInstructorRatingsByInstructorIdAsync(id, cancellationToken);

                await Task.WhenAll(profileTask, ratingsTask);

                var profile = await profileTask;
                if (profile == null)
                {
                    _logger.LogWarning("Instructor profile not found for ID: {InstructorId}", id);
                    return NotFound();
                }

                // Check if the current user is the profile owner
                var currentUserId = GetCurrentUserId();
                ViewBag.IsOwnProfile = (currentUserId == id);

                // Load real reviews for this instructor (public page)
                var ratings = await ratingsTask;
                ViewBag.InstructorRatings = ratings;

                _logger.LogInformation("Successfully loaded instructor profile for ID: {InstructorId}", id);
                return View(profile);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled for instructor ID: {InstructorId}", operationName, id);
                return RedirectToAction("Index", "Home");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName} for instructor ID: {InstructorId}", operationName, id);
                TempData["ErrorMessage"] = _localizer["ErrorLoadingInstructorProfile"].Value;
                return RedirectToAction("Index", "Home");
            }
        }

        /// <summary>
        /// Updates the current user's profile
        /// </summary>
        /// <param name="model">The profile data to update</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Redirect to profile page</returns>
        [HttpPost]
        public async Task<IActionResult> UpdateProfile(UpdateProfileDTO model, [FromServices] IUserService userService, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(UpdateProfile);

            try
            {
                _logger.LogDebug("Starting {OperationName} for user ID: {UserId}", operationName, model.Id);

                if (ModelState.IsValid)
                {
                    var success = await _profileService.UpdateProfileAsync(model, cancellationToken);
                    if (success)
                    {
                        userService.InvalidateCurrentUserCache();
                    }
                    TempData["SuccessMessage"] =
                        _localizer["ProfileUpdatedSuccess"].Value;
                }
                else
                {
                    _logger.LogWarning("Invalid model state in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["InvalidInputData"].Value;
                }

                _logger.LogInformation("Completed {OperationName} for user ID: {UserId}", operationName, model.Id);
                return RedirectToAction(nameof(Index));
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled for user ID: {UserId}", operationName, model.Id);
                TempData["ErrorMessage"] = _localizer["OperationCancelled"].Value;
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName} for user ID: {UserId}", operationName, model.Id);
                TempData["ErrorMessage"] = _localizer["ErrorUpdatingProfile"].Value;
                return RedirectToAction(nameof(Index));
            }
        }

        /// <summary>
        /// Uploads a profile image for the current user
        /// </summary>
        /// <param name="imageFile">The image file to upload</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Redirect to profile page</returns>
        [HttpPost]
        public async Task<IActionResult> UploadImage(IFormFile imageFile, [FromServices] IUserService userService, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(UploadImage);

            try
            {
                _logger.LogDebug("Starting {OperationName}", operationName);

                if (imageFile == null || imageFile.Length == 0)
                {
                    _logger.LogWarning("No image file provided in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["NoImageSelected"].Value;
                    return RedirectToAction(nameof(Index));
                }

                var imageUrl = await _profileService.UploadProfileImageAsync(imageFile, cancellationToken);

                if (!string.IsNullOrEmpty(imageUrl))
                {
                    userService.InvalidateCurrentUserCache();
                    TempData["SuccessMessage"] = _localizer["ProfileImageUpdated"].Value;
                    TempData["NewImageUrl"] = imageUrl;
                }
                else
                {
                    _logger.LogWarning("Failed to upload image in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["FailedToUploadImage"].Value;
                }

                _logger.LogInformation("Completed {OperationName}", operationName);
                return RedirectToAction(nameof(Index));
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled", operationName);
                TempData["ErrorMessage"] = _localizer["OperationCancelled"].Value;
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName}", operationName);
                TempData["ErrorMessage"] = _localizer["ErrorUploadingImage"].Value;
                return RedirectToAction(nameof(Index));
            }
        }
        #endregion

        #region Instructor Profile Actions
        /// <summary>
        /// Displays the current instructor's profile
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>The instructor profile view</returns>
        [Authorize(Roles = SD.Instructor)]
        public async Task<IActionResult> Instructor(CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(Instructor);

            try
            {
                _logger.LogDebug("Starting {OperationName}", operationName);

                var profile = await _profileService.GetInstructorProfileAsync(cancellationToken);
                if (profile == null)
                {
                    _logger.LogWarning("Instructor profile not found, creating default profile");

                    profile = new InstructorProfileDTO
                    {
                        FullName = User.FindFirstValue(ClaimTypes.Name) ?? _localizer["DefaultInstructorName"].Value,
                        Email = User.FindFirstValue(ClaimTypes.Email) ?? _localizer["DefaultEmail"].Value,
                        Title = _localizer["DefaultInstructorTitle"].Value,
                        Location = _localizer["DefaultLocation"].Value,
                        About = _localizer["DefaultInstructorAbout"].Value,
                        SocialLinks = new SocialLinksDTO(),
                        Subjects = new List<string>(),
                        Certificates = new List<CertificateDTO>()
                    };
                }

                // Get courses and count them
                var courses = await _courseService.GetInstructorCoursesAsync(cancellationToken);
                ViewBag.Count = courses?.Count ?? 0;

                _logger.LogInformation("Successfully loaded instructor profile");
                return View(profile);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled", operationName);
                return RedirectToAction("Index", "Home");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName}", operationName);
                TempData["ErrorMessage"] = _localizer["ErrorLoadingInstructorProfile"].Value;
                return RedirectToAction("Index", "Home");
            }
        }

        /// <summary>
        /// Updates the current instructor's profile
        /// </summary>
        /// <param name="model">The instructor profile data to update</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>JSON result indicating success or failure</returns>
        [HttpPost]
        [Authorize(Roles = SD.Instructor)]
        public async Task<IActionResult> UpdateInstructorProfile(UpdateInstructorProfileDTO model, [FromServices] IUserService userService, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(UpdateInstructorProfile);

            try
            {
                _logger.LogDebug("Starting {OperationName} for user ID: {UserId}", operationName, model.Id);

                if (ModelState.IsValid && IsInstructorProfileComplete(model))
                {
                    var success = await _profileService.UpdateInstructorProfileAsync(model, cancellationToken);
                    if (success)
                    {
                        userService.InvalidateCurrentUserCache();
                    }

                    _logger.LogInformation("Instructor profile update {Status} for user ID: {UserId}",
                        success ? "succeeded" : "failed", model.Id);
                    TempData["SuccessMessage"] = _localizer["ProfileUpdatedSuccess"].Value;
                    return Json(new { success, message = success ? _localizer["InstructorProfileUpdated"].Value : _localizer["FailedToUpdateInstructorProfile"].Value });
                }
                else
                {
                    _logger.LogWarning("Invalid model state in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["FailedToUpdateProfile"].Value;
                    return Json(new { success = false, message = _localizer["InvalidInputData"].Value });
                }
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled for user ID: {UserId}", operationName, model.Id);
                return Json(new { success = false, message = _localizer["OperationCancelled"].Value });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName} for user ID: {UserId}", operationName, model.Id);
                return Json(new { success = false, message = _localizer["ErrorUpdatingInstructorProfile"].Value });
            }
        }

        /// <summary>
        /// Uploads a profile image for the current instructor
        /// </summary>
        /// <param name="imageFile">The image file to upload</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Redirect to instructor profile page</returns>
        [HttpPost]
        [Authorize(Roles = SD.Instructor)]
        public async Task<IActionResult> UploadInstructorImage(IFormFile imageFile, [FromServices] IUserService userService, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(UploadInstructorImage);

            try
            {
                _logger.LogDebug("Starting {OperationName}", operationName);

                if (imageFile == null || imageFile.Length == 0)
                {
                    _logger.LogWarning("No image file provided in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["NoImageSelected"].Value;
                    return RedirectToAction(nameof(Instructor));
                }

                var imageUrl = await _profileService.UploadInstructorProfileImageAsync(imageFile, cancellationToken);

                if (!string.IsNullOrEmpty(imageUrl))
                {
                    userService.InvalidateCurrentUserCache();
                    TempData["SuccessMessage"] = _localizer["InstructorImageUpdated"].Value;
                    TempData["NewImageUrl"] = imageUrl;
                }
                else
                {
                    _logger.LogWarning("Failed to upload instructor image in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["FailedToUploadInstructorImage"].Value;
                }

                _logger.LogInformation("Completed {OperationName}", operationName);
                return RedirectToAction(nameof(Instructor));
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled", operationName);
                TempData["ErrorMessage"] = _localizer["OperationCancelled"].Value;
                return RedirectToAction(nameof(Instructor));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName}", operationName);
                TempData["ErrorMessage"] = _localizer["ErrorUploadingInstructorImage"].Value;
                return RedirectToAction(nameof(Instructor));
            }
        }
        #endregion

        #region Certificate Actions
        /// <summary>
        /// Adds a new certificate for the current instructor
        /// </summary>
        /// <param name="model">The certificate data</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Redirect to instructor profile page</returns>
        [HttpPost]
        [Authorize(Roles = SD.Instructor)]
        public async Task<IActionResult> AddCertificate(CertificateDTO model, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(AddCertificate);

            try
            {
                _logger.LogDebug("Starting {OperationName}", operationName);

                if (!ModelState.IsValid)
                {
                    _logger.LogWarning("Invalid model state in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["InvalidInputData"].Value;
                    return RedirectToAction(nameof(Instructor));
                }

                var addedCertificate = await _profileService.AddCertificateAsync(model, cancellationToken);

                if (addedCertificate != null)
                {
                    TempData["SuccessMessage"] = _localizer["CertificateAdded"].Value;
                }
                else
                {
                    _logger.LogWarning("Failed to add certificate in {OperationName}", operationName);
                    TempData["ErrorMessage"] = _localizer["FailedToAddCertificate"].Value;
                }

                _logger.LogInformation("Completed {OperationName}", operationName);
                return RedirectToAction(nameof(Instructor));
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled", operationName);
                TempData["ErrorMessage"] = _localizer["OperationCancelled"].Value;
                return RedirectToAction(nameof(Instructor));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName}", operationName);
                TempData["ErrorMessage"] = _localizer["ErrorAddingCertificate"].Value;
                return RedirectToAction(nameof(Instructor));
            }
        }

        /// <summary>
        /// Removes a certificate for the current instructor
        /// </summary>
        /// <param name="certId">The certificate ID</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>JSON result indicating success or failure</returns>
        [HttpPost]
        [Authorize(Roles = SD.Instructor)]
        public async Task<IActionResult> RemoveCertificate(int certId, CancellationToken cancellationToken = default)
        {
            const string operationName = nameof(RemoveCertificate);

            try
            {
                _logger.LogDebug("Starting {OperationName} for certificate ID: {CertificateId}", operationName, certId);

                if (certId <= 0)
                {
                    _logger.LogWarning("Invalid certificate ID in {OperationName}: {CertificateId}", operationName, certId);
                    TempData["ErrorMessage"] = _localizer["InvalidCertificate"].Value;
                    return Json(new { success = false, message = _localizer["InvalidCertificate"].Value });
                }

                var success = await _profileService.DeleteCertificateAsync(certId, cancellationToken);

                if (success)
                {
                    TempData["SuccessMessage"] = _localizer["CertificateDeleted"].Value;
                }
                else
                {
                    _logger.LogWarning("Failed to delete certificate in {OperationName} for certificate ID: {CertificateId}", operationName, certId);
                    TempData["ErrorMessage"] = _localizer["FailedToDeleteCertificate"].Value;
                }

                _logger.LogInformation("Completed {OperationName} for certificate ID: {CertificateId}", operationName, certId);
                return Json(new { success, message = success ? _localizer["CertificateDeleted"].Value : _localizer["FailedToDeleteCertificate"].Value });
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {OperationName} was cancelled for certificate ID: {CertificateId}", operationName, certId);
                return Json(new { success = false, message = _localizer["OperationCancelled"].Value });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred in {OperationName} for certificate ID: {CertificateId}", operationName, certId);
                return Json(new { success = false, message = _localizer["ErrorDeletingCertificate"].Value });
            }
        }
        #endregion

        #region Helper Methods
        /// <summary>
        /// Gets the current user ID from the authentication context
        /// </summary>
        /// <returns>The current user ID if found, otherwise null</returns>
        private string? GetCurrentUserId()
        {
            try
            {
                var user = _httpContextAccessor.HttpContext?.User;
                if (user == null)
                {
                    _logger.LogWarning("User not found in HTTP context");
                    return null;
                }

                // Try NameIdentifier first
                var userId = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

                // Fallback if not found
                if (string.IsNullOrEmpty(userId))
                {
                    userId = user.FindFirst("sub")?.Value ?? user.FindFirst("id")?.Value;
                }

                return userId;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while getting current user ID");
                return null;
            }
        }
        #endregion

        /// <summary>
        /// Checks that all required instructor profile fields are filled
        /// (no null/empty values: basic info, about, all social links, subjects, certificates)
        /// </summary>
        private static bool IsInstructorProfileComplete(UpdateInstructorProfileDTO model)
        {
            if (model == null)
                return false;

            if (string.IsNullOrWhiteSpace(model.FullName) ||
                string.IsNullOrWhiteSpace(model.Title) ||
                string.IsNullOrWhiteSpace(model.Location) ||
                string.IsNullOrWhiteSpace(model.PhoneNumber) ||
                string.IsNullOrWhiteSpace(model.About))
                return false;

            if (model.SocialLinks == null ||
                string.IsNullOrWhiteSpace(model.SocialLinks.GitHub) ||
                string.IsNullOrWhiteSpace(model.SocialLinks.LinkedIn) ||
                string.IsNullOrWhiteSpace(model.SocialLinks.Twitter) ||
                string.IsNullOrWhiteSpace(model.SocialLinks.Facebook))
                return false;

            if (model.Subjects == null || !model.Subjects.Any(s => !string.IsNullOrWhiteSpace(s)))
                return false;

            return true;
        }
    }
}