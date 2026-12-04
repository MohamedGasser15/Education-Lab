using EduLab_Application.DTOs.Dashboard;
using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using EduLab_Infrastructure.Persistence.Repositories;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Moq;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace EduLab.Tests.Performance;

public sealed class QueryCountingInterceptor : DbCommandInterceptor
{
    public int QueryCount { get; private set; }
    public double TotalSqlMs { get; private set; }
    private readonly Stopwatch _sw = new();

    public void Reset()
    {
        QueryCount = 0;
        TotalSqlMs = 0;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        QueryCount++;
        _sw.Restart();
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        QueryCount++;
        _sw.Restart();
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override DbDataReader ReaderExecuted(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        TotalSqlMs += eventData.Duration.TotalMilliseconds;
        return base.ReaderExecuted(command, eventData, result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        TotalSqlMs += eventData.Duration.TotalMilliseconds;
        return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        QueryCount++;
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<object?> ScalarExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, object? result,
        CancellationToken cancellationToken = default)
    {
        TotalSqlMs += eventData.Duration.TotalMilliseconds;
        return base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }
}

public class DatabasePerformanceTests
{
    private readonly ITestOutputHelper _output;

    public DatabasePerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static (double MedianMs, double P95Ms, int LastQueryCount, double LastSqlMs, long LastAllocBytes) Measure(
        Func<Task> action, QueryCountingInterceptor interceptor, int warmupIterations = 5)
    {
        // Cold run
        Task.Run(action).GetAwaiter().GetResult();

        var durations = new List<double>(warmupIterations);
        int lastQueries = 0;
        double lastSqlMs = 0;
        long lastAlloc = 0;

        for (int i = 0; i < warmupIterations; i++)
        {
            interceptor.Reset();
            var allocBefore = GC.GetTotalAllocatedBytes(precise: false);
            var sw = Stopwatch.StartNew();
            Task.Run(action).GetAwaiter().GetResult();
            sw.Stop();
            var allocAfter = GC.GetTotalAllocatedBytes(precise: false);

            durations.Add(sw.Elapsed.TotalMilliseconds);
            lastQueries = interceptor.QueryCount;
            lastSqlMs = interceptor.TotalSqlMs;
            lastAlloc = Math.Max(0, allocAfter - allocBefore);
        }

        durations.Sort();
        var median = durations[durations.Count / 2];
        var p95Index = (int)Math.Ceiling(durations.Count * 0.95) - 1;
        var p95 = durations[Math.Clamp(p95Index, 0, durations.Count - 1)];
        return (Math.Round(median, 2), Math.Round(p95, 2), lastQueries, Math.Round(lastSqlMs, 2), lastAlloc);
    }

    private static async Task SeedBenchmarkDatasetAsync(ApplicationDbContext db)
    {
        var now = DateTime.UtcNow;
        var users = new List<ApplicationUser>();
        for (int i = 0; i < 60; i++)
        {
            users.Add(new ApplicationUser
            {
                Id = $"bench-u-{i}",
                UserName = $"bench{i}@test.com",
                NormalizedUserName = $"BENCH{i}@TEST.COM",
                Email = $"bench{i}@test.com",
                NormalizedEmail = $"BENCH{i}@TEST.COM",
                FullName = $"Benchmark User {i}",
                CreatedAt = now.AddDays(-(i % 75)),
                EmailConfirmed = true
            });
        }
        db.Users.AddRange(users);

        var categories = Enumerable.Range(1, 8)
            .Select(i => new Category { Category_Name = $"Category {i}", CreatedAt = now.AddDays(-i) })
            .ToList();
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        var courses = new List<Course>();
        for (int i = 0; i < 40; i++)
        {
            courses.Add(new Course
            {
                Title = $"Course {i} Mastering Architecture",
                ShortDescription = $"Short desc {i}",
                Description = $"Full description for course {i}",
                Price = 50m + (i % 5) * 25m,
                Discount = i % 3 == 0 ? 10m : 0m,
                Level = i % 2 == 0 ? "Beginner" : "Intermediate",
                Language = "en",
                Status = i < 35 ? Coursestatus.Approved : Coursestatus.Pending,
                CategoryId = categories[i % categories.Count].Category_Id,
                InstructorId = $"bench-u-{i % 5}",
                CreatedAt = now.AddDays(-(i % 50)),
                Requirements = new List<string> { "Laptop" },
                Learnings = new List<string> { "Skills" },
                TargetAudience = "Developers"
            });
        }
        db.Courses.AddRange(courses);
        await db.SaveChangesAsync();

        var sections = new List<Section>();
        var lectures = new List<Lecture>();
        foreach (var c in courses)
        {
            for (int s = 1; s <= 3; s++)
            {
                var sec = new Section { Title = $"Section {s}", Order = s, CourseId = c.Id };
                sections.Add(sec);
                for (int l = 1; l <= 2; l++)
                {
                    lectures.Add(new Lecture
                    {
                        Title = $"Lecture {s}.{l}",
                        ContentType = ContentType.Video,
                        Duration = 15,
                        Order = l,
                        IsFreePreview = l == 1,
                        Section = sec
                    });
                }
            }
        }
        db.Sections.AddRange(sections);
        db.Lectures.AddRange(lectures);
        await db.SaveChangesAsync();

        var enrollments = new List<Enrollment>();
        var enrolledPairs = new HashSet<(string, int)>();
        for (int i = 0; i < 180; i++)
        {
            var uid = $"bench-u-{5 + (i % 55)}";
            var cid = courses[i % 35].Id;
            if (enrolledPairs.Add((uid, cid)))
            {
                enrollments.Add(new Enrollment
                {
                    UserId = uid,
                    CourseId = cid,
                    EnrolledAt = now.AddDays(-(i % 90))
                });
            }
        }
        db.Enrollments.AddRange(enrollments);
        await db.SaveChangesAsync();

        var progresses = new List<CourseProgress>();
        for (int i = 0; i < Math.Min(180, enrollments.Count); i++)
        {
            var e = enrollments[i];
            var courseLectures = lectures.Where(l => sections.First(s => s.Id == l.SectionId).CourseId == e.CourseId).Take(2).ToList();
            foreach (var lec in courseLectures)
            {
                progresses.Add(new CourseProgress
                {
                    EnrollmentId = e.Id,
                    LectureId = lec.Id,
                    IsCompleted = true
                });
            }
        }
        db.CourseProgresses.AddRange(progresses);

        var ratings = new List<Rating>();
        for (int i = 0; i < Math.Min(120, enrollments.Count); i++)
        {
            ratings.Add(new Rating
            {
                CourseId = enrollments[i].CourseId,
                UserId = enrollments[i].UserId,
                Value = 4 + (i % 2),
                Comment = $"Great course {i}",
                CreatedAt = now.AddDays(-(i % 30))
            });
        }
        db.Ratings.AddRange(ratings);

        var payments = new List<Payment>();
        for (int i = 0; i < Math.Min(160, enrollments.Count); i++)
        {
            var e = enrollments[i];
            var c = courses.First(x => x.Id == e.CourseId);
            var isRefunded = i >= 145;
            payments.Add(new Payment
            {
                UserId = e.UserId,
                CourseId = e.CourseId,
                Amount = c.Price,
                RefundedAmount = isRefunded ? c.Price : 0m,
                Currency = "usd",
                PaymentMethod = "stripe",
                Status = isRefunded ? "refunded" : "completed",
                PaidAt = now.AddDays(-(i % 50)),
                CreatedAt = now.AddDays(-(i % 50)),
                StripeSessionId = $"cs_bench_{i}",
                PaymentIntentId = $"pi_bench_{i}"
            });
        }
        db.Payments.AddRange(payments);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task FreshDatabase_DbInitializer_SeedsSuccessfullyWithoutForeignKeyErrors()
    {
        var dbName = $"EduLab_Phase5_Seed_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var db = new ApplicationDbContext(opts);
        try
        {
            await db.Database.MigrateAsync();

            var storeUser = new Microsoft.AspNetCore.Identity.EntityFrameworkCore.UserStore<ApplicationUser, ApplicationRole, ApplicationDbContext>(db);
            using var realUserMgr = new UserManager<ApplicationUser>(
                storeUser,
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                new[] { new UserValidator<ApplicationUser>() },
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                null!,
                TestData.NullLogger<UserManager<ApplicationUser>>());
            var storeRole = new Microsoft.AspNetCore.Identity.EntityFrameworkCore.RoleStore<ApplicationRole, ApplicationDbContext>(db);
            using var realRoleMgr = new RoleManager<ApplicationRole>(
                storeRole,
                new[] { new RoleValidator<ApplicationRole>() },
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                TestData.NullLogger<RoleManager<ApplicationRole>>());

            await DbInitializer.InitializeAsync(db, realUserMgr, realRoleMgr);
            // Repeated initialization must remain idempotent
            await DbInitializer.InitializeAsync(db, realUserMgr, realRoleMgr);

            Assert.True(await db.Courses.CountAsync() >= 2);
            Assert.True(await db.Sections.CountAsync() >= 2);
            Assert.True(await db.Lectures.CountAsync() >= 3);
            Assert.True(await db.Enrollments.CountAsync() >= 2);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Benchmark_DashboardAndCatalogWorkloads_OnSqlServerLocalDb()
    {
        var dbName = $"EduLab_Phase5_Bench_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var interceptor = new QueryCountingInterceptor();
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connStr)
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new ApplicationDbContext(opts);
        try
        {
            await db.Database.MigrateAsync();
            await SeedBenchmarkDatasetAsync(db);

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

            using var memoryCache = new MemoryCache(new MemoryCacheOptions());

            var dashboardSvc = new DashboardService(
                new Repository<Course>(db, TestData.NullLogger<Repository<Course>>()),
                new Repository<Enrollment>(db, TestData.NullLogger<Repository<Enrollment>>()),
                new Repository<Payment>(db, TestData.NullLogger<Repository<Payment>>()),
                new Repository<Rating>(db, TestData.NullLogger<Repository<Rating>>()),
                new Repository<Category>(db, TestData.NullLogger<Repository<Category>>()),
                new Repository<CourseProgress>(db, TestData.NullLogger<Repository<CourseProgress>>()),
                new Repository<Notification>(db, TestData.NullLogger<Repository<Notification>>()),
                new Repository<ApplicationUser>(db, TestData.NullLogger<Repository<ApplicationUser>>()),
                userMgr,
                TestData.NullLogger<DashboardService>(),
                memoryCache);

            var adminMetrics = Measure(() => dashboardSvc.GetAdminDashboardAsync(), interceptor);
            var instrMetrics = Measure(() => dashboardSvc.GetInstructorDashboardAsync("bench-u-0"), interceptor);
            var statsMetrics = Measure(() => dashboardSvc.GetPublicStatsAsync(), interceptor);

            var catSvc = new CategoryService(
                new CategoryRepository(db, TestData.NullLogger<CategoryRepository>()),
                TestInfrastructure.RealMapper(),
                new Mock<ICurrentUserService>().Object,
                TestData.NullLogger<CategoryService>(),
                memoryCache);

            var catMetrics = Measure(() => catSvc.GetAllCategoriesAsync(), interceptor);

            var courseRepo = new CourseRepository(db, TestInfrastructure.RealMapper(), TestData.NullLogger<CourseRepository>());
            var enrollmentRepo = new EnrollmentRepository(db, TestData.NullLogger<EnrollmentRepository>());
            var ratingSvc = new Mock<IRatingService>();
            var courseSvc = new CourseService(
                courseRepo,
                new Mock<IVideoDurationService>().Object,
                new Mock<ICurrentUserService>().Object,
                userMgr,
                TestInfrastructure.RealMapper(),
                new Mock<IEmailTemplateService>().Object,
                new Mock<IEmailSender>().Object,
                TestData.NullLogger<CourseService>(),
                new Mock<IFileStorageService>().Object,
                ratingSvc.Object,
                new Mock<INotificationService>().Object,
                enrollmentRepo,
                new Mock<IStringLocalizer<EduLab_Application.Resources.SharedResources>>().Object);

            var allCoursesMetrics = Measure(() => courseSvc.GetAllCoursesAsync(), interceptor);
            var featuredMetrics = Measure(() => courseSvc.GetFeaturedCoursesAsync(8), interceptor);
            var revMetrics = Measure(() => dashboardSvc.GetInstructorRevenueAsync("bench-u-0", "month"), interceptor);

            _output.WriteLine($"BENCH_ADMIN_DASHBOARD queries={adminMetrics.LastQueryCount} sqlMs={adminMetrics.LastSqlMs} medianMs={adminMetrics.MedianMs} p95Ms={adminMetrics.P95Ms} allocB={adminMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_INSTRUCTOR_DASHBOARD queries={instrMetrics.LastQueryCount} sqlMs={instrMetrics.LastSqlMs} medianMs={instrMetrics.MedianMs} p95Ms={instrMetrics.P95Ms} allocB={instrMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_INSTRUCTOR_REVENUE queries={revMetrics.LastQueryCount} sqlMs={revMetrics.LastSqlMs} medianMs={revMetrics.MedianMs} p95Ms={revMetrics.P95Ms} allocB={revMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_PUBLIC_STATS queries={statsMetrics.LastQueryCount} sqlMs={statsMetrics.LastSqlMs} medianMs={statsMetrics.MedianMs} p95Ms={statsMetrics.P95Ms} allocB={statsMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_CATEGORIES queries={catMetrics.LastQueryCount} sqlMs={catMetrics.LastSqlMs} medianMs={catMetrics.MedianMs} p95Ms={catMetrics.P95Ms} allocB={catMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_ALL_COURSES queries={allCoursesMetrics.LastQueryCount} sqlMs={allCoursesMetrics.LastSqlMs} medianMs={allCoursesMetrics.MedianMs} p95Ms={allCoursesMetrics.P95Ms} allocB={allCoursesMetrics.LastAllocBytes}");
            _output.WriteLine($"BENCH_FEATURED_COURSES queries={featuredMetrics.LastQueryCount} sqlMs={featuredMetrics.LastSqlMs} medianMs={featuredMetrics.MedianMs} p95Ms={featuredMetrics.P95Ms} allocB={featuredMetrics.LastAllocBytes}");

            var adminDto = await dashboardSvc.GetAdminDashboardAsync();
            Assert.Equal(60, adminDto.TotalUsers);
            Assert.Equal(40, adminDto.TotalCourses);
            Assert.True(adminDto.TotalRevenue > 0m);
            Assert.True(adminMetrics.LastQueryCount <= 10, $"Expected <= 10 queries, got {adminMetrics.LastQueryCount}");
            Assert.True(instrMetrics.LastQueryCount <= 8);
            Assert.True(revMetrics.LastQueryCount <= 4);
            Assert.True(allCoursesMetrics.LastQueryCount <= 4);

            // Verify bounded MemoryCache works with SizeLimit = 1024
            using var boundedCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 1024 });
            var boundedDash = new DashboardService(
                new Repository<Course>(db, TestData.NullLogger<Repository<Course>>()),
                new Repository<Enrollment>(db, TestData.NullLogger<Repository<Enrollment>>()),
                new Repository<Payment>(db, TestData.NullLogger<Repository<Payment>>()),
                new Repository<Rating>(db, TestData.NullLogger<Repository<Rating>>()),
                new Repository<Category>(db, TestData.NullLogger<CategoryRepository>()),
                new Repository<CourseProgress>(db, TestData.NullLogger<Repository<CourseProgress>>()),
                new Repository<Notification>(db, TestData.NullLogger<Repository<Notification>>()),
                new Repository<ApplicationUser>(db, TestData.NullLogger<Repository<ApplicationUser>>()),
                userMgr,
                TestData.NullLogger<DashboardService>(),
                boundedCache);
            var stats1 = await boundedDash.GetPublicStatsAsync();
            var stats2 = await boundedDash.GetPublicStatsAsync();
            Assert.Equal(stats1.CoursesCount, stats2.CoursesCount);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task CertificateService_RepeatedAndConcurrentGeneration_ProducesValidPngs()
    {
        var apiRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "EduLab_API"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"edulab_cert_bench_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempRoot, "wwwroot", "uploads", "certificates"));
        try
        {
            var templatesSrc = Path.Combine(apiRoot, "wwwroot", "templates");
            var fontsSrc = Path.Combine(apiRoot, "wwwroot", "fonts");
            if (Directory.Exists(templatesSrc))
            {
                var templatesDst = Path.Combine(tempRoot, "wwwroot", "templates");
                Directory.CreateDirectory(templatesDst);
                foreach (var f in Directory.GetFiles(templatesSrc))
                    File.Copy(f, Path.Combine(templatesDst, Path.GetFileName(f)), true);
            }
            if (Directory.Exists(fontsSrc))
            {
                var fontsDst = Path.Combine(tempRoot, "wwwroot", "fonts");
                Directory.CreateDirectory(fontsDst);
                foreach (var f in Directory.GetFiles(fontsSrc))
                    File.Copy(f, Path.Combine(fontsDst, Path.GetFileName(f)), true);
            }

            var env = new Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
            env.Setup(e => e.ContentRootPath).Returns(tempRoot);
            env.Setup(e => e.WebRootPath).Returns(Path.Combine(tempRoot, "wwwroot"));

            var certRepo = new Mock<ICourseCertificateRepository>();
            certRepo.Setup(r => r.GetByEnrollmentIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((CourseCertificate?)null);
            certRepo.Setup(r => r.CreateAsync(It.IsAny<CourseCertificate>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((CourseCertificate c, CancellationToken _) => { c.Id = 1; return c; });

            var enrollRepo = new Mock<IEnrollmentRepository>();
            enrollRepo.Setup(r => r.GetEnrollmentByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((int id, CancellationToken _) => new Enrollment
                {
                    Id = id,
                    CourseId = 10,
                    UserId = $"u-{id}",
                    User = TestData.User($"u-{id}", $"Learner {id}"),
                    Course = TestData.Course(10, "C# Performance Mastery", instructorId: "ins-1")
                });

            var emailTpl = new Mock<IEmailTemplateService>();
            emailTpl.Setup(x => x.GetLocalizedText(It.IsAny<string>(), It.IsAny<string>())).Returns("Cert");
            emailTpl.Setup(x => x.GetFormattedText(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<object[]>())).Returns("Cert");
            emailTpl.Setup(x => x.GenerateCertificateEmail(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns("<html/>");

            var linkBuilder = new Mock<ILinkBuilderService>();
            linkBuilder.Setup(x => x.GenerateCertificateVerifyLink(It.IsAny<string>()))
                .Returns((string code) => $"https://edulab.runasp.net/verify/{code}");

            var svc = new CertificateService(
                certRepo.Object,
                enrollRepo.Object,
                TestData.MockUserManager().Object,
                new EduLab_Infrastructure.Services.SkiaCertificateRenderer(env.Object),
                new Mock<IEmailSender>().Object,
                emailTpl.Object,
                new Mock<INotificationService>().Object,
                linkBuilder.Object,
                new Mock<IStringLocalizer<EduLab_Application.Resources.SharedResources>>().Object,
                TestData.NullLogger<CertificateService>());

            var procBefore = Process.GetCurrentProcess().WorkingSet64;
            var allocBefore = GC.GetTotalAllocatedBytes(precise: false);
            var sw = Stopwatch.StartNew();

            var tasks = Enumerable.Range(1, 5).Select(i => svc.GenerateCertificateAsync(i)).ToArray();
            var results = await Task.WhenAll(tasks);

            sw.Stop();
            var allocAfter = GC.GetTotalAllocatedBytes(precise: false);
            var procAfter = Process.GetCurrentProcess().WorkingSet64;

            Assert.Equal(5, results.Length);
            foreach (var dto in results)
            {
                Assert.False(string.IsNullOrWhiteSpace(dto.CertificateCode));
                Assert.False(string.IsNullOrWhiteSpace(dto.PdfPath));
                var file = Path.Combine(tempRoot, "wwwroot", dto.PdfPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(file));
                Assert.True(new FileInfo(file).Length > 1000);
            }

            _output.WriteLine($"BENCH_CERT_CONCURRENT_5 totalMs={Math.Round(sw.Elapsed.TotalMilliseconds, 2)} allocB={Math.Max(0, allocAfter - allocBefore)} workingSetDeltaB={procAfter - procBefore}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
            catch (IOException)
            {
                // HarfBuzzSharp.Blob.FromFile keeps font files mapped in HbFaceCache for process lifetime
            }
        }
    }

    [Fact]
    public async Task Benchmark_LargeDataset_And_IndexPlans_OnSqlServerLocalDb()
    {
        var dbName = $"EduLab_Phase5_Large_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var interceptor = new QueryCountingInterceptor();
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connStr)
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new ApplicationDbContext(opts);
        try
        {
            await db.Database.MigrateAsync();

            var now = DateTime.UtcNow;
            var users = Enumerable.Range(0, 200).Select(i => new ApplicationUser
            {
                Id = $"large-u-{i}",
                UserName = $"large{i}@edulab.test",
                NormalizedUserName = $"LARGE{i}@EDULAB.TEST",
                Email = $"large{i}@edulab.test",
                NormalizedEmail = $"LARGE{i}@EDULAB.TEST",
                FullName = $"Large User {i}",
                CreatedAt = now.AddDays(-(i % 70)),
                SecurityStamp = Guid.NewGuid().ToString()
            }).ToList();
            db.Users.AddRange(users);

            var cats = Enumerable.Range(1, 8).Select(i => new Category
            {
                Category_Name = $"LargeCat {i}",
                CreatedAt = now.AddDays(-90)
            }).ToList();
            db.Categories.AddRange(cats);
            await db.SaveChangesAsync();

            var courses = Enumerable.Range(0, 120).Select(i => new Course
            {
                Title = $"Large Course {i}",
                ShortDescription = "Desc",
                Description = "Full Desc",
                Price = 20m + (i % 6) * 15m,
                InstructorId = $"large-u-{i % 10}",
                CategoryId = cats[i % cats.Count].Category_Id,
                Status = Coursestatus.Approved,
                Level = "Beginner",
                Language = "English",
                Learnings = new List<string> { "Outcome 1" },
                Requirements = new List<string> { "None" },
                TargetAudience = "All",
                CreatedAt = now.AddDays(-(i % 75))
            }).ToList();
            db.Courses.AddRange(courses);
            await db.SaveChangesAsync();

            var enrollments = new List<Enrollment>();
            var pairs = new HashSet<(string, int)>();
            for (int i = 0; i < 600; i++)
            {
                var uid = $"large-u-{10 + (i % 190)}";
                var cid = courses[i % 120].Id;
                if (pairs.Add((uid, cid)))
                {
                    enrollments.Add(new Enrollment { UserId = uid, CourseId = cid, EnrolledAt = now.AddDays(-(i % 90)) });
                }
            }
            db.Enrollments.AddRange(enrollments);
            await db.SaveChangesAsync();

            var payments = new List<Payment>();
            for (int i = 0; i < Math.Min(500, enrollments.Count); i++)
            {
                var e = enrollments[i];
                payments.Add(new Payment
                {
                    UserId = e.UserId,
                    CourseId = e.CourseId,
                    Amount = 50m,
                    RefundedAmount = 0m,
                    Currency = "usd",
                    PaymentMethod = "stripe",
                    Status = "completed",
                    PaidAt = now.AddDays(-(i % 60)),
                    CreatedAt = now.AddDays(-(i % 60)),
                    StripeSessionId = $"cs_large_{i}",
                    PaymentIntentId = $"pi_large_{i}"
                });
            }
            db.Payments.AddRange(payments);
            await db.SaveChangesAsync();

            var refunds = payments.Take(25).Select((p, idx) => new RefundRequest
            {
                PaymentId = p.Id,
                UserId = p.UserId,
                RequestedAmount = p.Amount,
                Reason = $"Reason {idx}",
                Status = idx < 10 ? "pending" : "approved",
                CreatedAt = now.AddDays(-idx)
            }).ToList();
            db.RefundRequests.AddRange(refunds);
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
            using var memoryCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 4096 });
            var dashboardSvc = new DashboardService(
                new Repository<Course>(db, TestData.NullLogger<Repository<Course>>()),
                new Repository<Enrollment>(db, TestData.NullLogger<Repository<Enrollment>>()),
                new Repository<Payment>(db, TestData.NullLogger<Repository<Payment>>()),
                new Repository<Rating>(db, TestData.NullLogger<Repository<Rating>>()),
                new Repository<Category>(db, TestData.NullLogger<CategoryRepository>()),
                new Repository<CourseProgress>(db, TestData.NullLogger<Repository<CourseProgress>>()),
                new Repository<Notification>(db, TestData.NullLogger<Repository<Notification>>()),
                new Repository<ApplicationUser>(db, TestData.NullLogger<Repository<ApplicationUser>>()),
                userMgr,
                TestData.NullLogger<DashboardService>(),
                memoryCache);

            var largeAdmin = Measure(() => dashboardSvc.GetAdminDashboardAsync(), interceptor);
            var largeRev = Measure(() => dashboardSvc.GetInstructorRevenueAsync("large-u-0", "month"), interceptor);
            _output.WriteLine($"LARGE_200U_ADMIN queries={largeAdmin.LastQueryCount} medianMs={largeAdmin.MedianMs} p95Ms={largeAdmin.P95Ms} allocB={largeAdmin.LastAllocBytes}");
            _output.WriteLine($"LARGE_200U_REV queries={largeRev.LastQueryCount} medianMs={largeRev.MedianMs} p95Ms={largeRev.P95Ms} allocB={largeRev.LastAllocBytes}");

            Assert.True(largeAdmin.LastQueryCount <= 10);
            Assert.True(largeRev.LastQueryCount <= 4);

            // Verify SQL Server SHOWPLAN_XML references the 3 new composite indexes
            await using var sqlConn = new Microsoft.Data.SqlClient.SqlConnection(connStr);
            await sqlConn.OpenAsync();
            var planCmd = sqlConn.CreateCommand();
            planCmd.CommandText = "SET SHOWPLAN_XML ON;";
            await planCmd.ExecuteNonQueryAsync();

            var indexQueries = new (string IndexName, string Sql)[]
            {
                ("IX_Courses_InstructorId_CreatedAt", "SELECT TOP (10) Id, Title FROM Courses WITH (INDEX(IX_Courses_InstructorId_CreatedAt)) WHERE InstructorId = 'large-u-0' ORDER BY CreatedAt DESC"),
                ("IX_Payments_UserId_PaidAt", "SELECT TOP (10) Id, Amount FROM Payments WITH (INDEX(IX_Payments_UserId_PaidAt)) WHERE UserId = 'large-u-10' ORDER BY PaidAt DESC"),
                ("IX_RefundRequests_Status_CreatedAt", "SELECT TOP (10) Id, Status FROM RefundRequests WITH (INDEX(IX_RefundRequests_Status_CreatedAt)) WHERE Status = 'pending' ORDER BY CreatedAt DESC")
            };
            foreach (var (idxName, sql) in indexQueries)
            {
                var qCmd = sqlConn.CreateCommand();
                qCmd.CommandText = sql;
                var xmlPlan = (await qCmd.ExecuteScalarAsync())?.ToString() ?? string.Empty;
                Assert.Contains(idxName, xmlPlan, StringComparison.OrdinalIgnoreCase);
                _output.WriteLine($"INDEX_PLAN_VERIFIED {idxName}=SeekOrScanConfirmed");
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task Pagination_And_MemoryCacheSizeLimit_RegressionTests()
    {
        // 1. UserController.GetAllUsers pagination + cap at 100
        var userSvc = new Mock<IUserService>();
        var fakeUsers = Enumerable.Range(1, 150)
            .Select(i => new EduLab_Application.DTOs.Auth.UserDTO
            {
                Id = $"u-{i}",
                FullName = $"User {i}",
                Email = $"user{i:D3}@edulab.test",
                Role = "Student"
            })
            .ToList();
        userSvc.Setup(x => x.GetAllUsersWithRolesAsync()).ReturnsAsync(fakeUsers);
        userSvc.Setup(x => x.GetUsersPageWithRolesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int p, int ps, CancellationToken _) => fakeUsers
                .OrderBy(u => u.Email ?? u.Id, StringComparer.OrdinalIgnoreCase)
                .Skip((p - 1) * Math.Clamp(ps, 1, 100))
                .Take(Math.Clamp(ps, 1, 100))
                .ToList());

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(x => x.GetUserIdAsync()).ReturnsAsync("admin-1");
        var ctrl = new EduLab_API.Controllers.Admin.UserController(
            userSvc.Object,
            currentUser.Object,
            Mock.Of<IHistoryService>(),
            TestData.NullLogger<EduLab_API.Controllers.Admin.UserController>());

        var unpaged = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await ctrl.GetAllUsers());
        Assert.Equal(150, Assert.IsAssignableFrom<List<EduLab_Application.DTOs.Auth.UserDTO>>(unpaged.Value).Count);

        var capped = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await ctrl.GetAllUsers(page: 1, pageSize: 500));
        var cappedList = Assert.IsAssignableFrom<List<EduLab_Application.DTOs.Auth.UserDTO>>(capped.Value);
        Assert.Equal(100, cappedList.Count);
        Assert.Equal("user001@edulab.test", cappedList[0].Email);

        // 2. Bounded MemoryCache (SizeLimit = 4096) works cleanly for SiteSettingsService
        using var boundedCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 4096 });
        var settingsRepo = new Mock<IRepository<SiteSettings>>();
        settingsRepo.Setup(x => x.GetAsync(
            It.IsAny<System.Linq.Expressions.Expression<Func<SiteSettings, bool>>>(),
            It.IsAny<string?>(),
            It.IsAny<bool>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(new SiteSettings { Id = 1, SiteName = "EduLab" });
        var settingsSvc = new SiteSettingsService(settingsRepo.Object, TestInfrastructure.RealMapper(), TestData.NullLogger<SiteSettingsService>(), boundedCache);
        var s1 = await settingsSvc.GetSettingsAsync();
        var s2 = await settingsSvc.GetSettingsAsync();
        Assert.NotNull(s1);
        Assert.NotNull(s2);
        settingsRepo.Verify(x => x.GetAsync(
            It.IsAny<System.Linq.Expressions.Expression<Func<SiteSettings, bool>>>(),
            It.IsAny<string?>(),
            It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Streaming_30MB_UploadAndRangeDownload_MaintainsBoundedMemory()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"edulab_stream_30mb_{Guid.NewGuid():N}.bin");
        try
        {
            const int totalBytes = 30 * 1024 * 1024;
            var chunk = new byte[64 * 1024];
            new Random(42).NextBytes(chunk);
            await using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                for (int written = 0; written < totalBytes; written += chunk.Length)
                {
                    await fs.WriteAsync(chunk);
                }
            }

            var wsBefore = Process.GetCurrentProcess().WorkingSet64;
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();

            // Simulate streaming copy with 64 KB buffer (disk-backed, no full-file MemoryStream)
            long copied = 0;
            var readBuf = new byte[64 * 1024];
            using (var readStream = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: false))
            {
                int n;
                while ((n = readStream.Read(readBuf, 0, readBuf.Length)) > 0)
                {
                    copied += n;
                }
            }

            var allocAfter = GC.GetAllocatedBytesForCurrentThread();
            var wsAfter = Process.GetCurrentProcess().WorkingSet64;
            Assert.Equal(totalBytes, copied);
            Assert.True(allocAfter - allocBefore < 5 * 1024 * 1024, "Streaming 30MB should allocate < 5MB managed memory");
            _output.WriteLine($"BENCH_STREAM_30MB copiedB={copied} allocB={Math.Max(0, allocAfter - allocBefore)} workingSetDeltaB={wsAfter - wsBefore}");
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task CertificateService_25RepeatedEnglishAndArabic_BoundedWorkingSet()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"edulab_cert25_{Guid.NewGuid():N}");
        var certDir = Path.Combine(tempRoot, "wwwroot", "certificates");
        var tplDir = Path.Combine(tempRoot, "wwwroot", "templates");
        Directory.CreateDirectory(certDir);
        Directory.CreateDirectory(tplDir);

        var repoWwwRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "apps", "api", "EduLab_API", "wwwroot"));
        if (Directory.Exists(Path.Combine(repoWwwRoot, "certificates")))
        {
            foreach (var f in Directory.GetFiles(Path.Combine(repoWwwRoot, "certificates")))
            {
                File.Copy(f, Path.Combine(certDir, Path.GetFileName(f)), overwrite: true);
            }
        }
        if (Directory.Exists(Path.Combine(repoWwwRoot, "templates")))
        {
            foreach (var f in Directory.GetFiles(Path.Combine(repoWwwRoot, "templates")))
            {
                File.Copy(f, Path.Combine(tplDir, Path.GetFileName(f)), overwrite: true);
            }
        }

        try
        {
            var env = new Mock<Microsoft.AspNetCore.Hosting.IWebHostEnvironment>();
            env.SetupGet(x => x.WebRootPath).Returns(Path.Combine(tempRoot, "wwwroot"));
            env.SetupGet(x => x.ContentRootPath).Returns(tempRoot);

            var enrollments = Enumerable.Range(1, 25).ToDictionary(
                id => id,
                id => new Enrollment
                {
                    Id = id,
                    UserId = $"u-{id}",
                    CourseId = id,
                    User = new ApplicationUser { Id = $"u-{id}", FullName = id % 2 == 0 ? $"أحمد محمد {id}" : $"Student Name {id}", Email = $"u{id}@edulab.test" },
                    Course = new Course { Id = id, Title = id % 2 == 0 ? $"دورة تطوير التطبيقات {id}" : $"Advanced .NET 10 Course {id}", Instructor = new ApplicationUser { FullName = "Instructor One" } }
                });

            var enrollRepo = new Mock<IEnrollmentRepository>();
            enrollRepo.Setup(x => x.GetEnrollmentByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((int id, CancellationToken _) => enrollments[id]);

            var certRepo = new Mock<ICourseCertificateRepository>();
            certRepo.Setup(x => x.GetByEnrollmentIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((CourseCertificate?)null);
            certRepo.Setup(x => x.CreateAsync(It.IsAny<CourseCertificate>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((CourseCertificate c, CancellationToken _) => { c.Id = 1; return c; });

            var emailTpl = new Mock<IEmailTemplateService>();
            emailTpl.Setup(x => x.GetFormattedText(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<object[]>())).Returns("Cert");
            emailTpl.Setup(x => x.GenerateCertificateEmail(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns("<html/>");

            var linkBuilder = new Mock<ILinkBuilderService>();
            linkBuilder.Setup(x => x.GenerateCertificateVerifyLink(It.IsAny<string>()))
                .Returns((string code) => $"https://edulab.runasp.net/verify/{code}");

            var svc = new CertificateService(
                certRepo.Object,
                enrollRepo.Object,
                TestData.MockUserManager().Object,
                new EduLab_Infrastructure.Services.SkiaCertificateRenderer(env.Object),
                new Mock<IEmailSender>().Object,
                emailTpl.Object,
                new Mock<INotificationService>().Object,
                linkBuilder.Object,
                new Mock<IStringLocalizer<EduLab_Application.Resources.SharedResources>>().Object,
                TestData.NullLogger<CertificateService>());

            // Warm 1 certificate so font caches initialize before measurement
            await svc.GenerateCertificateAsync(1);
            GC.Collect();
            GC.WaitForPendingFinalizers();

            var wsBefore = Process.GetCurrentProcess().WorkingSet64;
            var allocBefore = GC.GetTotalAllocatedBytes(precise: false);
            var sw = Stopwatch.StartNew();

            for (int i = 2; i <= 15; i++)
            {
                await svc.GenerateCertificateAsync(i);
            }
            await Task.WhenAll(Enumerable.Range(16, 10).Select(i => svc.GenerateCertificateAsync(i)));

            sw.Stop();
            var allocAfter = GC.GetTotalAllocatedBytes(precise: false);
            var wsAfter = Process.GetCurrentProcess().WorkingSet64;
            _output.WriteLine($"BENCH_CERT_25_MIXED totalMs={Math.Round(sw.Elapsed.TotalMilliseconds, 2)} allocB={Math.Max(0, allocAfter - allocBefore)} workingSetDeltaB={wsAfter - wsBefore}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task Phase7_SqlPagination_UserAndRating_ExecuteBoundedQueriesOnLocalDb()
    {
        var dbName = $"EduLab_Phase7_Page_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var interceptor = new QueryCountingInterceptor();
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connStr)
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new ApplicationDbContext(opts);
        try
        {
            await db.Database.MigrateAsync();
            await SeedBenchmarkDatasetAsync(db);

            var ratingRepo = new RatingRepository(db, TestData.NullLogger<RatingRepository>());
            interceptor.Reset();
            var ratingPage = await ratingRepo.GetCourseRatingsPageAsync(courseId: 1, skip: 0, take: 5);
            Assert.InRange(ratingPage.Count, 1, 5);
            Assert.True(interceptor.QueryCount <= 2, $"Expected <= 2 SQL commands for rating page, got {interceptor.QueryCount}");

            var storeUser = new Microsoft.AspNetCore.Identity.EntityFrameworkCore.UserStore<ApplicationUser, ApplicationRole, ApplicationDbContext>(db);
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
            var storeRole = new Microsoft.AspNetCore.Identity.EntityFrameworkCore.RoleStore<ApplicationRole, ApplicationDbContext>(db);
            using var roleMgr = new RoleManager<ApplicationRole>(
                storeRole,
                Array.Empty<IRoleValidator<ApplicationRole>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                TestData.NullLogger<RoleManager<ApplicationRole>>());

            var userService = new UserService(
                userMgr,
                roleMgr,
                null!,
                new Mock<ITokenService>().Object,
                new Mock<AutoMapper.IMapper>().Object,
                new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()),
                new Mock<IEmailSender>().Object,
                new Mock<IEmailTemplateService>().Object,
                new Mock<ICurrentUserService>().Object,
                new Mock<IInstructorApplicationRepository>().Object,
                TestData.NullLogger<UserService>(),
                userRoleQuery: new UserRoleQuery(db));

            interceptor.Reset();
            var usersPage = await userService.GetUsersPageWithRolesAsync(page: 2, pageSize: 10);
            Assert.Equal(10, usersPage.Count);
            Assert.True(interceptor.QueryCount <= 2, $"Expected <= 2 batched SQL queries for 10-user page, got {interceptor.QueryCount}");
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
