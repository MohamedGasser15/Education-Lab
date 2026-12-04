using EduLab_API.Hubs;
using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.DTOs.Course;
using EduLab_Application.DTOs.Profile;
using EduLab_Application.DTOs.Token;
using EduLab_Application.Resources;
using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using EduLab_Infrastructure.Persistence.Repositories;
using EduLab.Tests.Fakes;
using EduLab_MVC.Common;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Moq;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Xunit;

namespace EduLab.Tests.Security;

public class AuthenticationAndAccessControlTests
{
    private const string TestJwtKey = "Phase2IntegrationTestJwtKey_AtLeast32Bytes!";
    private const string TestIssuer = "https://edulabapi.runasp.net";
    private const string TestAudience = "https://edulabapi.runasp.net";

    private static string MintJwt(
        string userId,
        IEnumerable<string>? roles = null,
        IEnumerable<Claim>? extraClaims = null,
        string? signingKey = null,
        string? audience = null,
        DateTime? expiresUtc = null)
    {
        var key = signingKey ?? TestJwtKey;
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId),
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, $"User-{userId}")
        };
        if (roles != null)
        {
            foreach (var r in roles)
            {
                claims.Add(new Claim(ClaimTypes.Role, r));
                claims.Add(new Claim("role", r));
            }
        }
        if (extraClaims != null)
            claims.AddRange(extraClaims);

        var effectiveExpires = expiresUtc ?? DateTime.UtcNow.AddHours(1);
        var notBefore = effectiveExpires > DateTime.UtcNow
            ? DateTime.UtcNow.AddMinutes(-5)
            : effectiveExpires.AddMinutes(-5);

        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: audience ?? TestAudience,
            claims: claims,
            notBefore: notBefore,
            expires: effectiveExpires,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static WebApplicationFactory<Program> CreateApiFactory(string? webRootPath = null, string? dbName = null)
    {
        var inMemDbName = dbName ?? $"EduLab_Phase2_{Guid.NewGuid():N}";
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
                builder.UseEnvironment("Testing");
                builder.UseSetting("Jwt:Key", TestJwtKey);
                builder.UseSetting("Jwt:Issuer", TestIssuer);
                builder.UseSetting("Jwt:Audience", TestAudience);
                if (!string.IsNullOrEmpty(webRootPath))
                {
                    builder.UseSetting(Microsoft.AspNetCore.Hosting.WebHostDefaults.WebRootKey, webRootPath);
                    builder.UseWebRoot(webRootPath);
                }

                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Jwt:Key"] = TestJwtKey,
                        ["Jwt:Issuer"] = TestIssuer,
                        ["Jwt:Audience"] = TestAudience,
                        ["ConnectionStrings:DefaultConnectionString"] = "Server=(localdb)\\mssqllocaldb;Database=EduLab_Test_Dummy;Trusted_Connection=True;"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<ApplicationDbContext>>();

                    services.AddDbContext<ApplicationDbContext>(options =>
                        options.UseInMemoryDatabase(inMemDbName));
                });
            });
    }

    [Fact]
    public async Task AdminEndpoints_EnforceAuthAndGranularPermissions_RejectAnonStudentAndUnrelatedModerator()
    {
        await using var factory = CreateApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. Unauthenticated requests rejected (401)
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/Course")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/Course/lecture/1/resources", new MultipartFormDataContent())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/Course/resources/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/History/user/u-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/refunds")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/Role")).StatusCode);

        // 2. Learner (Student) rejected (403)
        var studentToken = MintJwt("student-1", new[] { SD.Student });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", studentToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Course")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/History/user/u-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/refunds")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Role")).StatusCode);

        // 3. Restricted Moderator (only ViewSupport="true", plus ViewRefunds="false")
        var supportModToken = MintJwt("mod-1", new[] { SD.Moderator }, new[]
        {
            new Claim("ViewSupport", "true"),
            new Claim("ViewRefunds", "false")
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", supportModToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/support/conversations")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/refunds")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Role")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync("/api/User/student-1")).StatusCode);

        // 4. Legitimate Admin succeeds
        var adminToken = MintJwt("admin-1", new[] { SD.Admin });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/refunds")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/Role")).StatusCode);
    }

    [Fact]
    public async Task JwtValidation_RejectsForgedExpiredWrongKeyAndWrongAudienceTokens_InApiAndMvc()
    {
        await using var factory = CreateApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var mvcConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = TestJwtKey,
            ["Jwt:Issuer"] = TestIssuer,
            ["Jwt:Audience"] = TestAudience
        }).Build();

        // Unsigned alg:none forged token
        var headerJson = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var payloadJson = Base64UrlEncoder.Encode("{\"sub\":\"admin-1\",\"role\":\"Admin\",\"exp\":4102444800}");
        var forgedAlgNone = $"{headerJson}.{payloadJson}.";

        var expiredToken = MintJwt("admin-1", new[] { SD.Admin }, expiresUtc: DateTime.UtcNow.AddMinutes(-10));
        var wrongKeyToken = MintJwt("admin-1", new[] { SD.Admin }, signingKey: "CompletelyDifferentSigningKey32Bytes!!");
        var wrongAudienceToken = MintJwt("admin-1", new[] { SD.Admin }, audience: "https://evil.example.com");

        foreach (var badToken in new[] { forgedAlgNone, expiredToken, wrongKeyToken, wrongAudienceToken, "not-a-jwt" })
        {
            Assert.Null(JwtTokenValidator.ValidateToken(badToken, mvcConfig));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", badToken);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/Role")).StatusCode);
        }

        // Valid token succeeds in MVC validator
        var validToken = MintJwt("admin-1", new[] { SD.Admin });
        var principal = JwtTokenValidator.ValidateToken(validToken, mvcConfig);
        Assert.NotNull(principal);
        Assert.True(principal!.IsInRole(SD.Admin));
    }

    [Fact]
    public async Task SqlServerLocalDb_RefreshTokenRotation_ConcurrentAndReplayAndBannedUser()
    {
        var dbName = $"EduLab_Phase2_SqlTest_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true;";
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var setupDb = new ApplicationDbContext(options);
        await setupDb.Database.EnsureCreatedAsync();

        try
        {
            var user = new ApplicationUser
            {
                Id = "sql-user-1",
                UserName = "sqluser@test.com",
                Email = "sqluser@test.com",
                FullName = "SQL Test User"
            };
            setupDb.Users.Add(user);
            await setupDb.SaveChangesAsync();

            var repo = new RefreshTokenRepository(setupDb, Mock.Of<ILogger<RefreshTokenRepository>>());
            var rawToken1 = "raw-refresh-token-1";
            await repo.SaveRefreshTokenAsync(user.Id, rawToken1, DateTime.UtcNow.AddDays(7));

            // Stored token must be hashed, not plaintext
            var stored = await setupDb.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == user.Id);
            Assert.NotEqual(rawToken1, stored.Token);

            // Concurrent rotation against real SQL Server: 5 parallel callers, only 1 succeeds
            var tasks = Enumerable.Range(0, 5).Select(async i =>
            {
                await using var db = new ApplicationDbContext(options);
                var r = new RefreshTokenRepository(db, Mock.Of<ILogger<RefreshTokenRepository>>());
                try
                {
                    await r.UpdateRefreshTokenAsync(user.Id, rawToken1, $"raw-refresh-next-{i}", DateTime.UtcNow.AddDays(7));
                    return true;
                }
                catch
                {
                    return false;
                }
            }).ToArray();

            var results = await Task.WhenAll(tasks);
            Assert.Equal(1, results.Count(x => x));

            // Replay of already-consumed rawToken1 revokes all active tokens for user
            await Assert.ThrowsAsync<SecurityTokenException>(() =>
                repo.UpdateRefreshTokenAsync(user.Id, rawToken1, "raw-refresh-replay", DateTime.UtcNow.AddDays(7)));

            var remainingActive = await setupDb.RefreshTokens.AsNoTracking()
                .CountAsync(t => t.UserId == user.Id && !t.IsRevoked);
            Assert.Equal(0, remainingActive);

            // Banned user cannot refresh via AuthService
            var rawToken2 = "raw-refresh-banned-2";
            await repo.SaveRefreshTokenAsync(user.Id, rawToken2, DateTime.UtcNow.AddDays(7));
            user.IsBanned = true;
            var userManager = TestData.MockUserManager(new List<ApplicationUser> { user });
            userManager.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            userManager.Setup(x => x.IsLockedOutAsync(user)).ReturnsAsync(false);

            var tokenSvc = new Mock<ITokenService>();
            tokenSvc.Setup(x => x.GetPrincipalFromExpiredToken(It.IsAny<string>()))
                .Returns(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id) })));

            var authService = new AuthService(
                tokenSvc.Object,
                TestInfrastructure.RealMapper(),
                Mock.Of<IEmailSender>(),
                Mock.Of<IIpService>(),
                Mock.Of<ILinkBuilderService>(),
                Mock.Of<IEmailTemplateService>(),
                userManager.Object,
                repo,
                Mock.Of<ILogger<AuthService>>());

            await Assert.ThrowsAsync<SecurityTokenException>(() =>
                authService.RefreshToken(new RefreshTokenRequestDTO { AccessToken = "expired", RefreshToken = rawToken2 }));
        }
        finally
        {
            await setupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task ExternalAuth_RejectsInvalidGoogleAudience_AndCannotBypass2FA()
    {
        var userWith2Fa = new ApplicationUser
        {
            Id = "ext-2fa-user",
            Email = "twofa@test.com",
            UserName = "twofa@test.com",
            FullName = "TwoFA User",
            TwoFactorEnabled = true
        };
        var userManager = TestData.MockUserManager(new List<ApplicationUser> { userWith2Fa });
        userManager.Setup(x => x.FindByLoginAsync("Google", "g-sub-1")).ReturnsAsync(userWith2Fa);

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Google:ClientId"] = "expected-client-id.apps.googleusercontent.com"
        }).Build();

        var svc = new ExternalLoginService(
            userManager.Object,
            new Mock<SignInManager<ApplicationUser>>(userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!).Object,
            Mock.Of<ILogger<ExternalLoginService>>(),
            Mock.Of<ITokenService>(),
            Mock.Of<IEmailSender>(),
            Mock.Of<IEmailTemplateService>(),
            Mock.Of<IIpService>(),
            Mock.Of<ILinkBuilderService>(),
            TestInfrastructure.MockRoleManager(new List<ApplicationRole>()).Object,
            Mock.Of<IRefreshTokenRepository>(),
            config,
            googleTokenVerifier: Mock.Of<IGoogleTokenVerifier>(v =>
                v.VerifyAsync(It.IsAny<string>(), It.IsAny<IReadOnlyCollection<string>>()) ==
                Task.FromException<VerifiedGoogleIdentity>(new InvalidExternalTokenException())));

        // Invalid Google ID token fails closed
        var badGoogle = await svc.HandleGoogleMobileLoginAsync("invalid.jwt.token");
        Assert.Null(badGoogle.Token);

        // User with 2FA enabled cannot bypass 2FA via HandleGoogleMobileLoginAsync / BuildAuthResultAsync
        var buildMethod = typeof(ExternalLoginService).GetMethod("BuildAuthResultAsync",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(buildMethod);
        var result = await (Task<ExternalLoginCallbackResultDTO>)buildMethod!.Invoke(svc, new object?[] { userWith2Fa, false, null })!;
        Assert.True(result.RequiresTwoFactor);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task IdorProtections_BlockCrossUserAccess_AndUnauthorizedSignalRJoin()
    {
        await using var factory = CreateApiFactory();
        using var client = factory.CreateClient();

        // Cross-user GetById blocked (403)
        var user1Token = MintJwt("user-1", new[] { SD.Student });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user1Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/User/user-2")).StatusCode);

        // SupportHub.JoinConversation blocks non-owner
        var hubDbOpts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"EduLab_Hub_{Guid.NewGuid():N}").Options;
        await using var hubDb = new ApplicationDbContext(hubDbOpts);
        hubDb.SupportConversations.Add(new SupportConversation { Id = 42, UserId = "owner-user", Subject = "Help" });
        await hubDb.SaveChangesAsync();

        var hub = new SupportHub(hubDb);
        var ctxMock = new Mock<HubCallerContext>();
        ctxMock.Setup(x => x.UserIdentifier).Returns("attacker-user");
        ctxMock.Setup(x => x.User).Returns(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, SD.Student) }, "Bearer")));
        ctxMock.Setup(x => x.ConnectionId).Returns("conn-1");
        hub.Context = ctxMock.Object;
        hub.Groups = Mock.Of<IGroupManager>();

        await Assert.ThrowsAsync<HubException>(() => hub.JoinConversation(42));

        // Owner succeeds
        ctxMock.Setup(x => x.UserIdentifier).Returns("owner-user");
        await hub.JoinConversation(42);

        // CartService authenticated path prevents removing another user's cart item
        var cartRepo = new Mock<ICartRepository>();
        cartRepo.Setup(x => x.GetCartByUserIdAsync("user-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Cart { Id = 1, UserId = "user-1", CartItems = new List<CartItem> { new() { Id = 10 } } });
        var cartSvc = new CartService(cartRepo.Object, TestInfrastructure.RealMapper(), Mock.Of<IHttpContextAccessor>(), Mock.Of<ILogger<CartService>>(), Mock.Of<IEnrollmentService>());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => cartSvc.RemoveItemFromCartAsync("user-1", 999));
    }

    [Fact]
    public async Task ProtectedFilesAndRangeStreaming_EnforceEnrollmentAndOwnership()
    {
        var tempWebRoot = Path.Combine(Path.GetTempPath(), $"edulab-p2-webroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Resources", "Lectures"));
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Videos", "Courses"));
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Images", "cv-files"));
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "uploads", "certificates"));
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Images", "Courses"));

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Resources", "Lectures", "paid.pdf"), Encoding.ASCII.GetBytes("%PDF-1.4\nPaidResource"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Videos", "Courses", "paid.mp4"), Encoding.ASCII.GetBytes("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Videos", "Courses", "preview.mp4"), Encoding.ASCII.GetBytes("PREVIEW_VIDEO_BYTES"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Images", "cv-files", "cv.pdf"), Encoding.ASCII.GetBytes("%PDF-1.4\nPrivateCV"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "uploads", "certificates", "Certificate_CODE1.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Images", "Courses", "thumb.jpg"), new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });

            var dbName = $"EduLab_Files_{Guid.NewGuid():N}";
            await using var factory = CreateApiFactory(tempWebRoot, dbName);
            var appId = Guid.NewGuid();
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Users.AddRange(
                    new ApplicationUser { Id = "inst-1", UserName = "inst@t.com", Email = "inst@t.com", FullName = "Instructor" },
                    new ApplicationUser { Id = "enrolled-1", UserName = "enr@t.com", Email = "enr@t.com", FullName = "Enrolled" },
                    new ApplicationUser { Id = "other-1", UserName = "oth@t.com", Email = "oth@t.com", FullName = "Other" });
                db.Categories.Add(new Category { Category_Id = 1, Category_Name = "Dev" });
                db.Courses.Add(new Course
                {
                    Id = 10,
                    Title = "Paid Course",
                    ShortDescription = "Short",
                    Description = "Desc",
                    Price = 50,
                    Status = Coursestatus.Approved,
                    CategoryId = 1,
                    InstructorId = "inst-1",
                    ThumbnailUrl = "/Images/Courses/thumb.jpg",
                    Learnings = new List<string> { "Learn 1" },
                    Requirements = new List<string> { "Req 1" },
                    Language = "English",
                    Level = "Beginner",
                    TargetAudience = "Developers"
                });
                db.Sections.Add(new Section { Id = 10, CourseId = 10, Title = "Sec 1", Order = 1 });
                db.Lectures.AddRange(
                    new Lecture { Id = 100, SectionId = 10, Title = "Paid Lec", VideoUrl = "/Videos/Courses/paid.mp4", IsFreePreview = false, Order = 1 },
                    new Lecture { Id = 101, SectionId = 10, Title = "Preview Lec", VideoUrl = "/Videos/Courses/preview.mp4", IsFreePreview = true, Order = 2 });
                db.LectureResources.Add(new LectureResource { Id = 200, LectureId = 100, FileName = "paid.pdf", FileType = "application/pdf", FileUrl = "/Resources/Lectures/paid.pdf" });
                db.Enrollments.Add(new Enrollment { Id = 300, UserId = "enrolled-1", CourseId = 10 });
                db.InstructorApplications.Add(new InstructorApplication { Id = appId, UserId = "other-1", CvUrl = "/Images/cv-files/cv.pdf", Status = "Pending", Specialization = "CS", Experience = "3y", Skills = "C#" });
                db.CourseCertificates.Add(new CourseCertificate { Id = 500, EnrollmentId = 300, CertificateCode = "CODE1", PdfPath = "/uploads/certificates/Certificate_CODE1.png", IssuedDate = DateTime.UtcNow });
                await db.SaveChangesAsync();
            }

            using var client = factory.CreateClient();

            // Direct static paths blocked; public thumbnail allowed
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/Videos/Courses/paid.mp4")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/Resources/Lectures/paid.pdf")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Images/Courses/thumb.jpg")).StatusCode);

            // Anonymous preview video allowed; paid video rejected (401)
            var previewResp = await client.GetAsync("/api/LearnerCourse/lectures/101/video");
            Assert.True(previewResp.StatusCode == HttpStatusCode.OK,
                $"Expected 200 OK for preview video, got {(int)previewResp.StatusCode} ({previewResp.StatusCode}): {await previewResp.Content.ReadAsStringAsync()}");
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/LearnerCourse/lectures/100/video")).StatusCode);

            // Unenrolled learner rejected (403) on paid video, resource, and other user's certificate
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("other-1", new[] { SD.Student }));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/LearnerCourse/lectures/100/video")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/LearnerCourse/resources/200/download")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Certificates/download/CODE1")).StatusCode);

            // Enrolled learner gets 200 on resource & certificate, and 206 Partial Content on Range video request
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("enrolled-1", new[] { SD.Student }));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/LearnerCourse/resources/200/download")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/Certificates/download/CODE1")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/InstructorApplications/{appId}/cv")).StatusCode);

            var rangeReq = new HttpRequestMessage(HttpMethod.Get, "/api/LearnerCourse/lectures/100/video");
            rangeReq.Headers.Range = new RangeHeaderValue(0, 9);
            var rangeResp = await client.SendAsync(rangeReq);
            Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
            Assert.Equal("0123456789", await rangeResp.Content.ReadAsStringAsync());

            // Admin can download CV
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("admin-1", new[] { SD.Admin }));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/InstructorApplications/{appId}/cv")).StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempWebRoot))
                Directory.Delete(tempWebRoot, true);
        }
    }

    [Fact]
    public async Task ProfileUpdate_PreservesSensitiveFields_AndOtpConcurrentAcrossDiScopes()
    {
        // 1. Profile update preserves IsBanned, DeviceToken, PreferredLanguage, PostalCode
        var existingUser = new ApplicationUser
        {
            Id = "u-prof",
            FullName = "Old Name",
            IsBanned = true,
            DeviceToken = "fcm-device-token-keep",
            PreferredLanguage = "ar",
            PostalCode = "11511",
            Role = SD.Student
        };
        ApplicationUser? captured = null;
        var profileRepo = new Mock<IProfileRepository>();
        profileRepo.Setup(x => x.GetUserProfileAsync("u-prof", It.IsAny<CancellationToken>())).ReturnsAsync(existingUser);
        profileRepo.Setup(x => x.UpdateUserProfileAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationUser, CancellationToken>((u, _) => captured = u)
            .ReturnsAsync(true);

        var profileSvc = new ProfileService(
            profileRepo.Object,
            TestInfrastructure.RealMapper(),
            Mock.Of<IWebHostEnvironment>(),
            Mock.Of<ICourseService>(),
            Mock.Of<ILogger<ProfileService>>());

        var ok = await profileSvc.UpdateUserProfileAsync(new UpdateProfileDTO { Id = "u-prof", FullName = "New Name" });
        Assert.True(ok);
        Assert.NotNull(captured);
        Assert.True(captured!.IsBanned);
        Assert.Equal("fcm-device-token-keep", captured.DeviceToken);
        Assert.Equal("ar", captured.PreferredLanguage);
        Assert.Equal("11511", captured.PostalCode);

        // 2. Concurrent OTP verification across separate DI scopes succeeds only once
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Otp:HmacKey"] = "DiScopeOtpSecretKey_AtLeast32Bytes!" })
            .Build());
        using var provider = services.BuildServiceProvider();
        var cache = provider.GetRequiredService<IMemoryCache>();
        var config = provider.GetRequiredService<IConfiguration>();

        string? sentCode = null;
        var templates = new Mock<IEmailTemplateService>();
        templates.Setup(x => x.GetLocalizedText(It.IsAny<string>(), It.IsAny<string>())).Returns("Sub");
        templates.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((c, _) => sentCode = c)
            .Returns("<html></html>");

        var otpStore = new OtpSecurityStore(config);
        UserService CreateScopedUserService() => new(
            TestData.MockUserManager(new List<ApplicationUser>()).Object,
            TestInfrastructure.MockRoleManager(new List<ApplicationRole>()).Object,
            new Mock<SignInManager<ApplicationUser>>(TestData.MockUserManager(new List<ApplicationUser>()).Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!).Object,
            Mock.Of<ITokenService>(),
            TestInfrastructure.RealMapper(),
            cache,
            Mock.Of<IEmailSender>(),
            templates.Object,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInstructorApplicationRepository>(),
            Mock.Of<ILogger<UserService>>(),
            config,
            null,
            otpStore);

        await CreateScopedUserService().SendVerificationCodeAsync("scope@test.com");
        Assert.NotNull(sentCode);

        var scopeTasks = Enumerable.Range(0, 6)
            .Select(_ => CreateScopedUserService().VerifyEmailCodeAsync("scope@test.com", sentCode!))
            .ToArray();
        var scopeResults = await Task.WhenAll(scopeTasks);
        Assert.Equal(1, scopeResults.Count(r => r.Success));

        // 3. Production environment without Otp:HmacKey / Jwt:Key must fail fast
        var prodEnv = new Mock<Microsoft.Extensions.Hosting.IHostEnvironment>();
        prodEnv.Setup(x => x.EnvironmentName).Returns("Production");
        Assert.Throws<InvalidOperationException>(() => new UserService(
            TestData.MockUserManager(new List<ApplicationUser>()).Object,
            TestInfrastructure.MockRoleManager(new List<ApplicationRole>()).Object,
            new Mock<SignInManager<ApplicationUser>>(TestData.MockUserManager(new List<ApplicationUser>()).Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!).Object,
            Mock.Of<ITokenService>(),
            TestInfrastructure.RealMapper(),
            cache,
            Mock.Of<IEmailSender>(),
            templates.Object,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInstructorApplicationRepository>(),
            Mock.Of<ILogger<UserService>>(),
            new ConfigurationBuilder().Build(),
            prodEnv.Object));
    }

    [Fact]
    public async Task SignalRTicketIsolation_SupportPermissions_AndOAuthCodeBinding_AreEnforced()
    {
        await using var factory = CreateApiFactory();
        using var client = factory.CreateClient();

        // 1. SignalR ticket cannot authenticate REST endpoints; regular JWT cannot negotiate SignalR hub
        var learnerJwt = MintJwt("learner-1", new[] { SD.Student });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", learnerJwt);

        var ticketResp = await client.PostAsync("/api/Auth/signalr-ticket", null);
        Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
        using var ticketDoc = System.Text.Json.JsonDocument.Parse(await ticketResp.Content.ReadAsStringAsync());
        var ticket = ticketDoc.RootElement.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(ticket));

        var parsedTicket = new JwtSecurityTokenHandler().ReadJwtToken(ticket);
        Assert.Equal("signalr", parsedTicket.Claims.FirstOrDefault(c => c.Type == "purpose")?.Value);
        Assert.Contains("edulab-signalr", parsedTicket.Audiences);

        // SignalR ticket rejected on REST API
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/User/learner-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/support/conversations")).StatusCode);

        // Regular REST JWT rejected on /hubs/support/negotiate; SignalR ticket accepted
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", learnerJwt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/hubs/support/negotiate?negotiateVersion=1", null)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ticket);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/hubs/support/negotiate?negotiateVersion=1", null)).StatusCode);

        // 2. Support granular permissions: ViewSupport does NOT grant HandleSupport, false-valued claims fail
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            MintJwt("mod-view", new[] { SD.Moderator }, new[] { new Claim("ViewSupport", "true") }));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/support/unread-count")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/admin/support/mark-all-read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/admin/support/conversations/1/status",
            new StringContent("{\"open\":false}", Encoding.UTF8, "application/json"))).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            MintJwt("mod-false", new[] { SD.Moderator }, new[] { new Claim("ViewSupport", "false"), new Claim("HandleSupport", "false") }));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/support/conversations")).StatusCode);

        // 3. OAuth exchange code enforces transaction binding and single-use atomicity
        client.DefaultRequestHeaders.Authorization = null;
        var cache = factory.Services.GetRequiredService<IMemoryCache>();
        var codeType = typeof(EduLab_API.Controllers.Customer.AuthController)
            .GetNestedType("ExternalCodePayload", System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(codeType);
        var payload = Activator.CreateInstance(codeType!, "ext@test.com", false, learnerJwt, "rt-1", DateTime.UtcNow.AddDays(1), "tx-expected-1");
        cache.Set("ext_code:code-bind-1", payload, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60),
            Size = 1
        });

        var wrongTx = await client.PostAsync("/api/Auth/exchange-external-code",
            new StringContent("{\"code\":\"code-bind-1\",\"transactionId\":\"tx-attacker\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, wrongTx.StatusCode);

        var rightTx = await client.PostAsync("/api/Auth/exchange-external-code",
            new StringContent("{\"code\":\"code-bind-1\",\"transactionId\":\"tx-expected-1\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, rightTx.StatusCode);

        // Replay rejected
        var replay = await client.PostAsync("/api/Auth/exchange-external-code",
            new StringContent("{\"code\":\"code-bind-1\",\"transactionId\":\"tx-expected-1\"}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [Fact]
    public async Task UnpublishedCourses_InvalidRange_AndPrivateCacheHeaders_AreEnforced()
    {
        var tempWebRoot = Path.Combine(Path.GetTempPath(), $"edulab-p2-unpub-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Videos", "Courses"));
        Directory.CreateDirectory(Path.Combine(tempWebRoot, "Resources", "Lectures"));

        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Videos", "Courses", "draft.mp4"), Encoding.ASCII.GetBytes("DRAFT_PREVIEW_BYTES"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Videos", "Courses", "paid2.mp4"), Encoding.ASCII.GetBytes("0123456789"));
            await File.WriteAllBytesAsync(Path.Combine(tempWebRoot, "Resources", "Lectures", "paid2.pdf"), Encoding.ASCII.GetBytes("%PDF-1.4\nRes"));

            await using var factory = CreateApiFactory(tempWebRoot, $"EduLab_Unpub_{Guid.NewGuid():N}");
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                db.Users.AddRange(
                    new ApplicationUser { Id = "inst-u", UserName = "iu@t.com", Email = "iu@t.com", FullName = "Inst" },
                    new ApplicationUser { Id = "enr-u", UserName = "eu@t.com", Email = "eu@t.com", FullName = "Enr" });
                db.Categories.Add(new Category { Category_Id = 1, Category_Name = "Dev" });
                db.Courses.AddRange(
                    new Course
                    {
                        Id = 20, Title = "Draft Course", ShortDescription = "S", Description = "D", Price = 0,
                        Status = Coursestatus.Pending, CategoryId = 1, InstructorId = "inst-u",
                        ThumbnailUrl = "/Images/Courses/t.jpg", Learnings = new List<string> { "L" },
                        Requirements = new List<string> { "R" }, Language = "English", Level = "Beginner", TargetAudience = "All"
                    },
                    new Course
                    {
                        Id = 21, Title = "Approved Paid", ShortDescription = "S", Description = "D", Price = 50,
                        Status = Coursestatus.Approved, CategoryId = 1, InstructorId = "inst-u",
                        ThumbnailUrl = "/Images/Courses/t.jpg", Learnings = new List<string> { "L" },
                        Requirements = new List<string> { "R" }, Language = "English", Level = "Beginner", TargetAudience = "All"
                    });
                db.Sections.AddRange(
                    new Section { Id = 20, CourseId = 20, Title = "Draft Sec", Order = 1 },
                    new Section { Id = 21, CourseId = 21, Title = "Paid Sec", Order = 1 });
                db.Lectures.AddRange(
                    new Lecture { Id = 200, SectionId = 20, Title = "Draft Preview", VideoUrl = "/Videos/Courses/draft.mp4", IsFreePreview = true, Order = 1 },
                    new Lecture { Id = 201, SectionId = 21, Title = "Paid Lec", VideoUrl = "/Videos/Courses/paid2.mp4", IsFreePreview = false, Order = 1 });
                db.LectureResources.Add(new LectureResource { Id = 300, LectureId = 201, FileName = "paid2.pdf", FileType = "application/pdf", FileUrl = "/Resources/Lectures/paid2.pdf" });
                db.Enrollments.Add(new Enrollment { Id = 400, UserId = "enr-u", CourseId = 21 });
                await db.SaveChangesAsync();
            }

            using var client = factory.CreateClient();

            // Unpublished draft preview blocked for anonymous and unrelated learner
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/LearnerCourse/lectures/200/video")).StatusCode);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("enr-u", new[] { SD.Student }));
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/LearnerCourse/lectures/200/video")).StatusCode);

            // Enrolled learner receives Cache-Control: private, no-store on protected resource and paid video, and 416 on invalid range
            var resResp = await client.GetAsync("/api/LearnerCourse/resources/300/download");
            Assert.Equal(HttpStatusCode.OK, resResp.StatusCode);
            Assert.True(resResp.Headers.CacheControl?.Private == true && resResp.Headers.CacheControl?.NoStore == true);

            var vidResp = await client.GetAsync("/api/LearnerCourse/lectures/201/video");
            Assert.Equal(HttpStatusCode.OK, vidResp.StatusCode);
            Assert.True(vidResp.Headers.CacheControl?.Private == true && vidResp.Headers.CacheControl?.NoStore == true);

            var badRangeReq = new HttpRequestMessage(HttpMethod.Get, "/api/LearnerCourse/lectures/201/video");
            badRangeReq.Headers.Range = new RangeHeaderValue(9999, 10000);
            var badRangeResp = await client.SendAsync(badRangeReq);
            Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, badRangeResp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(tempWebRoot))
                Directory.Delete(tempWebRoot, true);
        }
    }
}
