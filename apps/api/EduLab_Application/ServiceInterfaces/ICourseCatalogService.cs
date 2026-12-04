using EduLab_Application.DTOs.Course;
using EduLab_Application.DTOs.Lecture;
using EduLab_Application.DTOs.Rating;
using EduLab_Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.ServiceInterfaces
{
    /// <summary>
    /// Focused application service for course catalog queries, discovery, recommendations, and DTO enrichment.
    /// </summary>
    public interface ICourseCatalogService
    {
        Task<List<LectureResourceDTO>> GetLectureResourcesAsync(int lectureId, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetAllCoursesAsync(CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetFeaturedCoursesAsync(int count = 8, string? userId = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetNewCoursesAsync(int count = 8, string? userId = null, CancellationToken cancellationToken = default);
        Task<CourseDTO?> GetCourseByIdAsync(int id, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetInstructorCoursesAsync(string instructorId, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetLatestInstructorCoursesAsync(string instructorId, int? count = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetCoursesWithCategoryAsync(int categoryId, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetApprovedCoursesByInstructorAsync(string instructorId, int count, string? userId = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetApprovedCoursesByCategoriesAsync(List<int> categoryIds, int countPerCategory, string? userId = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetApprovedCoursesByCategoryAsync(int categoryId, int count, string? userId = null, CancellationToken cancellationToken = default);
        Task<IEnumerable<CourseDTO>> GetRecommendedCoursesAsync(string userId, int count = 12, CancellationToken cancellationToken = default);

        Task<CourseDTO> MapToCourseDTOAsync(
            Course course,
            CancellationToken cancellationToken = default,
            Dictionary<int, CourseRatingSummaryDto>? ratingSummaries = null,
            Dictionary<int, int>? enrollmentCounts = null,
            bool includeCurriculum = true);
    }
}
