using AutoMapper;
using EduLab_Application.DTOs.Course;
using EduLab_Application.DTOs.Lecture;
using EduLab_Application.DTOs.Rating;
using EduLab_Application.DTOs.Section;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Focused service for course catalog queries, discovery, recommendations, and DTO enrichment.
    /// Extracted from CourseService to eliminate God-service bloat while preserving compatibility.
    /// </summary>
    public class CourseCatalogService : ICourseCatalogService
    {
        private readonly ICourseRepository _courseRepository;
        private readonly IRatingService _ratingService;
        private readonly IEnrollmentRepository _enrollmentRepository;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IMapper _mapper;
        private readonly ILogger _logger;

        public CourseCatalogService(
            ICourseRepository courseRepository,
            IRatingService ratingService,
            IEnrollmentRepository enrollmentRepository,
            UserManager<ApplicationUser> userManager,
            IMapper mapper,
            ILogger<CourseCatalogService> logger)
            : this(courseRepository, ratingService, enrollmentRepository, userManager, mapper, (ILogger)logger)
        {
        }

        internal CourseCatalogService(
            ICourseRepository courseRepository,
            IRatingService ratingService,
            IEnrollmentRepository enrollmentRepository,
            UserManager<ApplicationUser> userManager,
            IMapper mapper,
            ILogger logger)
        {
            _courseRepository = courseRepository;
            _ratingService = ratingService;
            _enrollmentRepository = enrollmentRepository;
            _userManager = userManager;
            _mapper = mapper;
            _logger = logger;
        }

        public async Task<List<LectureResourceDTO>> GetLectureResourcesAsync(int lectureId, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting resources for lecture ID: {LectureId}", lectureId);
                var resources = await _courseRepository.GetLectureResourcesAsync(lectureId, cancellationToken);
                return _mapper.Map<List<LectureResourceDTO>>(resources);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting resources for lecture ID: {LectureId}", lectureId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetAllCoursesAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting all courses");

                var courses = await _courseRepository.GetAllAsync(
                    null,
                    "Category",
                    false,
                    cancellationToken: cancellationToken);

                var courseIds = courses.Select(c => c.Id).ToList();

                var ratingSummaries = await _ratingService.GetCourseRatingSummariesAsync(courseIds, cancellationToken);
                var enrollmentCounts = await GetEnrollmentCountsAsync(courseIds, cancellationToken);
                var lectureStats = courseIds.Count == 0
                    ? new Dictionary<int, (int Count, int Duration)>()
                    : (await _courseRepository.QueryAsync(
                        q => q.Where(c => courseIds.Contains(c.Id))
                              .Select(c => new
                              {
                                  c.Id,
                                  Count = c.Sections.SelectMany(s => s.Lectures).Count(),
                                  Duration = c.Sections.SelectMany(s => s.Lectures).Sum(l => l.Duration)
                              }),
                        cancellationToken: cancellationToken))
                        ?.ToDictionary(x => x.Id, x => (x.Count, x.Duration))
                        ?? new Dictionary<int, (int Count, int Duration)>();

                var courseDTOs = new List<CourseDTO>();
                foreach (var course in courses)
                {
                    var courseDto = await MapToCourseDTOAsync(
                        course,
                        cancellationToken,
                        ratingSummaries,
                        enrollmentCounts,
                        includeCurriculum: false);

                    if (lectureStats.TryGetValue(course.Id, out var stats))
                    {
                        courseDto.TotalLectures = stats.Count;
                        courseDto.Duration = stats.Duration;
                    }

                    courseDto.Sections = new List<SectionDTO>();
                    courseDTOs.Add(courseDto);
                }

                return courseDTOs;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting all courses");
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetFeaturedCoursesAsync(int count = 8, string? userId = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var courses = await _courseRepository.GetAllAsync(
                    c => c.Status == Coursestatus.Approved,
                    "Category",
                    false,
                    orderBy: q => q.OrderBy(c => c.Id),
                    cancellationToken: cancellationToken);

                var ids = courses.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken) ?? new Dictionary<int, CourseRatingSummaryDto>();
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken) ?? new Dictionary<int, int>();

                var enrolledCourseIds = await GetEnrolledCourseIdsAsync(userId, cancellationToken);

                var featured = courses
                    .OrderBy(c => enrolledCourseIds.Contains(c.Id) ? 1 : 0)
                    .ThenByDescending(c => summaries.TryGetValue(c.Id, out var s) && s.TotalRatings > 0)
                    .ThenByDescending(c => summaries.TryGetValue(c.Id, out var s) ? s.AverageRating : 0)
                    .ThenByDescending(c => summaries.TryGetValue(c.Id, out var s) ? s.TotalRatings : 0)
                    .ThenByDescending(c => c.CreatedAt)
                    .Take(count);

                return await MapSummaryDtosAsync(featured, summaries, enrollmentCounts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting featured courses");
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetNewCoursesAsync(int count = 8, string? userId = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var candidateCount = !string.IsNullOrEmpty(userId) ? Math.Max(count * 2, 24) : count;
                var courses = await _courseRepository.GetAllAsync(
                    c => c.Status == Coursestatus.Approved,
                    "Category",
                    false,
                    orderBy: q => q.OrderByDescending(c => c.CreatedAt),
                    take: candidateCount,
                    cancellationToken: cancellationToken);

                var enrolledCourseIds = await GetEnrolledCourseIdsAsync(userId, cancellationToken);

                var limitedCourses = courses
                    .OrderBy(c => enrolledCourseIds.Contains(c.Id) ? 1 : 0)
                    .ThenByDescending(c => c.CreatedAt)
                    .Take(count)
                    .ToList();

                var ids = limitedCourses.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken);
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken);

                return await MapSummaryDtosAsync(limitedCourses, summaries, enrollmentCounts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting new courses");
                throw;
            }
        }

        public async Task<CourseDTO?> GetCourseByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting course by ID: {CourseId}", id);

                var course = await _courseRepository.GetCourseByIdAsync(id, false, cancellationToken);
                if (course == null)
                {
                    _logger.LogWarning("Course not found. ID: {CourseId}", id);
                    return null;
                }

                return await MapToCourseDTOAsync(course, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting course by ID: {CourseId}", id);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetInstructorCoursesAsync(string instructorId, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting courses for instructor ID: {InstructorId}", instructorId);

                var courses = await _courseRepository.GetCoursesByInstructorAsync(instructorId, cancellationToken);
                var courseDTOs = new List<CourseDTO>();
                foreach (var course in courses)
                {
                    courseDTOs.Add(await MapToCourseDTOAsync(course, cancellationToken));
                }

                return courseDTOs;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting courses for instructor ID: {InstructorId}", instructorId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetLatestInstructorCoursesAsync(string instructorId, int? count = null, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting latest courses for instructor ID: {InstructorId}, Count: {Count}",
                    instructorId, count);

                var courses = await _courseRepository.GetAllAsync(
                    filter: c => c.InstructorId == instructorId && c.Status == Coursestatus.Approved,
                    includeProperties: "Category,Sections.Lectures",
                    orderBy: q => q.OrderByDescending(c => c.CreatedAt),
                    take: count,
                    cancellationToken: cancellationToken);

                return courses.Select(c => _mapper.Map<CourseDTO>(c)).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting latest courses for instructor ID: {InstructorId}", instructorId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetCoursesWithCategoryAsync(int categoryId, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting courses for category ID: {CategoryId}", categoryId);

                var courses = await _courseRepository.GetCoursesWithCategoryAsync(categoryId, cancellationToken);
                return courses.Select(c => _mapper.Map<CourseDTO>(c)).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting courses for category ID: {CategoryId}", categoryId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetApprovedCoursesByInstructorAsync(string instructorId, int count, string? userId = null, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting {Count} approved courses for instructor ID: {InstructorId}",
                    count, instructorId);

                var courses = await _courseRepository.GetApprovedCoursesByInstructorAsync(instructorId, count, cancellationToken);

                if (!string.IsNullOrEmpty(userId))
                {
                    var enrolledCourseIds = await GetEnrolledCourseIdsAsync(userId, cancellationToken);
                    if (enrolledCourseIds.Count > 0)
                    {
                        courses = courses.OrderBy(c => enrolledCourseIds.Contains(c.Id) ? 1 : 0);
                    }
                }

                var ids = courses.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken) ?? new Dictionary<int, CourseRatingSummaryDto>();
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken) ?? new Dictionary<int, int>();

                return await MapSummaryDtosAsync(courses, summaries, enrollmentCounts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting approved courses for instructor ID: {InstructorId}", instructorId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetApprovedCoursesByCategoriesAsync(List<int> categoryIds, int countPerCategory, string? userId = null, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting approved courses for {CategoryCount} categories", categoryIds.Count);

                var courses = await _courseRepository.GetApprovedCoursesByCategoriesAsync(categoryIds, countPerCategory, cancellationToken);
                var enrolledCourseIds = await GetEnrolledCourseIdsAsync(userId, cancellationToken);

                var diversifiedCourses = courses
                    .GroupBy(c => c.CategoryId)
                    .SelectMany(g => DiversifyEntitiesByInstructor(g, enrolledCourseIds).Take(countPerCategory > 0 ? countPerCategory : int.MaxValue))
                    .ToList();

                var ids = diversifiedCourses.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken) ?? new Dictionary<int, CourseRatingSummaryDto>();
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken) ?? new Dictionary<int, int>();

                return await MapSummaryDtosAsync(diversifiedCourses, summaries, enrollmentCounts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting approved courses by categories");
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetApprovedCoursesByCategoryAsync(int categoryId, int count, string? userId = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var fetchCount = count > 0 ? Math.Max(count * 2, 30) : 50;
                var courses = await _courseRepository.GetApprovedCoursesByCategoryAsync(categoryId, fetchCount, cancellationToken);
                var enrolledCourseIds = await GetEnrolledCourseIdsAsync(userId, cancellationToken);

                courses = DiversifyEntitiesByInstructor(courses, enrolledCourseIds);
                if (count > 0)
                {
                    courses = courses.Take(count);
                }

                var ids = courses.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken) ?? new Dictionary<int, CourseRatingSummaryDto>();
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken) ?? new Dictionary<int, int>();

                return await MapSummaryDtosAsync(courses, summaries, enrollmentCounts, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting approved courses for category ID: {CategoryId}", categoryId);
                throw;
            }
        }

        public async Task<IEnumerable<CourseDTO>> GetRecommendedCoursesAsync(string userId, int count = 12, CancellationToken cancellationToken = default)
        {
            try
            {
                _logger.LogInformation("Getting recommended courses for user ID: {UserId} with max count: {Count}", userId, count);

                if (string.IsNullOrEmpty(userId))
                {
                    return Enumerable.Empty<CourseDTO>();
                }

                var enrollments = await _enrollmentRepository.GetUserEnrollmentsAsync(userId, cancellationToken);
                if (enrollments == null || !enrollments.Any())
                {
                    _logger.LogInformation("User {UserId} has no enrollments for recommendations", userId);
                    return Enumerable.Empty<CourseDTO>();
                }

                var enrolledCourseIds = enrollments.Select(e => e.CourseId).ToList();
                var categoryIds = enrollments
                    .Where(e => e.Course != null && e.Course.CategoryId > 0)
                    .Select(e => e.Course!.CategoryId)
                    .Distinct()
                    .ToList();

                if (!categoryIds.Any())
                {
                    _logger.LogInformation("User {UserId} enrollments have no associated categories", userId);
                    return Enumerable.Empty<CourseDTO>();
                }

                var candidateCourses = await _courseRepository.GetRecommendedCoursesAsync(categoryIds, enrolledCourseIds, count, cancellationToken);
                var courseList = candidateCourses?.ToList() ?? new List<Course>();

                if (!courseList.Any())
                {
                    return Enumerable.Empty<CourseDTO>();
                }

                var ids = courseList.Select(c => c.Id).ToList();
                var summaries = await _ratingService.GetCourseRatingSummariesAsync(ids, cancellationToken);
                var enrollmentCounts = await GetEnrollmentCountsAsync(ids, cancellationToken);

                var dtos = await MapSummaryDtosAsync(courseList, summaries, enrollmentCounts, cancellationToken);

                return dtos.OrderByDescending(c => c.AverageRating > 0)
                           .ThenByDescending(c => c.AverageRating)
                           .ThenByDescending(c => c.CreatedAt)
                           .Take(count)
                           .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting recommended courses for user ID: {UserId}", userId);
                throw;
            }
        }

        public async Task<CourseDTO> MapToCourseDTOAsync(
            Course course,
            CancellationToken cancellationToken = default,
            Dictionary<int, CourseRatingSummaryDto>? ratingSummaries = null,
            Dictionary<int, int>? enrollmentCounts = null,
            bool includeCurriculum = true)
        {
            try
            {
                var instructor = course.Instructor ?? await _userManager.FindByIdAsync(course.InstructorId);
                var totalDuration = course.Sections != null && course.Sections.Count > 0
                    ? CalculateTotalDuration(course.Sections)
                    : course.Duration;

                var courseDto = _mapper.Map<CourseDTO>(course);
                courseDto.Duration = totalDuration;
                courseDto.TotalLectures = course.Sections?.Sum(s => s.Lectures?.Count ?? 0) ?? 0;

                CourseRatingSummaryDto? ratingSummary = null;
                if (ratingSummaries != null)
                {
                    ratingSummaries.TryGetValue(course.Id, out ratingSummary);
                }
                else
                {
                    ratingSummary = await _ratingService.GetCourseRatingSummaryAsync(course.Id);
                }

                if (ratingSummary != null)
                {
                    courseDto.AverageRating = ratingSummary.AverageRating;
                    courseDto.TotalRatings = ratingSummary.TotalRatings;
                    courseDto.RatingDistribution = ratingSummary.RatingDistribution;
                }

                if (enrollmentCounts != null)
                {
                    enrollmentCounts.TryGetValue(course.Id, out var batchedCount);
                    courseDto.EnrollmentCount = batchedCount;
                }
                else
                {
                    var enrollments = await _enrollmentRepository.GetAllAsync(e => e.CourseId == course.Id, cancellationToken: cancellationToken);
                    courseDto.EnrollmentCount = enrollments?.Count() ?? 0;
                }

                if (instructor != null)
                {
                    courseDto.InstructorName = instructor.FullName ?? "غير متوفر";
                    courseDto.InstructorAbout = instructor.About ?? "غير متوفر";
                    courseDto.InstructorTitle = instructor.Title ?? "غير متوفر";
                    courseDto.InstructorSubjects = instructor.Subjects ?? new List<string> { "غير متوفر" };
                    courseDto.ProfileImageUrl = instructor.ProfileImageUrl;
                }

                if (includeCurriculum && course.Sections != null)
                {
                    courseDto.Sections = _mapper.Map<List<SectionDTO>>(course.Sections);

                    foreach (var sectionDto in courseDto.Sections)
                    {
                        foreach (var lectureDto in sectionDto.Lectures)
                        {
                            var resources = await _courseRepository.GetLectureResourcesAsync(lectureDto.Id, cancellationToken);
                            lectureDto.Resources = _mapper.Map<List<LectureResourceDTO>>(resources);
                        }
                    }
                }

                return courseDto;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error mapping course to DTO. Course ID: {CourseId}", course.Id);
                throw;
            }
        }

        internal static int CalculateTotalDuration(IEnumerable<Section>? sections)
        {
            if (sections == null || !sections.Any())
                return 0;

            return sections
                .SelectMany(s => s.Lectures ?? new List<Lecture>())
                .Sum(l => l.Duration);
        }

        private async Task<HashSet<int>> GetEnrolledCourseIdsAsync(string? userId, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(userId))
                return new HashSet<int>();

            var userEnrollments = await _enrollmentRepository.GetUserEnrollmentsAsync(userId, cancellationToken);
            return userEnrollments?.Select(e => e.CourseId).ToHashSet() ?? new HashSet<int>();
        }

        private async Task<Dictionary<int, int>> GetEnrollmentCountsAsync(List<int>? courseIds = null, CancellationToken cancellationToken = default)
        {
            var enrollments = (await _enrollmentRepository.GetAllAsync(
                filter: courseIds != null && courseIds.Any() ? e => courseIds.Contains(e.CourseId) : null,
                cancellationToken: cancellationToken))?.ToList() ?? new List<Enrollment>();
            return enrollments
                .GroupBy(e => e.CourseId)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        private async Task<List<CourseDTO>> MapSummaryDtosAsync(
            IEnumerable<Course> courses,
            Dictionary<int, CourseRatingSummaryDto> ratingSummaries,
            Dictionary<int, int> enrollmentCounts,
            CancellationToken cancellationToken = default)
        {
            var dtos = new List<CourseDTO>();
            foreach (var course in courses)
            {
                var dto = await MapToCourseDTOAsync(course, cancellationToken, ratingSummaries, enrollmentCounts, includeCurriculum: false);
                dto.Sections = new List<SectionDTO>();
                dtos.Add(dto);
            }
            return dtos;
        }

        private static IEnumerable<Course> DiversifyEntitiesByInstructor(
            IEnumerable<Course> courses,
            ISet<int>? enrolledCourseIds = null)
        {
            if (courses == null) return Enumerable.Empty<Course>();
            var list = courses as IList<Course> ?? courses.ToList();
            if (list.Count <= 2)
            {
                return enrolledCourseIds != null && enrolledCourseIds.Count > 0
                    ? list.OrderBy(c => enrolledCourseIds.Contains(c.Id) ? 1 : 0).ToList()
                    : list;
            }

            if (enrolledCourseIds != null && enrolledCourseIds.Count > 0)
            {
                var unenrolled = list.Where(c => !enrolledCourseIds.Contains(c.Id)).ToList();
                var enrolled = list.Where(c => enrolledCourseIds.Contains(c.Id)).ToList();
                return InterleaveEntitiesByInstructor(unenrolled)
                    .Concat(InterleaveEntitiesByInstructor(enrolled));
            }

            return InterleaveEntitiesByInstructor(list);
        }

        private static IEnumerable<Course> InterleaveEntitiesByInstructor(IList<Course> list)
        {
            if (list.Count <= 2) return list;

            var groups = list
                .GroupBy(c => !string.IsNullOrWhiteSpace(c.InstructorId)
                    ? c.InstructorId.Trim()
                    : (!string.IsNullOrWhiteSpace(c.Instructor?.FullName) ? c.Instructor.FullName.Trim() : c.Id.ToString()),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => g.ToList())
                .ToList();

            if (groups.Count <= 1) return list;

            var result = new List<Course>(list.Count);
            int maxCount = groups.Max(g => g.Count);

            for (int round = 0; round < maxCount; round++)
            {
                foreach (var group in groups)
                {
                    if (round < group.Count)
                    {
                        result.Add(group[round]);
                    }
                }
            }

            return result;
        }
    }
}
