using EduLab_Domain.Entities;
using System.Linq.Expressions;

namespace EduLab_Domain.IRepository
{
    #region Rating Repository Interface
    /// <summary>
    /// Interface for Rating repository operations
    /// Extends the base IRepository interface with rating-specific methods
    /// </summary>
    public interface IRatingRepository : IRepository<Rating>
    {
        #region Rating-specific Operations
        /// <summary>
        /// Retrieves a user's rating for a specific course
        /// </summary>
        /// <param name="userId">User identifier</param>
        /// <param name="courseId">Course identifier</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>User's rating for the course or null if not found</returns>
        Task<Rating?> GetUserRatingForCourseAsync(string userId, int courseId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves all ratings for a specific course with optional filtering and ordering
        /// </summary>
        /// <param name="courseId">Course identifier</param>
        /// <param name="filter">Additional filter to apply on ratings</param>
        /// <param name="includeProperties">Related properties to include in the query</param>
        /// <param name="isTracking">Whether to enable entity tracking</param>
        /// <param name="orderBy">Ordering function to sort the results</param>
        /// <param name="take">Number of records to take (limit results)</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>List of ratings for the specified course</returns>
        Task<List<Rating>> GetCourseRatingsAsync(
            int courseId,
            Expression<Func<Rating, bool>>? filter = null,
            string? includeProperties = null,
            bool isTracking = false,
            Func<IQueryable<Rating>, IOrderedQueryable<Rating>>? orderBy = null,
            int? take = null,
            CancellationToken cancellationToken = default);

        Task<List<Rating>> GetCourseRatingsPageAsync(int courseId, int skip, int take, CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves rating summary raw data for a specific course (average, total, distribution)
        /// </summary>
        /// <param name="courseId">Course identifier</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Tuple containing AverageRating, TotalRatings, and RatingDistribution</returns>
        Task<(double AverageRating, int TotalRatings, Dictionary<int, int> RatingDistribution)> GetCourseRatingSummaryRawAsync(
            int courseId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves rating summaries for MULTIPLE courses in a single query (batch).
        /// Keyed by course id; courses without ratings are absent from the dictionary.
        /// </summary>
        /// <param name="courseIds">Course identifiers to fetch summaries for</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Dictionary of courseId -> (average, total, distribution)</returns>
        Task<Dictionary<int, (double AverageRating, int TotalRatings, Dictionary<int, int> RatingDistribution)>> GetCourseRatingSummariesAsync(
            List<int> courseIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Checks if a user has already rated a specific course
        /// </summary>
        /// <param name="userId">User identifier</param>
        /// <param name="courseId">Course identifier</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>True if user has rated the course, otherwise false</returns>
        Task<bool> HasUserRatedCourseAsync(string userId, int courseId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Computes average rating per instructor in a single SQL-side GROUP BY aggregation.
        /// </summary>
        Task<Dictionary<string, double>> GetInstructorAverageRatingsAsync(
            List<string> instructorIds,
            CancellationToken cancellationToken = default);
        #endregion
    }
    #endregion
}
