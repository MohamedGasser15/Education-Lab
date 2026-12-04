using AutoMapper;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Application.DTOs.Course;
using EduLab_Application.DTOs.Lecture;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel;
using System.Security.Claims;

namespace EduLab_API.Controllers.Learner
{
    /// <summary>
    /// Controller for learner course operations
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Produces("application/json")]
    [DisplayName("Learner Course Management")]
    [Description("APIs for retrieving approved courses for learners")]
    public class LearnerCourseController : ControllerBase
    {
        private readonly ICourseService _courseService;
        private readonly ILogger<LearnerCourseController> _logger;

        /// <summary>
        /// Initializes a new instance of the LearnerCourseController class
        /// </summary>
        /// <param name="courseService">Course service</param>
        /// <param name="logger">Logger instance</param>
        public LearnerCourseController(
            ICourseService courseService,
            ILogger<LearnerCourseController> logger)
        {
            _courseService = courseService;
            _logger = logger;
        }

        /// <summary>
        /// Gets the top-rated approved courses (featured) for the home page.
        /// Filtering and limiting happen server-side.
        /// </summary>
        /// <param name="count">Maximum number of courses to return (default: 8)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of featured course summaries</returns>
        [HttpGet("featured")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetFeaturedCourses(int count = 8, CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var courses = await _courseService.GetFeaturedCoursesAsync(count, userId, cancellationToken);
                return Ok(courses);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving featured courses");
                return StatusCode(500, new { message = "An error occurred while retrieving featured courses", error = "Unexpected server error" });
            }
        }

        /// <summary>
        /// Gets the newest approved courses for the home page.
        /// Filtering and limiting happen server-side.
        /// </summary>
        /// <param name="count">Maximum number of courses to return (default: 8)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of newest course summaries</returns>
        [HttpGet("new")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetNewCourses(int count = 8, CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var courses = await _courseService.GetNewCoursesAsync(count, userId, cancellationToken);
                return Ok(courses);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving new courses");
                return StatusCode(500, new { message = "An error occurred while retrieving new courses", error = "Unexpected server error" });
            }
        }

        /// <summary>
        /// Gets recommended approved courses for the authenticated learner based on categories of enrolled courses.
        /// </summary>
        /// <param name="count">Maximum number of courses to return (default: 12)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of recommended courses</returns>
        [HttpGet("recommended")]
        [Authorize]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetRecommendedCourses([FromQuery] int count = 12, CancellationToken cancellationToken = default)
        {
            try
            {
                var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userId))
                {
                    return Unauthorized();
                }

                var courses = await _courseService.GetRecommendedCoursesAsync(userId, count, cancellationToken);
                return Ok(courses);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving recommended courses");
                return StatusCode(500, new { message = "An error occurred while retrieving recommended courses", error = "Unexpected server error" });
            }
        }

        /// <summary>
        /// Gets approved courses by categories
        /// </summary>
        /// <param name="categoryIds">List of category IDs</param>
        /// <param name="countPerCategory">Number of courses per category (default: 10)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of approved courses by categories</returns>
        /// <response code="200">Returns the list of courses</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpGet("approved/by-categories")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetApprovedCoursesByCategories(
            [FromQuery] List<int> categoryIds,
            [FromQuery] int countPerCategory = 10,
            CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting approved courses for categories: {CategoryIds} with count: {CountPerCategory}",
                    string.Join(",", categoryIds), countPerCategory);

                var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var courses = await _courseService.GetApprovedCoursesByCategoriesAsync(categoryIds, countPerCategory, userId, cancellationToken);

                _logger.LogInformation("Retrieved {Count} approved courses for categories: {CategoryIds}",
                    courses?.Count() ?? 0, string.Join(",", categoryIds));

                return Ok(courses);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Get approved courses by categories operation was cancelled");
                return StatusCode(499, new { message = "Request was cancelled" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving approved courses by categories: {CategoryIds}",
                    string.Join(",", categoryIds));

                return StatusCode(500, new { message = "An error occurred", error = "Unexpected server error" });
            }
        }


        /// <summary>
        /// Gets approved courses by instructor
        /// </summary>
        /// <param name="instructorId">Instructor ID</param>
        /// <param name="count">Number of courses to retrieve (0 for all)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of approved courses by instructor</returns>
        /// <response code="200">Returns the list of courses</response>
        /// <response code="404">If no courses are found for the instructor</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpGet("approved/by-instructor/{instructorId}")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetApprovedCoursesByInstructor(
            string instructorId,
            [FromQuery] int count = 0,
            CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting approved courses for instructor ID: {InstructorId} with count: {Count}",
                    instructorId, count);

                var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var courses = await _courseService.GetApprovedCoursesByInstructorAsync(instructorId, count, userId, cancellationToken);

                if (courses == null || !courses.Any())
                {
                    _logger.LogWarning("No approved courses found for instructor with ID: {InstructorId}", instructorId);
                    return NotFound(new { message = $"No approved courses found for instructor with ID {instructorId}" });
                }

                _logger.LogInformation("Retrieved {Count} approved courses for instructor ID: {InstructorId}",
                    courses.Count(), instructorId);

                return Ok(courses);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Get approved courses by instructor operation was cancelled. Instructor ID: {InstructorId}", instructorId);
                return StatusCode(499, new { message = "Request was cancelled" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving approved courses for instructor ID: {InstructorId}", instructorId);

                return StatusCode(500, new
                {
                    message = "An error occurred while retrieving approved courses by instructor",
                     error = "Unexpected server error"
                });
            }
        }


        /// <summary>
        /// Gets approved courses by category
        /// </summary>
        /// <param name="categoryId">Category ID</param>
        /// <param name="count">Number of courses to retrieve (default: 10)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>List of approved courses by category</returns>
        /// <response code="200">Returns the list of courses</response>
        /// <response code="500">If there was an internal server error</response>
        [HttpGet("approved/by-category/{categoryId}")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(IEnumerable<CourseDTO>), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> GetApprovedCoursesByCategory(
            int categoryId,
            [FromQuery] int count = 10,
            CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting approved courses for category ID: {CategoryId} with count: {Count}",
                    categoryId, count);

                var userId = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var courses = await _courseService.GetApprovedCoursesByCategoryAsync(categoryId, count, userId, cancellationToken);

                _logger.LogInformation("Retrieved {Count} approved courses for category ID: {CategoryId}",
                    courses?.Count() ?? 0, categoryId);

                return Ok(courses);
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Get approved courses by category operation was cancelled. Category ID: {CategoryId}", categoryId);
                return StatusCode(499, new { message = "Request was cancelled" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving approved courses for category ID: {CategoryId}", categoryId);

                return StatusCode(500, new { message = "An error occurred", error = "Unexpected server error" });
            }
        }

        /// <summary>
        /// Gets an approved course by ID for public/learner viewing.
        /// </summary>
        [HttpGet("{id:int}")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(CourseDTO), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetApprovedCourseById(int id, CancellationToken cancellationToken = default)
        {
            try
            {
                var course = await _courseService.GetCourseByIdAsync(id, cancellationToken);
                if (course == null || !string.Equals(course.Status, EduLab_Application.Common.Constants.SD.CourseStatusApproved, StringComparison.OrdinalIgnoreCase))
                {
                    return NotFound(new { message = $"No approved course found with ID {id}" });
                }

                // Route local lecture videos through the authorized range-streaming endpoint
                if (course.Sections != null)
                {
                    foreach (var sec in course.Sections)
                    {
                        if (sec.Lectures == null) continue;
                        foreach (var lec in sec.Lectures)
                        {
                            if (!string.IsNullOrWhiteSpace(lec.VideoUrl) &&
                                lec.VideoUrl.StartsWith("/Videos/", StringComparison.OrdinalIgnoreCase) &&
                                !lec.VideoUrl.StartsWith("/Videos/Previews/", StringComparison.OrdinalIgnoreCase))
                            {
                                lec.VideoUrl = $"/api/LearnerCourse/lectures/{lec.Id}/video";
                            }
                        }
                    }
                }

                return Ok(course);
            }
            catch (OperationCanceledException)
            {
                return StatusCode(499, new { message = "Request was cancelled" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving approved course ID: {CourseId}", id);
                return StatusCode(500, new { message = "An error occurred while retrieving the course" });
            }
        }

        /// <summary>
        /// Authorized download for a lecture resource (enrolled learner, course instructor, free preview, or admin).
        /// </summary>
        [HttpGet("resources/{resourceId:int}/download")]
        [Authorize]
        public async Task<IActionResult> DownloadResource(
            int resourceId,
            [FromServices] EduLab_Infrastructure.DB.ApplicationDbContext db,
            [FromServices] IWebHostEnvironment env,
            CancellationToken cancellationToken = default)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            if (string.IsNullOrEmpty(userId))
                return Unauthorized();

            var resource = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(
                    Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(
                        db.LectureResources, r => r.Lecture),
                    r => r.Lecture.Section),
                r => r.Id == resourceId, cancellationToken);

            if (resource == null || resource.Lecture?.Section == null)
                return NotFound();

            var course = await db.Courses.FindAsync(new object[] { resource.Lecture.Section.CourseId }, cancellationToken);
            if (course == null)
                return NotFound();

            var isStaffOrOwner = User.IsInRole(EduLab_Application.Common.Constants.SD.Admin)
                || User.HasClaim(c => c.Type == "ViewCourses" && string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))
                || string.Equals(course.InstructorId, userId, StringComparison.Ordinal);

            if (course.Status != Coursestatus.Approved && !isStaffOrOwner)
                return Forbid();

            var isAllowed = isStaffOrOwner
                || resource.Lecture.IsFreePreview
                || course.Price == 0
                || await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                    db.Enrollments, e => e.UserId == userId && e.CourseId == course.Id, cancellationToken);

            if (!isAllowed)
                return Forbid();

            var root = env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var safePath = EduLab_Application.Common.FileValidationHelper.ResolveSafePath(root, resource.FileUrl);
            if (safePath == null || !System.IO.File.Exists(safePath))
                return NotFound();

            Response.Headers["Cache-Control"] = "private, no-store";
            Response.Headers["Pragma"] = "no-cache";
            var contentType = string.IsNullOrWhiteSpace(resource.FileType) ? "application/octet-stream" : resource.FileType;
            var downloadName = Path.GetFileName(resource.FileName ?? Path.GetFileName(safePath));
            return PhysicalFile(safePath, contentType, downloadName, enableRangeProcessing: true);
        }

        /// <summary>
        /// Authorized HTTP Range streaming endpoint for lecture videos.
        /// Public previews (IsFreePreview or free courses) are accessible anonymously; paid lectures require enrollment, instructor ownership, or admin role.
        /// </summary>
        [HttpGet("lectures/{lectureId:int}/video")]
        [AllowAnonymous]
        public async Task<IActionResult> StreamLectureVideo(
            int lectureId,
            [FromServices] EduLab_Infrastructure.DB.ApplicationDbContext db,
            [FromServices] IWebHostEnvironment env,
            CancellationToken cancellationToken = default)
        {
            var lecture = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.Include(db.Lectures, l => l.Section),
                l => l.Id == lectureId, cancellationToken);

            if (lecture?.Section == null || string.IsNullOrWhiteSpace(lecture.VideoUrl))
                return NotFound();

            var course = await db.Courses.FindAsync(new object[] { lecture.Section.CourseId }, cancellationToken);
            if (course == null)
                return NotFound();

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            var isStaffOrOwner = User.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(userId) && (
                User.IsInRole(EduLab_Application.Common.Constants.SD.Admin)
                || User.HasClaim(c => c.Type == "ViewCourses" && string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))
                || string.Equals(course.InstructorId, userId, StringComparison.Ordinal));

            if (course.Status != Coursestatus.Approved && !isStaffOrOwner)
            {
                return User.Identity?.IsAuthenticated == true ? Forbid() : Unauthorized();
            }

            var isPublicPreview = lecture.IsFreePreview || course.Price == 0;
            if (!isPublicPreview)
            {
                if (User.Identity?.IsAuthenticated != true)
                    return Unauthorized();

                var isAuthorized = isStaffOrOwner || (!string.IsNullOrEmpty(userId) &&
                    await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                        db.Enrollments, e => e.UserId == userId && e.CourseId == course.Id, cancellationToken));

                if (!isAuthorized)
                    return Forbid();

                Response.Headers["Cache-Control"] = "private, no-store";
                Response.Headers["Pragma"] = "no-cache";
            }

            var root = env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
            var safePath = EduLab_Application.Common.FileValidationHelper.ResolveSafePath(root, lecture.VideoUrl);
            if (safePath == null || !System.IO.File.Exists(safePath))
                return NotFound();

            var ext = Path.GetExtension(safePath).ToLowerInvariant();
            var contentType = ext switch
            {
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                ".mkv" => "video/x-matroska",
                ".avi" => "video/x-msvideo",
                _ => "video/mp4"
            };

            return PhysicalFile(safePath, contentType, enableRangeProcessing: true);
        }
    }
}
