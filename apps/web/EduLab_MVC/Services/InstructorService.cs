using EduLab_MVC.Common;
using EduLab_MVC.Models.DTOs.Instructor;
using EduLab_MVC.Services.ServiceInterfaces;
using Microsoft.Extensions.Caching.Memory;
using Newtonsoft.Json;

namespace EduLab_MVC.Services
{
    /// <summary>
    /// Service for handling instructor-related operations in MVC application
    /// </summary>
    public class InstructorService : IInstructorService
    {
        #region Private Fields

        private readonly IHttpClientFactory _clientFactory;
        private readonly ILogger<InstructorService> _logger;
        private readonly IAuthorizedHttpClientService _httpClientService;
        private readonly IMemoryCache _cache;
        private readonly string _imageBaseUrl;
        private static readonly TimeSpan TopInstructorsCacheDuration = TimeSpan.FromMinutes(10);
        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the <see cref="InstructorService"/> class
        /// </summary>
        /// <param name="clientFactory">HTTP client factory for creating HTTP clients</param>
        /// <param name="logger">Logger for logging operations</param>
        /// <param name="httpClientService">Authorized HTTP client service</param>
        /// <param name="configuration">Configuration instance</param>
        /// <param name="cache">Memory cache instance</param>
        public InstructorService(
            IHttpClientFactory clientFactory,
            ILogger<InstructorService> logger,
            IAuthorizedHttpClientService httpClientService,
            IConfiguration configuration,
            IMemoryCache cache)
        {
            _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClientService = httpClientService ?? throw new ArgumentNullException(nameof(httpClientService));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
            var apiBaseUrl = configuration["ApiBaseUrl"] ?? "";
            _imageBaseUrl = apiBaseUrl.Replace("/api/", "/");
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Retrieves all instructors from the API asynchronously
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>List of all instructors</returns>
        public async Task<List<InstructorDTO>> GetAllInstructorsAsync(CancellationToken cancellationToken = default)
        {
            const string cacheKey = "All_Instructors_List";
            if (_cache.TryGetValue(cacheKey, out List<InstructorDTO>? cached) && cached != null)
            {
                return cached;
            }

            const string methodName = nameof(GetAllInstructorsAsync);
            _logger.LogInformation("Starting {MethodName}", methodName);

            try
            {
                var client = _clientFactory.CreateClient("EduLabAPI");
                var response = await client.GetAsync(ApiEndpoints.Instructors.Base, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync();
                    var instructorList = JsonConvert.DeserializeObject<InstructorListDTO>(content);

                    var instructors = instructorList?.Instructors ?? new List<InstructorDTO>();

                    FixProfileImageUrls(instructors);
                    _logger.LogInformation("Successfully retrieved {Count} instructors", instructors.Count);

                    if (instructors.Any())
                    {
                        _cache.Set(cacheKey, instructors, TimeSpan.FromMinutes(10));
                    }

                    return instructors;
                }

                _logger.LogWarning("Failed to get instructors. Status code: {StatusCode}", response.StatusCode);
                return new List<InstructorDTO>();
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {MethodName} was cancelled", methodName);
                return new List<InstructorDTO>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception occurred while fetching instructors");
                return new List<InstructorDTO>();
            }
        }

        /// <summary>
        /// Retrieves a specific instructor by their ID from the API asynchronously
        /// </summary>
        /// <param name="id">The unique identifier of the instructor</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Instructor details if found, null otherwise</returns>
        public async Task<InstructorDTO?> GetInstructorByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            const string methodName = nameof(GetInstructorByIdAsync);
            _logger.LogInformation("Starting {MethodName} for instructor ID: {InstructorId}", methodName, id);

            if (string.IsNullOrWhiteSpace(id))
            {
                _logger.LogWarning("Invalid instructor ID provided in {MethodName}", methodName);
                return null;
            }

            try
            {
                var client = _clientFactory.CreateClient("EduLabAPI");
                var response = await client.GetAsync($"{ApiEndpoints.Instructors.Base}/{id}", cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync();
                    var instructor = JsonConvert.DeserializeObject<InstructorDTO>(content);

                    if (instructor != null && !string.IsNullOrEmpty(instructor.ProfileImageUrl) && !instructor.ProfileImageUrl.StartsWith("https"))
                    {
                        instructor.ProfileImageUrl = _imageBaseUrl + instructor.ProfileImageUrl;
                    }

                    _logger.LogInformation("Successfully retrieved instructor with ID: {InstructorId}", id);
                    return instructor;
                }

                _logger.LogWarning("Failed to get instructor {InstructorId}. Status code: {StatusCode}", id, response.StatusCode);
                return null;
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {MethodName} was cancelled for instructor ID: {InstructorId}", methodName, id);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception occurred while fetching instructor {InstructorId}", id);
                return null;
            }
        }

        /// <summary>
        /// Retrieves top instructors from the API asynchronously
        /// </summary>
        /// <param name="count">Number of top instructors to retrieve</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>List of top instructors</returns>
        public async Task<List<InstructorDTO>> GetTopInstructorsAsync(int count = 4, CancellationToken cancellationToken = default)
        {
            var (instructors, _) = await GetTopInstructorsWithStatusAsync(count, cancellationToken);
            return instructors;
        }

        /// <inheritdoc />
        public async Task<(List<InstructorDTO> Instructors, bool IsError)> GetTopInstructorsWithStatusAsync(int count = 4, CancellationToken cancellationToken = default)
        {
            if (count <= 0)
            {
                return (new List<InstructorDTO>(), false);
            }

            var cacheKey = $"Mvc_Top_Instructors_{count}";
            if (_cache.TryGetValue(cacheKey, out List<InstructorDTO>? cachedInstructors) && cachedInstructors != null)
            {
                return (cachedInstructors, false);
            }

            const string methodName = nameof(GetTopInstructorsWithStatusAsync);
            _logger.LogInformation("Starting {MethodName} for {Count} instructors", methodName, count);

            try
            {
                var client = _clientFactory.CreateClient("EduLabAPI");
                var response = await client.GetAsync($"{ApiEndpoints.Instructors.Top}/{count}", cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cancellationToken);
                    var instructors = JsonConvert.DeserializeObject<List<InstructorDTO>>(content) ?? new List<InstructorDTO>();

                    FixProfileImageUrls(instructors);
                    _logger.LogInformation("Successfully retrieved {Count} top instructors", instructors.Count);
                    _cache.Set(cacheKey, instructors, TopInstructorsCacheDuration);
                    return (instructors, false);
                }

                _logger.LogWarning("Failed to get top instructors. Status code: {StatusCode}", response.StatusCode);
                return (new List<InstructorDTO>(), true);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Operation {MethodName} was cancelled by caller for count: {Count}", methodName, count);
                return (new List<InstructorDTO>(), true);
            }
            catch (TaskCanceledException ex)
            {
                _logger.LogWarning(ex, "Timeout occurred while fetching top instructors for count: {Count}", count);
                return (new List<InstructorDTO>(), true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception occurred while fetching top instructors");
                return (new List<InstructorDTO>(), true);
            }
        }

        /// <summary>
        /// Retrieves all ratings/reviews for the current instructor's courses
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Instructor ratings with aggregated stats</returns>
        public async Task<InstructorRatingsDTO> GetInstructorRatingsAsync(CancellationToken cancellationToken = default)
        {
            const string methodName = nameof(GetInstructorRatingsAsync);
            _logger.LogInformation("Starting {MethodName}", methodName);

            try
            {
                var client = _httpClientService.CreateClient();
                var response = await client.GetAsync(ApiEndpoints.Instructors.Ratings, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cancellationToken);
                    var result = JsonConvert.DeserializeObject<InstructorRatingsDTO>(content) ?? new InstructorRatingsDTO();

                    foreach (var review in result.Reviews)
                    {
                        if (!string.IsNullOrEmpty(review.StudentAvatar) && !review.StudentAvatar.StartsWith("https", StringComparison.OrdinalIgnoreCase))
                        {
                            review.StudentAvatar = _imageBaseUrl + review.StudentAvatar;
                        }

                        review.TimeAgo = Common.TimeAgoHelper.GetTimeAgo(review.CreatedAt);
                    }

                    _logger.LogInformation("Successfully retrieved {Count} instructor ratings", result.Reviews?.Count ?? 0);
                    return result;
                }

                _logger.LogWarning("Failed to get instructor ratings. Status code: {StatusCode}", response.StatusCode);
                return new InstructorRatingsDTO();
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {MethodName} was cancelled", methodName);
                return new InstructorRatingsDTO();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception occurred while fetching instructor ratings");
                return new InstructorRatingsDTO();
            }
        }

        /// <summary>
        /// Retrieves ratings/reviews for a specific instructor's courses (public, no auth required)
        /// </summary>
        /// <param name="instructorId">The instructor user ID</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Instructor ratings with aggregated stats</returns>
        public async Task<InstructorRatingsDTO> GetInstructorRatingsByInstructorIdAsync(string instructorId, CancellationToken cancellationToken = default)
        {
            const string methodName = nameof(GetInstructorRatingsByInstructorIdAsync);
            _logger.LogInformation("Starting {MethodName} for Instructor: {InstructorId}", methodName, instructorId);

            try
            {
                if (string.IsNullOrWhiteSpace(instructorId))
                {
                    return new InstructorRatingsDTO();
                }

                var client = _clientFactory.CreateClient("EduLabAPI");
                var response = await client.GetAsync($"{ApiEndpoints.Instructors.Ratings}/{instructorId}", cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    var content = await response.Content.ReadAsStringAsync(cancellationToken);
                    var result = JsonConvert.DeserializeObject<InstructorRatingsDTO>(content) ?? new InstructorRatingsDTO();

                    foreach (var review in result.Reviews)
                    {
                        if (!string.IsNullOrEmpty(review.StudentAvatar) && !review.StudentAvatar.StartsWith("https", StringComparison.OrdinalIgnoreCase))
                        {
                            review.StudentAvatar = _imageBaseUrl + review.StudentAvatar;
                        }

                        review.TimeAgo = Common.TimeAgoHelper.GetTimeAgo(review.CreatedAt);
                    }

                    _logger.LogInformation("Successfully retrieved {Count} ratings for Instructor: {InstructorId}", result.Reviews?.Count ?? 0, instructorId);
                    return result;
                }

                _logger.LogWarning("Failed to get instructor ratings for {InstructorId}. Status code: {StatusCode}", instructorId, response.StatusCode);
                return new InstructorRatingsDTO();
            }
            catch (OperationCanceledException)
            {
                _logger.LogWarning("Operation {MethodName} was cancelled", methodName);
                return new InstructorRatingsDTO();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception occurred while fetching instructor ratings for {InstructorId}", instructorId);
                return new InstructorRatingsDTO();
            }
        }

        #endregion

        /// <summary>
        /// Fixes profile image URLs by adding the base URL if needed
        /// </summary>
        /// <param name="instructors">List of instructors to fix URLs for</param>
        private void FixProfileImageUrls(IEnumerable<InstructorDTO> instructors)
        {
            foreach (var instructor in instructors)
            {
                if (!string.IsNullOrEmpty(instructor.ProfileImageUrl) && !instructor.ProfileImageUrl.StartsWith("https"))
                {
                    instructor.ProfileImageUrl = _imageBaseUrl + instructor.ProfileImageUrl;
                }
            }
        }
    }
}