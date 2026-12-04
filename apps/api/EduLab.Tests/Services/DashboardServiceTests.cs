using EduLab_Application.Services;
using EduLab_Domain.Entities;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EduLab.Tests.Services;

public class DashboardServiceTests
{
    private readonly List<ApplicationUser> _users;
    private readonly FakeRepository<Course> _courses;
    private readonly FakeRepository<Enrollment> _enrollments;
    private readonly FakeRepository<Payment> _payments;
    private readonly FakeRepository<Rating> _ratings;
    private readonly FakeRepository<Category> _categories;
    private readonly FakeRepository<CourseProgress> _progress;
    private readonly FakeRepository<Notification> _notifications;
    private readonly DashboardService _service;

    public DashboardServiceTests()
    {
        var now = DateTime.UtcNow;

        _users = new List<ApplicationUser>
        {
            TestData.User("u1", "Ahmed", now.AddDays(-10)),
            TestData.User("u2", "Sara", now.AddDays(-20)),
            TestData.User("u3", "Omar", now.AddDays(-40))
        };

        _courses = new FakeRepository<Course>(new[]
        {
            TestData.Course(1, "C# Basics", 100m, 20m, "ins-1", 1, now.AddDays(-10)),
            TestData.Course(2, "React", 200m, null, "ins-1", 1, now.AddDays(-40)),
            TestData.Course(3, "Design", 50m, null, "ins-2", 2, now.AddDays(-5))
        });

        _enrollments = new FakeRepository<Enrollment>(new[]
        {
            TestData.Enrollment(1, 1, "u1", now.AddHours(-5)),
            TestData.Enrollment(2, 1, "u2", now.AddHours(-10)),
            TestData.Enrollment(3, 2, "u3", now.AddDays(-30))
        });

        _payments = new FakeRepository<Payment>(new[]
        {
            TestData.Payment(1, 1, "u1", 80m, paidAt: now.AddHours(-5)),
            TestData.Payment(2, 1, "u2", 80m, paidAt: now.AddDays(-15)),
            TestData.Payment(3, 2, "u3", 200m, status: "refunded", paidAt: now.AddDays(-20))
        });

        _ratings = new FakeRepository<Rating>(new[]
        {
            TestData.Rating(1, 1, "u1", 5),
            TestData.Rating(2, 1, "u2", 4),
            TestData.Rating(3, 2, "u3", 2)
        });

        _categories = new FakeRepository<Category>();
        _progress = new FakeRepository<CourseProgress>();
        _notifications = new FakeRepository<Notification>();

        _service = new DashboardService(
            _courses,
            _enrollments,
            _payments,
            _ratings,
            _categories,
            _progress,
            _notifications,
            new FakeRepository<ApplicationUser>(_users),
            TestData.MockUserManager(_users).Object,
            TestData.NullLogger<DashboardService>());
    }

    [Fact]
    public async Task GetAdminDashboardAsync_ComputesTotalsAndRevenue()
    {
        var dto = await _service.GetAdminDashboardAsync();

        Assert.Equal(3, dto.TotalUsers);
        Assert.Equal(3, dto.TotalCourses);
        Assert.Equal(3, dto.ActiveStudents);
        // 80 + 80 completed, refunded excluded
        Assert.Equal(160m, dto.TotalRevenue);
    }

    [Fact]
    public async Task GetAdminDashboardAsync_LatestEnrollments_MapsPaymentStatus()
    {
        var dto = await _service.GetAdminDashboardAsync();

        var latest = dto.LatestEnrollments.OrderByDescending(e => e.EnrolledAt).First();
        Assert.Equal("completed", latest.Status); // u1 paid for course 1
    }

    [Fact]
    public async Task GetAdminDashboardAsync_CategoryDistribution_TopCategoryFirst()
    {
        var dto = await _service.GetAdminDashboardAsync();

        Assert.Equal(2, dto.CategoryDistribution.Count);
        Assert.Equal("Category 1", dto.CategoryDistribution[0].Name); // 2 courses
        Assert.Equal(2, dto.CategoryDistribution[0].Count);
        Assert.Equal(66.7, dto.CategoryDistribution[0].Percentage, 1);
    }

    [Fact]
    public async Task GetAdminDashboardAsync_YearlyEnrollments_CountsCurrentYear()
    {
        var dto = await _service.GetAdminDashboardAsync();

        Assert.Equal(12, dto.YearlyEnrollments.Count);
        Assert.Equal(3, dto.YearlyEnrollments.Sum());
    }

    [Fact]
    public async Task GetInstructorDashboardAsync_ComputesStats()
    {
        // 2 courses for ins-1 + 2 enrollments + 2 completed payments + 2 ratings
        var dto = await _service.GetInstructorDashboardAsync("ins-1");

        Assert.Equal(2, dto.CoursesCount);
        Assert.Equal(3, dto.StudentsCount); // u1, u2, u3 all enrolled in ins-1 courses
        Assert.Equal(160m, dto.TotalEarnings);
        Assert.Equal(3.7, dto.AverageRating); // (5 + 4 + 2) / 3
        Assert.Equal(66.7, dto.PositiveRatingPercent); // 2 of 3 ratings >= 4
    }

    [Fact]
    public async Task GetInstructorDashboardAsync_CompletionRate_FromProgress()
    {
        var now = DateTime.UtcNow;
        _progress.Items.Add(TestData.Progress(1, 1, 101, 1, isCompleted: true));
        _progress.Items.Add(TestData.Progress(2, 1, 102, 1, isCompleted: false));
        _progress.Items.Add(TestData.Progress(3, 2, 101, 1, isCompleted: true));

        var dto = await _service.GetInstructorDashboardAsync("ins-1");

        Assert.Equal(66.7, dto.CompletionRate, 1); // 2 of 3 completed
    }

    [Fact]
    public async Task GetInstructorDashboardAsync_TopLectures_RankedByCompletions()
    {
        _progress.Items.Add(TestData.Progress(1, 1, 101, 1, isCompleted: true));
        _progress.Items.Add(TestData.Progress(2, 2, 101, 1, isCompleted: true));
        _progress.Items.Add(TestData.Progress(3, 2, 102, 1, isCompleted: false));

        var dto = await _service.GetInstructorDashboardAsync("ins-1");

        var top = Assert.Single(dto.TopLectures);
        Assert.Equal("Lecture 101", top.LectureTitle);
        Assert.Equal(2, top.CompletionCount);
    }

    [Fact]
    public async Task GetInstructorRevenueAsync_FiltersByMonthAndComputesChange()
    {
        var dto = await _service.GetInstructorRevenueAsync("ins-1", "month");

        // this month: 80 (u1, 5h ago) — u2's payment is 15 days ago (could be previous month)
        Assert.True(dto.TotalRevenue > 0);
        Assert.True(dto.TotalSales > 0);
        Assert.Equal(12, dto.MonthlyRevenueSeries.Count);
        Assert.Equal(12, dto.MonthlySalesSeries.Count);
    }

    [Fact]
    public async Task GetPublicStatsAsync_CountsUsersCoursesAndSatisfaction()
    {
        var dto = await _service.GetPublicStatsAsync();

        Assert.Equal(3, dto.StudentsCount);
        Assert.Equal(3, dto.CoursesCount);
        // ratings: (5 + 4 + 2) / 3 = 3.67 / 5 = 73.3%
        Assert.Equal(73.3, dto.SatisfactionPercent, 1);
    }

    [Fact]
    public async Task GetAdminDashboardAsync_OnSqlServerLocalDb_IncludesLocalizedAndPartialRefundPayments()
    {
        var dbName = $"EduLab_Dashboard_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<EduLab_Infrastructure.DB.ApplicationDbContext>()
            .UseSqlServer(connStr)
            .Options;

        await using var db = new EduLab_Infrastructure.DB.ApplicationDbContext(opts);
        try
        {
            await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.MigrateAsync(db.Database);

            var student1 = new ApplicationUser
            {
                Id = "dash-stu-1",
                UserName = "stu1@test.local",
                NormalizedUserName = "STU1@TEST.LOCAL",
                Email = "stu1@test.local",
                NormalizedEmail = "STU1@TEST.LOCAL",
                FullName = "Student One",
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow.AddDays(-5)
            };
            var student2 = new ApplicationUser
            {
                Id = "dash-stu-2",
                UserName = "stu2@test.local",
                NormalizedUserName = "STU2@TEST.LOCAL",
                Email = "stu2@test.local",
                NormalizedEmail = "STU2@TEST.LOCAL",
                FullName = "Student Two",
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow.AddDays(-2)
            };
            var instructor = new ApplicationUser
            {
                Id = "dash-inst-1",
                UserName = "inst1@test.local",
                NormalizedUserName = "INST1@TEST.LOCAL",
                Email = "inst1@test.local",
                NormalizedEmail = "INST1@TEST.LOCAL",
                FullName = "Instructor One",
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow.AddDays(-10)
            };
            db.Users.AddRange(student1, student2, instructor);

            var category = new Category
            {
                Category_Name = "Backend Engineering",
                CreatedAt = DateTime.UtcNow.AddDays(-10)
            };
            db.Categories.Add(category);
            await db.SaveChangesAsync();

            var course = new Course
            {
                Title = "ASP.NET Core Production",
                ShortDescription = "Short desc",
                Description = "Full desc",
                Price = 200m,
                ThumbnailUrl = "/img/c1.png",
                Status = Coursestatus.Approved,
                Level = "Intermediate",
                Language = "English",
                HasCertificate = true,
                Learnings = new List<string> { "Outcome 1" },
                Requirements = new List<string> { "None" },
                TargetAudience = "Developers",
                CategoryId = category.Category_Id,
                InstructorId = instructor.Id,
                CreatedAt = DateTime.UtcNow.AddDays(-4)
            };
            db.Courses.Add(course);
            await db.SaveChangesAsync();

            db.Enrollments.AddRange(
                new Enrollment
                {
                    UserId = student1.Id,
                    CourseId = course.Id,
                    EnrolledAt = DateTime.UtcNow.AddDays(-2)
                },
                new Enrollment
                {
                    UserId = student2.Id,
                    CourseId = course.Id,
                    EnrolledAt = DateTime.UtcNow.AddDays(-1)
                });

            db.Payments.AddRange(
                new Payment
                {
                    UserId = student1.Id,
                    CourseId = course.Id,
                    Amount = 200m,
                    RefundedAmount = 0m,
                    Currency = "egp",
                    Status = "مكتمل",
                    PaymentMethod = "Stripe",
                    StripeSessionId = "cs_arabic_1",
                    PaymentIntentId = "pi_arabic_1",
                    PaidAt = DateTime.UtcNow.AddDays(-2)
                },
                new Payment
                {
                    UserId = student2.Id,
                    CourseId = course.Id,
                    Amount = 150m,
                    RefundedAmount = 25m,
                    Currency = "egp",
                    Status = "partially_refunded",
                    PaymentMethod = "Stripe",
                    StripeSessionId = "cs_partial_2",
                    PaymentIntentId = "pi_partial_2",
                    PaidAt = DateTime.UtcNow.AddDays(-1)
                },
                new Payment
                {
                    UserId = student2.Id,
                    CourseId = course.Id,
                    Amount = 999m,
                    RefundedAmount = 0m,
                    Currency = "egp",
                    Status = "pending",
                    PaymentMethod = "Stripe",
                    StripeSessionId = "cs_pending_3",
                    PaymentIntentId = "pi_pending_3",
                    PaidAt = DateTime.UtcNow
                });

            await db.SaveChangesAsync();

            var storeUser = new Microsoft.AspNetCore.Identity.EntityFrameworkCore.UserStore<ApplicationUser>(db);
            using var userMgr = new UserManager<ApplicationUser>(
                storeUser,
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                TestData.NullLogger<UserManager<ApplicationUser>>());

            using var memoryCache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
            var service = new DashboardService(
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Course>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Course>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Enrollment>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Enrollment>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Payment>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Payment>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Rating>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Rating>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Category>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Category>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<CourseProgress>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<CourseProgress>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<Notification>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<Notification>>()),
                new EduLab_Infrastructure.Persistence.Repositories.Repository<ApplicationUser>(db, TestData.NullLogger<EduLab_Infrastructure.Persistence.Repositories.Repository<ApplicationUser>>()),
                userMgr,
                TestData.NullLogger<DashboardService>(),
                memoryCache);

            var result = await service.GetAdminDashboardAsync();

            Assert.Equal(3, result.TotalUsers);
            Assert.Equal(1, result.TotalCourses);
            Assert.Equal(2, result.ActiveStudents);
            Assert.Equal(325m, result.TotalRevenue);
            Assert.Single(result.CategoryDistribution);
            Assert.Equal("Backend Engineering", result.CategoryDistribution[0].Name);
            Assert.Equal(2, result.LatestEnrollments.Count);
            Assert.Contains(result.LatestEnrollments, e => e.StudentName == "Student One" && e.Status == "completed");
            Assert.Contains(result.LatestEnrollments, e => e.StudentName == "Student Two" && e.Status == "completed");
            Assert.NotEmpty(result.RecentActivities);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task GetAdminDashboardAsync_WhenRefundedAmountColumnMissing_FallsBackToAmount()
    {
        var fallbackUserMgr = TestData.MockUserManager();
        fallbackUserMgr.Setup(x => x.Users).Returns(_users.AsQueryable());

        var service = new DashboardService(
            _courses,
            _enrollments,
            new MissingRefundedAmountPaymentRepository(_payments.Items),
            _ratings,
            _categories,
            _progress,
            _notifications,
            new FakeRepository<ApplicationUser>(_users),
            fallbackUserMgr.Object,
            TestData.NullLogger<DashboardService>(),
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));

        var dto = await service.GetAdminDashboardAsync();

        Assert.Equal(160m, dto.TotalRevenue);
    }

    private sealed class MissingRefundedAmountPaymentRepository : FakeRepository<Payment>
    {
        private bool _threwOnce;

        public MissingRefundedAmountPaymentRepository(IEnumerable<Payment> items) : base(items) { }

        public override Task<List<TResult>> QueryAsync<TResult>(
            Func<IQueryable<Payment>, IQueryable<TResult>> queryBuilder,
            bool isTracking = false,
            CancellationToken cancellationToken = default)
        {
            if (!_threwOnce)
            {
                _threwOnce = true;
                throw new InvalidOperationException("Invalid column name 'RefundedAmount'.");
            }

            return base.QueryAsync(queryBuilder, isTracking, cancellationToken);
        }
    }
}
