using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Dashboard;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Service implementation for dashboard analytics operations
    /// </summary>
    public class DashboardService : IDashboardService
    {
        private readonly IRepository<Course> _courseRepository;
        private readonly IRepository<Enrollment> _enrollmentRepository;
        private readonly IRepository<Payment> _paymentRepository;
        private readonly IRepository<Rating> _ratingRepository;
        private readonly IRepository<Category> _categoryRepository;
        private readonly IRepository<CourseProgress> _courseProgressRepository;
        private readonly IRepository<Notification> _notificationRepository;
        private readonly IRepository<ApplicationUser> _userRepository;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<DashboardService> _logger;
        private readonly IMemoryCache? _cache;
        private const string PublicStatsCacheKey = "Api_PublicStats";
        private static readonly TimeSpan PublicStatsCacheDuration = TimeSpan.FromMinutes(15);

        public DashboardService(
            IRepository<Course> courseRepository,
            IRepository<Enrollment> enrollmentRepository,
            IRepository<Payment> paymentRepository,
            IRepository<Rating> ratingRepository,
            IRepository<Category> categoryRepository,
            IRepository<CourseProgress> courseProgressRepository,
            IRepository<Notification> notificationRepository,
            IRepository<ApplicationUser> userRepository,
            UserManager<ApplicationUser> userManager,
            ILogger<DashboardService> logger,
            IMemoryCache? cache = null)
        {
            _courseRepository = courseRepository;
            _enrollmentRepository = enrollmentRepository;
            _paymentRepository = paymentRepository;
            _ratingRepository = ratingRepository;
            _categoryRepository = categoryRepository;
            _courseProgressRepository = courseProgressRepository;
            _notificationRepository = notificationRepository;
            _userRepository = userRepository;
            _userManager = userManager;
            _logger = logger;
            _cache = cache;
        }

        #region Admin Dashboard

        /// <summary>
        /// Retrieves the aggregated statistics for the admin dashboard
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Admin dashboard data</returns>
        public async Task<AdminDashboardDto> GetAdminDashboardAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var thirtyDaysAgo = now.AddDays(-30);
            var sixtyDaysAgo = now.AddDays(-60);
            var yearStart = new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var seriesFloor = now.AddDays(-28) < yearStart ? now.AddDays(-28) : yearStart;

            var last24h = now.AddHours(-24);
            var last48h = now.AddHours(-48);

            var userStats = (await _userRepository.QueryAsync(q => q
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    Total = g.Count(),
                    ThisMonth = g.Sum(u => u.CreatedAt >= thirtyDaysAgo ? 1 : 0),
                    PrevMonth = g.Sum(u => u.CreatedAt >= sixtyDaysAgo && u.CreatedAt < thirtyDaysAgo ? 1 : 0)
                }), cancellationToken: cancellationToken)).FirstOrDefault();
            var totalUsers = userStats?.Total ?? 0;
            var usersThisMonth = userStats?.ThisMonth ?? 0;
            var usersPrevMonth = userStats?.PrevMonth ?? 0;

            var courseStats = (await _courseRepository.QueryAsync(
                q => q.GroupBy(_ => 1)
                      .Select(g => new
                      {
                          Total = g.Count(),
                          ThisMonth = g.Sum(c => c.CreatedAt >= thirtyDaysAgo ? 1 : 0),
                          PrevMonth = g.Sum(c => c.CreatedAt >= sixtyDaysAgo && c.CreatedAt < thirtyDaysAgo ? 1 : 0)
                      }),
                cancellationToken: cancellationToken)).FirstOrDefault();
            var totalCourses = courseStats?.Total ?? 0;
            var coursesThisMonth = courseStats?.ThisMonth ?? 0;
            var coursesPrevMonth = courseStats?.PrevMonth ?? 0;

            var enrollmentStats = (await _enrollmentRepository.QueryAsync(
                q => q.GroupBy(_ => 1)
                      .Select(g => new
                      {
                          ActiveStudents = g.Select(e => e.UserId).Distinct().Count(),
                          Last24h = g.Sum(e => e.EnrolledAt >= last24h ? 1 : 0),
                          Prev24h = g.Sum(e => e.EnrolledAt >= last48h && e.EnrolledAt < last24h ? 1 : 0)
                      }),
                cancellationToken: cancellationToken)).FirstOrDefault();
            var activeStudents = enrollmentStats?.ActiveStudents ?? 0;
            var studentsLast24h = enrollmentStats?.Last24h ?? 0;
            var studentsPrev24h = enrollmentStats?.Prev24h ?? 0;

            var revenueStats = (await ExecuteWithRefundedAmountFallbackAsync(
                includeRefundedAmount => _paymentRepository.QueryAsync(
                    q => q.Where(p =>
                            p.Status == SD.PaymentStatusCompleted || p.Status == SD.PaymentStatusSucceeded || p.Status == SD.PaymentStatusPaid ||
                            p.Status == "completed" || p.Status == "succeeded" || p.Status == "paid" || p.Status == "partially_refunded" ||
                            p.Status == "Completed" || p.Status == "Succeeded" || p.Status == "Paid" || p.Status == "PartiallyRefunded" ||
                            p.Status == "مكتمل")
                          .GroupBy(_ => 1)
                          .Select(g => new
                          {
                              Total = g.Sum(p => includeRefundedAmount ? (p.Amount - p.RefundedAmount) : p.Amount),
                              ThisMonth = g.Sum(p => p.PaidAt >= thirtyDaysAgo ? (includeRefundedAmount ? (p.Amount - p.RefundedAmount) : p.Amount) : 0m),
                              PrevMonth = g.Sum(p => p.PaidAt >= sixtyDaysAgo && p.PaidAt < thirtyDaysAgo ? (includeRefundedAmount ? (p.Amount - p.RefundedAmount) : p.Amount) : 0m)
                          }),
                    cancellationToken: cancellationToken))).FirstOrDefault();
            var totalRevenue = revenueStats?.Total ?? 0m;
            var revenueThisMonth = revenueStats?.ThisMonth ?? 0m;
            var revenuePrevMonth = revenueStats?.PrevMonth ?? 0m;

            var enrollmentDates = await _enrollmentRepository.QueryAsync(
                q => q.Where(e => e.EnrolledAt >= seriesFloor).Select(e => e.EnrolledAt),
                cancellationToken: cancellationToken);

            var categoryGroups = await _courseRepository.QueryAsync(
                q => q.Where(c => c.Category != null)
                      .GroupBy(c => new { c.CategoryId, c.Category.Category_Name })
                      .Select(g => new CategoryDistributionDto
                      {
                          Name = g.Key.Category_Name,
                          Count = g.Count(),
                          Percentage = totalCourses == 0 ? 0 : Math.Round(g.Count() * 100.0 / totalCourses, 1)
                      })
                      .OrderByDescending(c => c.Count)
                      .Take(6),
                cancellationToken: cancellationToken);

            var latestEnrollmentsRaw = await _enrollmentRepository.QueryAsync(
                q => q.OrderByDescending(e => e.EnrolledAt)
                      .Take(5)
                      .Select(e => new
                      {
                          StudentName = e.User != null ? e.User.FullName : "—",
                          CourseTitle = e.Course != null ? e.Course.Title : "—",
                          e.EnrolledAt,
                          e.UserId,
                          e.CourseId
                      }),
                cancellationToken: cancellationToken);

            var latestCourseIds = latestEnrollmentsRaw.Select(e => e.CourseId).Distinct().ToList();
            var latestUserIds = latestEnrollmentsRaw.Select(e => e.UserId).Distinct().ToList();
            var completedPairs = latestEnrollmentsRaw.Count == 0
                ? new List<(string UserId, int CourseId)>()
                : (await _paymentRepository.QueryAsync(
                    q => q.Where(p => latestUserIds.Contains(p.UserId) && latestCourseIds.Contains(p.CourseId) &&
                                      (p.Status == SD.PaymentStatusCompleted || p.Status == SD.PaymentStatusSucceeded || p.Status == SD.PaymentStatusPaid ||
                                       p.Status == "completed" || p.Status == "succeeded" || p.Status == "paid" || p.Status == "partially_refunded" ||
                                       p.Status == "Completed" || p.Status == "Succeeded" || p.Status == "Paid" || p.Status == "PartiallyRefunded" ||
                                       p.Status == "مكتمل"))
                          .Select(p => new { p.UserId, p.CourseId }),
                    cancellationToken: cancellationToken))
                    .Select(x => (x.UserId, x.CourseId))
                    .ToList();
            var completedPairSet = completedPairs.ToHashSet();

            var latestCourseActivities = await _courseRepository.QueryAsync(
                q => q.OrderByDescending(c => c.CreatedAt)
                      .Take(3)
                      .Select(c => new DashboardActivityDto
                      {
                          Type = "CourseAdded",
                          ActorName = c.Instructor != null ? c.Instructor.FullName : "—",
                          CourseTitle = c.Title,
                          CreatedAt = c.CreatedAt
                      }),
                cancellationToken: cancellationToken);

            var latestEnrollmentActivities = latestEnrollmentsRaw
                .Take(3)
                .Select(e => new DashboardActivityDto
                {
                    Type = "Enrollment",
                    ActorName = e.StudentName ?? "—",
                    CourseTitle = e.CourseTitle ?? "—",
                    CreatedAt = e.EnrolledAt
                });

            var latestRatingActivities = await _ratingRepository.QueryAsync(
                q => q.OrderByDescending(r => r.CreatedAt)
                      .Take(3)
                      .Select(r => new DashboardActivityDto
                      {
                          Type = "Rating",
                          ActorName = r.User != null ? r.User.FullName : "—",
                          CourseTitle = r.Course != null ? r.Course.Title : "—",
                          RatingValue = r.Value,
                          CreatedAt = r.CreatedAt
                      }),
                cancellationToken: cancellationToken);

            return new AdminDashboardDto
            {
                TotalUsers = totalUsers,
                UsersGrowthPercent = CalcPercentChange(usersThisMonth, usersPrevMonth),
                TotalCourses = totalCourses,
                CoursesGrowthPercent = CalcPercentChange(coursesThisMonth, coursesPrevMonth),
                ActiveStudents = activeStudents,
                StudentsGrowthPercent = CalcPercentChange(studentsLast24h, studentsPrev24h),
                TotalRevenue = totalRevenue,
                RevenueGrowthPercent = CalcPercentChange((double)revenueThisMonth, (double)revenuePrevMonth),
                MonthlyEnrollments = BuildWeeklySeries(enrollmentDates, now, 4),
                YearlyEnrollments = BuildMonthlyCountSeries(enrollmentDates, now.Year),
                CategoryDistribution = categoryGroups,
                LatestEnrollments = latestEnrollmentsRaw.Select(e => new LatestEnrollmentDto
                {
                    StudentName = e.StudentName ?? "—",
                    CourseTitle = e.CourseTitle ?? "—",
                    EnrolledAt = e.EnrolledAt,
                    Status = completedPairSet.Contains((e.UserId, e.CourseId)) ? "completed" : "processing"
                }).ToList(),
                RecentActivities = latestCourseActivities
                    .Concat(latestEnrollmentActivities)
                    .Concat(latestRatingActivities)
                    .OrderByDescending(a => a.CreatedAt)
                    .Take(6)
                    .ToList()
            };
        }

        #endregion

        #region Instructor Dashboard

        /// <summary>
        /// Retrieves the aggregated statistics for the instructor dashboard
        /// </summary>
        /// <param name="instructorId">Unique identifier of the instructor</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Instructor dashboard data</returns>
        public async Task<InstructorDashboardDto> GetInstructorDashboardAsync(string instructorId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(instructorId))
                throw new ArgumentException("Instructor ID cannot be null or empty", nameof(instructorId));

            var now = DateTime.UtcNow;

            var courses = await _courseRepository.QueryAsync(
                q => q.Where(c => c.InstructorId == instructorId)
                      .Select(c => new { c.Id, c.Title, c.CreatedAt }),
                cancellationToken: cancellationToken);

            var courseIds = courses.Select(c => c.Id).ToList();

            var enrollments = courseIds.Count == 0
                ? new List<EnrollmentSummaryRow>()
                : await _enrollmentRepository.QueryAsync(
                    q => q.Where(e => courseIds.Contains(e.CourseId))
                          .Select(e => new EnrollmentSummaryRow(
                              e.Id, e.CourseId, e.UserId, e.EnrolledAt,
                              e.User != null ? e.User.FullName : "—",
                              e.Course != null ? e.Course.Title : "—")),
                    cancellationToken: cancellationToken);

            var payments = courseIds.Count == 0
                ? new List<PaymentSummaryRow>()
                : await ExecuteWithRefundedAmountFallbackAsync(
                    includeRefundedAmount => _paymentRepository.QueryAsync(
                        q => q.Where(p => courseIds.Contains(p.CourseId) &&
                                          (p.Status == SD.PaymentStatusCompleted || p.Status == SD.PaymentStatusSucceeded || p.Status == SD.PaymentStatusPaid ||
                                           p.Status == "completed" || p.Status == "succeeded" || p.Status == "paid" || p.Status == "partially_refunded" ||
                                           p.Status == "Completed" || p.Status == "Succeeded" || p.Status == "Paid" || p.Status == "PartiallyRefunded" ||
                                           p.Status == "مكتمل"))
                              .Select(p => new PaymentSummaryRow(p.CourseId, p.PaidAt, includeRefundedAmount ? (p.Amount - p.RefundedAmount) : p.Amount)),
                        cancellationToken: cancellationToken));

            var ratings = courseIds.Count == 0
                ? new List<RatingSummaryRow>()
                : await _ratingRepository.QueryAsync(
                    q => q.Where(r => courseIds.Contains(r.CourseId))
                          .Select(r => new RatingSummaryRow(
                              r.Value, r.CreatedAt,
                              r.User != null ? r.User.FullName : "—",
                              r.Course != null ? r.Course.Title : "—")),
                    cancellationToken: cancellationToken);

            var enrollmentIdsList = enrollments.Select(e => e.Id).ToList();
            var progress = enrollmentIdsList.Count == 0
                ? new List<ProgressSummaryRow>()
                : await _courseProgressRepository.QueryAsync(
                    q => q.Where(p => enrollmentIdsList.Contains(p.EnrollmentId))
                          .Select(p => new ProgressSummaryRow(
                              p.EnrollmentId, p.LectureId, p.IsCompleted,
                              p.Lecture != null ? p.Lecture.Title : "—",
                              p.Lecture != null ? p.Lecture.Duration : 0)),
                    cancellationToken: cancellationToken);

            var dto = new InstructorDashboardDto
            {
                CoursesCount = courses.Count,
                StudentsCount = enrollments.Select(e => e.UserId).Distinct().Count(),
                TotalEnrollments = enrollments.Count,
                TotalEarnings = payments.Sum(p => p.NetAmount),
                AverageRating = ratings.Count > 0 ? Math.Round(ratings.Average(r => r.Value), 1) : 0,
                CompletionRate = progress.Count == 0 ? 0 : Math.Round(progress.Count(p => p.IsCompleted) * 100.0 / progress.Count, 1),
                PositiveRatingPercent = ratings.Count > 0
                    ? Math.Round(ratings.Count(r => r.Value >= 4) * 100.0 / ratings.Count, 1)
                    : 0
            };

            var instructor = await _userManager.FindByIdAsync(instructorId);
            if (instructor != null)
            {
                dto.InstructorName = instructor.FullName;
                dto.ProfileImageUrl = instructor.ProfileImageUrl;
                dto.MemberSince = instructor.CreatedAt;
            }

            dto.MonthlyRegistrations = BuildMonthlyCountSeries(enrollments.Select(e => e.EnrolledAt).ToList(), now.Year);
            dto.MonthlyRevenue = BuildMonthlyRevenueSeries(
                payments.Select(p => new KeyValuePair<DateTime, decimal>(p.PaidAt, p.NetAmount)).ToList(), now.Year);

            var progressByEnrollment = progress.GroupBy(p => p.EnrollmentId).ToDictionary(g => g.Key, g => g.ToList());
            dto.CoursePerformance = courses
                .Select(c =>
                {
                    var cEnrolls = enrollments.Where(e => e.CourseId == c.Id).ToList();
                    var cProg = cEnrolls.SelectMany(e => progressByEnrollment.TryGetValue(e.Id, out var list) ? list : Enumerable.Empty<ProgressSummaryRow>()).ToList();
                    var compRate = cProg.Count == 0 ? 0 : Math.Round(cProg.Count(p => p.IsCompleted) * 100.0 / cProg.Count, 1);
                    return new CoursePerformanceDto
                    {
                        CourseTitle = c.Title,
                        Students = cEnrolls.Count,
                        Revenue = payments.Where(p => p.CourseId == c.Id).Sum(p => p.NetAmount),
                        CompletionRate = compRate
                    };
                })
                .OrderByDescending(cp => cp.Students)
                .Take(5)
                .ToList();

            dto.TopLectures = progress
                .Where(p => p.IsCompleted)
                .GroupBy(p => new { p.LectureId, p.LectureTitle, p.Duration })
                .Select(g => new LecturePerformanceDto
                {
                    LectureTitle = g.Key.LectureTitle,
                    CompletionCount = g.Count(),
                    Duration = g.Key.Duration
                })
                .OrderByDescending(l => l.CompletionCount)
                .Take(6)
                .ToList();

            var activities = new List<DashboardActivityDto>();
            activities.AddRange(courses.OrderByDescending(c => c.CreatedAt).Take(2).Select(c => new DashboardActivityDto
            {
                Type = "CourseAdded", ActorName = null, CourseTitle = c.Title, CreatedAt = c.CreatedAt
            }));
            activities.AddRange(enrollments.OrderByDescending(e => e.EnrolledAt).Take(3).Select(e => new DashboardActivityDto
            {
                Type = "Enrollment", ActorName = e.StudentName ?? "—", CourseTitle = e.CourseTitle ?? "—", CreatedAt = e.EnrolledAt
            }));
            activities.AddRange(ratings.OrderByDescending(r => r.CreatedAt).Take(3).Select(r => new DashboardActivityDto
            {
                Type = "Rating", ActorName = r.UserName ?? "—", CourseTitle = r.CourseTitle ?? "—", RatingValue = r.Value, CreatedAt = r.CreatedAt
            }));
            dto.RecentActivities = activities.OrderByDescending(a => a.CreatedAt).Take(5).ToList();

            var notifications = await _notificationRepository.GetAllAsync(
                filter: n => n.UserId == instructorId,
                orderBy: q => q.OrderByDescending(n => n.CreatedAt),
                take: 5,
                cancellationToken: cancellationToken);

            dto.Notifications = notifications
                .Select(n => new InstructorNotificationItemDto
                {
                    Title = n.Title,
                    Message = n.Message,
                    CreatedAt = n.CreatedAt,
                    IsRead = n.Status == NotificationStatus.Read,
                    TitleKey = n.TitleKey,
                    MessageKey = n.MessageKey,
                    Parameters = n.Parameters
                })
                .ToList();

            return dto;
        }

        private sealed record EnrollmentSummaryRow(int Id, int CourseId, string UserId, DateTime EnrolledAt, string? StudentName, string? CourseTitle);
        private sealed record PaymentSummaryRow(int CourseId, DateTime PaidAt, decimal NetAmount);
        private sealed record RatingSummaryRow(int Value, DateTime CreatedAt, string? UserName, string? CourseTitle);
        private sealed record ProgressSummaryRow(int EnrollmentId, int LectureId, bool IsCompleted, string LectureTitle, int Duration);

        #endregion

        #region Instructor Revenue

        /// <summary>
        /// Retrieves the revenue statistics of an instructor for a given period
        /// </summary>
        /// <param name="instructorId">Unique identifier of the instructor</param>
        /// <param name="period">Time period for the revenue report</param>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Instructor revenue data</returns>
        public async Task<InstructorRevenueDto> GetInstructorRevenueAsync(string instructorId, string period, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(instructorId))
                throw new ArgumentException("Instructor ID cannot be null or empty", nameof(instructorId));

            var now = DateTime.UtcNow;
            var (periodStart, periodEnd, previousStart, previousEnd) = ResolvePeriod(period ?? "month", now);

            var courses = await _courseRepository.QueryAsync(
                q => q.Where(c => c.InstructorId == instructorId)
                      .Select(c => new { c.Id, c.Title, c.Price }),
                cancellationToken: cancellationToken);
            var courseIds = courses.Select(c => c.Id).ToList();

            var dto = new InstructorRevenueDto();
            if (courseIds.Count == 0)
            {
                dto.MonthlyRevenueSeries = BuildMonthlyRevenueSeries(new List<KeyValuePair<DateTime, decimal>>(), now.Year);
                dto.MonthlySalesSeries = BuildMonthlyCountSeries(new List<DateTime>(), now.Year);
                return dto;
            }

            var instructorEnrollments = await _enrollmentRepository.QueryAsync(
                q => q.Where(e => courseIds.Contains(e.CourseId))
                      .Select(e => new { e.CourseId, e.UserId, e.EnrolledAt }),
                cancellationToken: cancellationToken);

            var instructorPayments = await ExecuteWithRefundedAmountFallbackAsync(
                includeRefundedAmount => _paymentRepository.QueryAsync(
                    q => q.Where(p => courseIds.Contains(p.CourseId))
                          .Select(p => new
                          {
                              p.CourseId,
                              p.PaidAt,
                              p.CreatedAt,
                              p.Amount,
                              RefundedAmount = includeRefundedAmount ? p.RefundedAmount : 0m,
                              p.Status,
                              StudentName = p.User != null ? p.User.FullName : null,
                              CourseTitle = p.Course != null ? p.Course.Title : null
                          }),
                    cancellationToken: cancellationToken));
            var completedPayments = instructorPayments.Where(p => IsCompletedPayment(p.Status)).ToList();

            // Period-scoped stats
            var periodPayments = completedPayments.Where(p => p.PaidAt >= periodStart && p.PaidAt < periodEnd).ToList();
            var previousPayments = completedPayments.Where(p => p.PaidAt >= previousStart && p.PaidAt < previousEnd).ToList();

            dto.TotalRevenue = periodPayments.Sum(p => p.Amount - p.RefundedAmount);
            dto.RevenueChangePercent = CalcPercentChange(
                (double)periodPayments.Sum(p => p.Amount - p.RefundedAmount),
                (double)previousPayments.Sum(p => p.Amount - p.RefundedAmount));

            dto.TotalSales = periodPayments.Count;
            dto.SalesChangePercent = CalcPercentChange(periodPayments.Count, previousPayments.Count);

            dto.AvgCoursePrice = courses.Any() ? Math.Round(courses.Average(c => c.Price), 0) : 0;

            var newStudentsIds = instructorEnrollments
                .Where(e => e.EnrolledAt >= periodStart && e.EnrolledAt < periodEnd)
                .Select(e => e.UserId).Distinct().ToList();
            var prevStudentsIds = instructorEnrollments
                .Where(e => e.EnrolledAt >= previousStart && e.EnrolledAt < previousEnd)
                .Select(e => e.UserId).Distinct().ToList();
            dto.NewStudents = newStudentsIds.Count;
            dto.NewStudentsChangePercent = CalcPercentChange(newStudentsIds.Count, prevStudentsIds.Count);

            // 12-month series (current year)
            dto.MonthlyRevenueSeries = BuildMonthlyRevenueSeries(completedPayments.Select(p => new KeyValuePair<DateTime, decimal>(p.PaidAt, p.Amount - p.RefundedAmount)).ToList(), now.Year);
            dto.MonthlySalesSeries = BuildMonthlyCountSeries(completedPayments.Select(p => p.PaidAt).ToList(), now.Year);

            // Top courses by revenue
            dto.TopCourses = courses
                .Select(c => new RevenueTopCourseDto
                {
                    CourseTitle = c.Title,
                    Students = instructorEnrollments.Count(e => e.CourseId == c.Id),
                    Revenue = completedPayments.Where(p => p.CourseId == c.Id).Sum(p => p.Amount - p.RefundedAmount)
                })
                .Where(c => c.Revenue > 0 || c.Students > 0)
                .OrderByDescending(c => c.Revenue)
                .Take(5)
                .ToList();

            // Recent transactions (last 10 payments)
            dto.RecentTransactions = instructorPayments
                .OrderByDescending(p => p.PaidAt)
                .ThenByDescending(p => p.CreatedAt)
                .Take(10)
                .Select(p => new RevenueTransactionDto
                {
                    StudentName = p.StudentName ?? "—",
                    CourseTitle = p.CourseTitle ?? "—",
                    Amount = p.Amount,
                    Date = p.PaidAt,
                    Status = p.Status ?? "pending"
                })
                .ToList();

            // Payout summary
            dto.PayoutDue = completedPayments.Sum(p => p.Amount - p.RefundedAmount);
            dto.PayoutPending = instructorPayments
                .Where(p => !IsCompletedPayment(p.Status) && !IsRefundedPayment(p.Status))
                .Sum(p => p.Amount);

            dto.LastPayments = completedPayments
                .OrderByDescending(p => p.PaidAt)
                .Take(3)
                .Select(p => new RevenuePaymentDto { Date = p.PaidAt, Amount = p.Amount - p.RefundedAmount })
                .ToList();

            return dto;
        }

        #endregion

        #region Public Stats

        /// <summary>
        /// Retrieves the public platform statistics shown on the landing page
        /// </summary>
        /// <param name="cancellationToken">Cancellation token to cancel the operation</param>
        /// <returns>Site statistics data</returns>
        public async Task<SiteStatsDto> GetPublicStatsAsync(CancellationToken cancellationToken = default)
        {
            if (_cache != null && _cache.TryGetValue(PublicStatsCacheKey, out SiteStatsDto? cachedStats) && cachedStats != null)
            {
                return cachedStats;
            }

            var dto = new SiteStatsDto();

            try
            {
                dto.StudentsCount = await _userRepository.CountAsync(cancellationToken: cancellationToken);
                dto.CoursesCount = await _courseRepository.CountAsync(cancellationToken: cancellationToken);
                dto.InstructorsCount = await _courseRepository.DistinctCountAsync(c => c.InstructorId, cancellationToken: cancellationToken);

                var avgRows = await _ratingRepository.QueryAsync(
                    q => q.GroupBy(_ => 1).Select(g => new { Avg = g.Average(r => (double)r.Value) }),
                    cancellationToken: cancellationToken);
                dto.SatisfactionPercent = avgRows.Count > 0
                    ? Math.Round(avgRows[0].Avg / 5.0 * 100, 1)
                    : 0;

                _cache?.Set(PublicStatsCacheKey, dto, new MemoryCacheEntryOptions
                {
                    Size = 1,
                    AbsoluteExpirationRelativeToNow = PublicStatsCacheDuration
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error computing public site stats");
            }

            return dto;
        }

        #endregion

        #region Helpers

        private static bool IsCompletedPayment(string status)
        {
            return string.Equals(status, SD.PaymentStatusCompleted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, SD.PaymentStatusSucceeded, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, SD.PaymentStatusPaid, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRefundedPayment(string status)
        {
            return string.Equals(status, SD.PaymentStatusRefunded, StringComparison.OrdinalIgnoreCase);
        }

        private static double CalcPercentChange(double current, double previous)
        {
            if (previous <= 0)
                return current > 0 ? 100 : 0;
            return Math.Round((current - previous) / previous * 100, 1);
        }

        private static List<int> BuildWeeklySeries(List<DateTime> dates, DateTime now, int weeks)
        {
            var series = new List<int>();
            for (int w = weeks - 1; w >= 0; w--)
            {
                var start = now.AddDays(-7 * (w + 1));
                var end = now.AddDays(-7 * w);
                series.Add(dates.Count(d => d >= start && d < end));
            }
            return series;
        }

        private static List<int> BuildMonthlyCountSeries(List<DateTime> dates, int year)
        {
            var series = new List<int>();
            for (int m = 1; m <= 12; m++)
            {
                series.Add(dates.Count(d => d.Year == year && d.Month == m));
            }
            return series;
        }

        private static List<decimal> BuildMonthlyRevenueSeries(List<KeyValuePair<DateTime, decimal>> payments, int year)
        {
            var series = new List<decimal>();
            for (int m = 1; m <= 12; m++)
            {
                series.Add(payments.Where(p => p.Key.Year == year && p.Key.Month == m).Sum(p => p.Value));
            }
            return series;
        }

        private static (DateTime periodStart, DateTime periodEnd, DateTime previousStart, DateTime previousEnd) ResolvePeriod(string period, DateTime now)
        {
            switch (period?.ToLowerInvariant())
            {
                case "week":
                case "7days":
                    var weekStart = now.AddDays(-7);
                    return (weekStart, now, weekStart.AddDays(-7), weekStart);
                case "3months":
                    var threeMonthsStart = now.AddMonths(-3);
                    return (threeMonthsStart, now, threeMonthsStart.AddMonths(-3), threeMonthsStart);
                case "year":
                    var yearStart = new DateTime(now.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                    return (yearStart, now, new DateTime(now.Year - 1, 1, 1, 0, 0, 0, DateTimeKind.Utc), yearStart);
                case "all":
                    return (DateTime.MinValue, now.AddYears(1), DateTime.MinValue, DateTime.MinValue);
                case "month":
                default:
                    var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                    var prevMonthStart = monthStart.AddMonths(-1);
                    return (monthStart, now, prevMonthStart, monthStart);
            }
        }

        private double ComputeCourseCompletionRate(int courseId, List<Enrollment> instructorEnrollments, List<CourseProgress> progress)
        {
            try
            {
                var courseEnrollmentIds = instructorEnrollments
                    .Where(e => e.CourseId == courseId)
                    .Select(e => e.Id)
                    .ToHashSet();

                var courseProgress = progress
                    .Where(p => courseEnrollmentIds.Contains(p.EnrollmentId))
                    .ToList();

                if (!courseProgress.Any())
                    return 0;

                return Math.Round(courseProgress.Count(p => p.IsCompleted) * 100.0 / courseProgress.Count, 1);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error computing completion rate for course {CourseId}", courseId);
                return 0;
            }
        }

        private double ComputeCompletionRate(List<Course> courses, List<Enrollment> instructorEnrollments, List<CourseProgress> progress)
        {
            try
            {
                if (!instructorEnrollments.Any())
                    return 0;

                var enrollmentIds = instructorEnrollments.Select(e => e.Id).ToHashSet();
                var relevantProgress = progress
                    .Where(p => enrollmentIds.Contains(p.EnrollmentId))
                    .ToList();

                if (!relevantProgress.Any())
                    return 0;

                var completedCount = relevantProgress.Count(p => p.IsCompleted);
                var totalCount = relevantProgress.Count;

                return totalCount == 0 ? 0 : Math.Round(completedCount * 100.0 / totalCount, 1);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error computing instructor completion rate");
                return 0;
            }
        }

        private async Task<T> ExecuteWithRefundedAmountFallbackAsync<T>(Func<bool, Task<T>> queryFactory)
        {
            try
            {
                return await queryFactory(true);
            }
            catch (Exception ex) when (IsMissingRefundedAmountColumn(ex))
            {
                _logger.LogWarning("Payments.RefundedAmount column not found in database schema; falling back to Amount. Apply pending EF Core migrations.");
                return await queryFactory(false);
            }
        }

        private static bool IsMissingRefundedAmountColumn(Exception ex)
        {
            for (Exception? current = ex; current != null; current = current.InnerException)
            {
                if (current.Message.Contains("RefundedAmount", StringComparison.OrdinalIgnoreCase) &&
                    current.Message.Contains("Invalid column name", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
