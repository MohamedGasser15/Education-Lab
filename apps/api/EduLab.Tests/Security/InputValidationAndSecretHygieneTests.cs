using AutoMapper;
using EduLab_Application.Common;
using EduLab_Application.DTOs.Auth;
using EduLab_Application.Resources;
using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Infrastructure.Services;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using EduLab.Tests.Fakes;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Moq;
using System.Net;
using System.Text;
using Xunit;

namespace EduLab.Tests.Security;

public class InputValidationAndSecretHygieneTests
{
    private static (UserService Service, IMemoryCache Cache, Mock<IEmailTemplateService> Templates, Mock<IEmailSender> Sender, Mock<UserManager<ApplicationUser>> UserManager, List<ApplicationUser> Users) CreateUserService(string? hmacKey = "UnitTestOtpHmacSecretKeyWith32Bytes!")
    {
        var users = new List<ApplicationUser>
        {
            new() { Id = "u-1", Email = "ahmed@test.com", UserName = "ahmed@test.com", FullName = "Ahmed", PreferredLanguage = "en" }
        };

        var userManager = TestData.MockUserManager(users);
        userManager.Setup(x => x.FindByEmailAsync(It.IsAny<string>()))
            .ReturnsAsync((string email) => users.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));
        var roleManager = TestInfrastructure.MockRoleManager(new List<ApplicationRole> { new() { Id = "1", Name = "Student" } });
        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            null!, null!, null!, null!);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var emailSender = new Mock<IEmailSender>();
        var emailTemplates = new Mock<IEmailTemplateService>();
        emailTemplates.Setup(x => x.GetLocalizedText(It.IsAny<string>(), It.IsAny<string>())).Returns("Subject");

        IConfiguration? config = hmacKey != null
            ? new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Otp:HmacKey"] = hmacKey }).Build()
            : null;

        var service = new UserService(
            userManager.Object,
            roleManager.Object,
            signInManager.Object,
            Mock.Of<ITokenService>(),
            TestInfrastructure.RealMapper(),
            cache,
            emailSender.Object,
            emailTemplates.Object,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInstructorApplicationRepository>(),
            Mock.Of<ILogger<UserService>>(),
            config);

        return (service, cache, emailTemplates, emailSender, userManager, users);
    }

    [Fact]
    public async Task OtpVerification_ConcurrentRequests_OnlyOneSucceeds()
    {
        var (service, _, templates, _, _, _) = CreateUserService();
        string? capturedCode = null;
        templates.Setup(x => x.GeneratePasswordResetEmail(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((code, _) => capturedCode = code)
            .Returns("<html>otp</html>");

        var sendResult = await service.ForgotPasswordAsync("Ahmed@Test.COM");
        Assert.True(sendResult.Success);
        Assert.NotNull(capturedCode);

        var tasks = Enumerable.Range(0, 10)
            .Select(_ => service.VerifyResetCodeAsync("ahmed@test.com", capturedCode!))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, results.Count(r => r.Success));
        Assert.Equal(9, results.Count(r => !r.Success));
    }

    [Fact]
    public async Task OtpVerification_ExceedingMaxFailedAttempts_InvalidatesOtp()
    {
        var (service, _, templates, _, _, _) = CreateUserService();
        string? capturedCode = null;
        templates.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((code, _) => capturedCode = code)
            .Returns("<html>otp</html>");

        var sendResult = await service.SendVerificationCodeAsync("newstudent@test.com");
        Assert.True(sendResult.Success);
        Assert.NotNull(capturedCode);

        for (var i = 0; i < 5; i++)
        {
            var wrong = await service.VerifyEmailCodeAsync("NEWSTUDENT@test.com", "000000");
            Assert.False(wrong.Success);
        }

        // Even with the real code, OTP must now be invalidated
        var afterLockout = await service.VerifyEmailCodeAsync("newstudent@test.com", capturedCode!);
        Assert.False(afterLockout.Success);
    }

    [Fact]
    public async Task OtpSend_ImmediateResend_BlockedByCooldown()
    {
        var (service, _, templates, _, _, _) = CreateUserService();
        templates.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>())).Returns("<html></html>");

        var first = await service.SendVerificationCodeAsync("cooldown@test.com");
        var second = await service.SendVerificationCodeAsync("COOLDOWN@test.com");

        Assert.True(first.Success);
        Assert.False(second.Success);
    }

    [Fact]
    public async Task OtpVerification_CrossPurpose_IsRejected()
    {
        var (service, _, templates, _, _, _) = CreateUserService();
        string? capturedCode = null;
        templates.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((code, _) => capturedCode = code)
            .Returns("<html></html>");

        var sent = await service.SendVerificationCodeAsync("purpose@test.com");
        Assert.True(sent.Success);

        var crossVerify = await service.VerifyResetCodeAsync("purpose@test.com", capturedCode!);
        Assert.False(crossVerify.Success);
    }

    [Fact]
    public async Task FileUpload_DisallowedHtmlExtension_IsRejected()
    {
        var fileStorage = new FileStorageService();
        var htmlBytes = Encoding.UTF8.GetBytes("<script>alert(1)</script>");
        var file = new Mock<IFormFile>();
        file.Setup(x => x.Length).Returns(htmlBytes.Length);
        file.Setup(x => x.FileName).Returns("evil.html");
        file.Setup(x => x.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Callback<Stream, CancellationToken>((s, _) => s.Write(htmlBytes, 0, htmlBytes.Length))
            .Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<ArgumentException>(() => fileStorage.UploadFileAsync(file.Object, "Images/Courses"));
    }

    [Fact]
    public async Task FileUpload_SpoofedPngMagicBytes_IsRejected()
    {
        var fileStorage = new FileStorageService();
        var fakeBytes = Encoding.UTF8.GetBytes("<svg onload=alert(1)>");
        var file = new Mock<IFormFile>();
        file.Setup(x => x.Length).Returns(fakeBytes.Length);
        file.Setup(x => x.FileName).Returns("avatar.png");
        file.Setup(x => x.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Callback<Stream, CancellationToken>((s, _) => s.Write(fakeBytes, 0, fakeBytes.Length))
            .Returns(Task.CompletedTask);

        await Assert.ThrowsAsync<ArgumentException>(() => fileStorage.UploadFileAsync(file.Object, "Images/profiles"));
    }

    [Fact]
    public void FileStorage_PathTraversalOnDelete_ReturnsFalse()
    {
        var fileStorage = new FileStorageService();
        Assert.False(fileStorage.DeleteFile("/../../appsettings.json"));
        Assert.False(fileStorage.DeleteFile("..\\..\\appsettings.json"));
    }

    [Fact]
    public void CertificateService_PathTraversalInCode_ThrowsArgumentException()
    {
        var env = new Mock<IWebHostEnvironment>();
        env.Setup(x => x.WebRootPath).Returns(Path.GetTempPath());
        var certService = new CertificateService(
            Mock.Of<ICourseCertificateRepository>(),
            Mock.Of<IEnrollmentRepository>(),
            TestData.MockUserManager(new List<ApplicationUser>()).Object,
            new SkiaCertificateRenderer(env.Object),
            Mock.Of<IEmailSender>(),
            Mock.Of<IEmailTemplateService>(),
            Mock.Of<INotificationService>(),
            Mock.Of<ILinkBuilderService>(),
            Mock.Of<IStringLocalizer<SharedResources>>(),
            Mock.Of<ILogger<CertificateService>>());

        Assert.Throws<ArgumentException>(() => certService.GetCertificateFilePath("../../appsettings"));
    }

    [Fact]
    public void EmailTemplateService_HtmlEncodesUserControlledValues()
    {
        var localizer = new Mock<IStringLocalizer<SharedResources>>();
        localizer.Setup(x => x[It.IsAny<string>()]).Returns((string key) => new LocalizedString(key, key));
        var svc = new EmailTemplateService(localizer.Object);

        var user = new ApplicationUser { FullName = "<script>alert('xss')</script>", Email = "a@b.com" };
        var html = svc.GenerateLoginEmail(user, "1.2.3.4", "<img src=x onerror=alert(1)>", DateTime.UtcNow, "https://example.com", "en");

        Assert.DoesNotContain("<script>alert('xss')</script>", html);
        Assert.DoesNotContain("<img src=x onerror=alert(1)>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", html);
    }

    [Fact]
    public async Task ApiMiddleware_CorsSecurityHeadersAndPrivateStaticBlocking_WorkAsExpected()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
                builder.UseEnvironment("Testing");
                builder.UseSetting("Jwt:Key", "IntegrationTestSigningKeyWithAtLeast32Bytes!");
                builder.UseSetting("Jwt:Issuer", "https://edulabapi.runasp.net");
                builder.UseSetting("Jwt:Audience", "https://edulabapi.runasp.net");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Jwt:Key"] = "IntegrationTestSigningKeyWithAtLeast32Bytes!",
                        ["Jwt:Issuer"] = "https://edulabapi.runasp.net",
                        ["Jwt:Audience"] = "https://edulabapi.runasp.net",
                        ["ConnectionStrings:DefaultConnectionString"] = "Server=(localdb)\\mssqllocaldb;Database=EduLab_Test_Dummy;Trusted_Connection=True;"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<ApplicationDbContext>>();

                    services.AddDbContext<ApplicationDbContext>(options =>
                        options.UseInMemoryDatabase($"EduLab_Api_Integration_{Guid.NewGuid():N}"));
                });
            });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        // 1. Security headers + valid CORS origin
        var allowedReq = new HttpRequestMessage(HttpMethod.Get, "/scalar");
        allowedReq.Headers.Add("Origin", "https://edulab.runasp.net");
        var allowedResp = await client.SendAsync(allowedReq);

        Assert.True(allowedResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniff));
        Assert.Contains("nosniff", nosniff);
        Assert.True(allowedResp.Headers.TryGetValues("X-Frame-Options", out var xfo));
        Assert.Contains("DENY", xfo);
        Assert.True(allowedResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var acao));
        Assert.Contains("https://edulab.runasp.net", acao);

        // 2. Spoofed CORS prefix origin must NOT receive Access-Control-Allow-Origin
        var spoofedReq = new HttpRequestMessage(HttpMethod.Get, "/scalar");
        spoofedReq.Headers.Add("Origin", "https://edulab.runasp.net.attacker.com");
        var spoofedResp = await client.SendAsync(spoofedReq);
        Assert.False(spoofedResp.Headers.Contains("Access-Control-Allow-Origin"));

        // 3. Direct anonymous static access to private lecture resources, CVs, and certificates is blocked
        var resourceResp = await client.GetAsync("/Resources/Lectures/paid-lesson.pdf");
        Assert.Equal(HttpStatusCode.Forbidden, resourceResp.StatusCode);

        var cvResp = await client.GetAsync("/cvs/applicant.pdf");
        Assert.Equal(HttpStatusCode.Forbidden, cvResp.StatusCode);

        var cvFilesResp = await client.GetAsync("/Images/cv-files/applicant.pdf");
        Assert.Equal(HttpStatusCode.Forbidden, cvFilesResp.StatusCode);

        var certResp = await client.GetAsync("/uploads/certificates/Certificate_123.png");
        Assert.Equal(HttpStatusCode.Forbidden, certResp.StatusCode);

        // 4. Intentionally public course image path is NOT blocked with 403
        var publicImgResp = await client.GetAsync("/Images/Courses/nonexistent.jpg");
        Assert.NotEqual(HttpStatusCode.Forbidden, publicImgResp.StatusCode);
    }

    [Fact]
    public async Task OtpHmac_DifferentServerSecrets_ProduceDifferentStoredHashes_AndBindUserId()
    {
        var templates1 = new Mock<IEmailTemplateService>();
        var templates2 = new Mock<IEmailTemplateService>();
        var cfg1 = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Otp:HmacKey"] = "SecretKeyAlpha_AtLeast32BytesLong!!" }).Build();
        var cfg2 = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Otp:HmacKey"] = "SecretKeyBeta__AtLeast32BytesLong!!" }).Build();
        var store1 = new OtpSecurityStore(cfg1);
        var store2 = new OtpSecurityStore(cfg2);
        var svc1 = new UserService(
            TestData.MockUserManager(new List<ApplicationUser>()).Object,
            TestInfrastructure.MockRoleManager(new List<ApplicationRole>()).Object,
            new Mock<SignInManager<ApplicationUser>>(TestData.MockUserManager(new List<ApplicationUser>()).Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!).Object,
            Mock.Of<ITokenService>(),
            TestInfrastructure.RealMapper(),
            new MemoryCache(new MemoryCacheOptions()),
            Mock.Of<IEmailSender>(),
            templates1.Object,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInstructorApplicationRepository>(),
            Mock.Of<ILogger<UserService>>(),
            cfg1,
            null,
            store1);
        var svc2 = new UserService(
            TestData.MockUserManager(new List<ApplicationUser>()).Object,
            TestInfrastructure.MockRoleManager(new List<ApplicationRole>()).Object,
            new Mock<SignInManager<ApplicationUser>>(TestData.MockUserManager(new List<ApplicationUser>()).Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null!, null!, null!, null!).Object,
            Mock.Of<ITokenService>(),
            TestInfrastructure.RealMapper(),
            new MemoryCache(new MemoryCacheOptions()),
            Mock.Of<IEmailSender>(),
            templates2.Object,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IInstructorApplicationRepository>(),
            Mock.Of<ILogger<UserService>>(),
            cfg2,
            null,
            store2);

        templates1.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>())).Returns("<html></html>");
        templates2.Setup(x => x.GenerateVerificationEmail(It.IsAny<string>(), It.IsAny<string>())).Returns("<html></html>");

        await svc1.SendVerificationCodeAsync("hmac@test.com");
        await svc2.SendVerificationCodeAsync("hmac@test.com");

        var bytes1 = store1.GetStoredOtpHashForTesting("EmailVerification", "hmac@test.com");
        var bytes2 = store2.GetStoredOtpHashForTesting("EmailVerification", "hmac@test.com");
        Assert.NotNull(bytes1);
        Assert.NotNull(bytes2);
        Assert.False(bytes1!.SequenceEqual(bytes2!));

        // UserId binding check: if user's Id changes after OTP issue, verification fails
        var (svcReset, _, templatesReset, _, _, users) = CreateUserService();
        string? resetCode = null;
        templatesReset.Setup(x => x.GeneratePasswordResetEmail(It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string>((c, _) => resetCode = c)
            .Returns("<html></html>");
        await svcReset.ForgotPasswordAsync("ahmed@test.com");
        users[0].Id = "u-hijacked";
        var verify = await svcReset.VerifyResetCodeAsync("ahmed@test.com", resetCode!);
        Assert.False(verify.Success);
    }

    [Fact]
    public async Task PushNotificationService_ProductionWithoutCredentials_FailsClosed()
    {
        var prodEnv = new Mock<IHostEnvironment>();
        prodEnv.Setup(x => x.EnvironmentName).Returns("Production");

        var devEnv = new Mock<IHostEnvironment>();
        devEnv.Setup(x => x.EnvironmentName).Returns("Development");

        var emptyConfig = new ConfigurationBuilder().Build();

        var prodSvc = new PushNotificationService(Mock.Of<ILogger<PushNotificationService>>(), emptyConfig, prodEnv.Object);
        if (!prodSvc.IsFirebaseInitialized)
        {
            Assert.False(await prodSvc.SendPushNotificationAsync("device-token-12345678", "Title", "Body"));
            Assert.Equal(0, await prodSvc.SendMulticastPushNotificationAsync(new List<string> { "t1", "t2" }, "Title", "Body"));
        }

        var devSvc = new PushNotificationService(Mock.Of<ILogger<PushNotificationService>>(), emptyConfig, devEnv.Object);
        Assert.True(await devSvc.SendPushNotificationAsync("device-token-12345678", "Title", "Body"));
    }
}
