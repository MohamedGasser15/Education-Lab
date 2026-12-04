using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using EduLab.Tests.Fakes;
using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Course;
using EduLab_Application.ServiceInterfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Xunit;

namespace EduLab.Tests.Security;

public class ApiHttpIntegrationTests
{
    private const string JwtKey = "Phase7HttpIntegrationTestJwtKey_AtLeast32Bytes!";
    private const string Issuer = "https://edulabapi.runasp.net";
    private const string Audience = "https://edulabapi.runasp.net";

    private sealed class TestApiFactory : WebApplicationFactory<Program>
    {
        public Mock<ICourseService> CourseServiceMock { get; } = new();
        public Mock<ICartService> CartServiceMock { get; } = new();
        public Mock<IPaymentService> PaymentServiceMock { get; } = new();
        public Mock<IExternalLoginService> ExternalLoginServiceMock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnectionString"] = "Server=(localdb)\\mssqllocaldb;Database=EduLab_HttpInt_Unused;Trusted_Connection=True;",
                    ["Jwt:Key"] = JwtKey,
                    ["Jwt:Issuer"] = Issuer,
                    ["Jwt:Audience"] = Audience,
                    ["Otp:HmacKey"] = "Phase7HttpTestOtpHmacKey_AtLeast32Bytes!",
                    ["Stripe:SecretKey"] = "sk_test_dummy_for_integration",
                    ["Stripe:PublishKey"] = "pk_test_dummy_for_integration",
                    ["Stripe:WebhookSecret"] = "whsec_test_dummy_for_integration"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICourseService>();
                services.AddSingleton(CourseServiceMock.Object);
                services.RemoveAll<ICartService>();
                services.AddSingleton(CartServiceMock.Object);
                services.RemoveAll<IPaymentService>();
                services.AddSingleton(PaymentServiceMock.Object);
                services.RemoveAll<IExternalLoginService>();
                services.AddSingleton(ExternalLoginServiceMock.Object);
            });
        }
    }

    private static string CreateJwt(string userId, string role)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(ClaimTypes.Role, role)
            },
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: creds);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task Unauthenticated_ProtectedEnrollmentAndStreamingEndpoints_Return401()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        var enrollResp = await client.GetAsync("/api/Enrollment");
        Assert.Equal(HttpStatusCode.Unauthorized, enrollResp.StatusCode);

        var cartMigrateResp = await client.PostAsync("/api/Cart/migrate", null);
        Assert.Equal(HttpStatusCode.Unauthorized, cartMigrateResp.StatusCode);
    }

    [Fact]
    public async Task CancelledRequest_ThrowsTaskCanceledExceptionOrReturns499()
    {
        using var factory = new TestApiFactory();
        factory.CourseServiceMock
            .Setup(x => x.GetCourseByIdAsync(88, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-1", SD.Student));

        var resp = await client.GetAsync("/api/LearnerCourse/88");
        Assert.True((int)resp.StatusCode == 499 || resp.StatusCode == HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task StudentRole_AdminUserEndpoint_Returns403()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-1", SD.Student));

        var resp = await client.GetAsync("/api/User");
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task AdminRole_InvalidUserPageQuery_Returns400()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("admin-1", SD.Admin));

        var resp = await client.GetAsync("/api/User?page=0&pageSize=10");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task MissingCourse_Returns404()
    {
        using var factory = new TestApiFactory();
        factory.CourseServiceMock
            .Setup(x => x.GetCourseByIdAsync(999999, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CourseDTO)null!);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-1", SD.Student));

        var resp = await client.GetAsync("/api/LearnerCourse/999999");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task DuplicateCartItem_Returns409Conflict()
    {
        using var factory = new TestApiFactory();
        factory.CartServiceMock
            .Setup(x => x.AddItemToCartAsync("student-1", It.IsAny<AddToCartRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Course already in cart"));

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-1", SD.Student));

        var resp = await client.PostAsJsonAsync("/api/Cart/items", new AddToCartRequest { CourseId = 10 });
        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task UnhandledException_ReturnsSanitized500ProblemDetailsWithoutRawDetails()
    {
        using var factory = new TestApiFactory();
        factory.CourseServiceMock
            .Setup(x => x.GetCourseByIdAsync(77, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SENSITIVE_SQL_CONNECTION_LEAK"));

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt("student-1", SD.Student));

        var resp = await client.GetAsync("/api/LearnerCourse/77");
        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SENSITIVE_SQL_CONNECTION_LEAK", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StripeWebhook_MissingSignatureHeader_Returns400()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        using var content = new StringContent("{\"type\":\"checkout.session.completed\"}", Encoding.UTF8, "application/json");
        var resp = await client.PostAsync("/api/webhooks/stripe", content);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task ExternalLoginCallback_WithPopupReturnUrlAndAccessDenied_RedirectsWithCancelledCode()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var returnUrl = Uri.EscapeDataString("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi?popup=true&attempt=att_123");
        var resp = await client.GetAsync($"/api/Auth/ExternalLoginCallback?returnUrl={returnUrl}&remoteError=access_denied");

        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        var location = resp.Headers.Location?.ToString() ?? string.Empty;
        Assert.StartsWith("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi?popup=true&attempt=att_123&error=external_login_cancelled", location);
    }

    [Fact]
    public async Task ExternalLoginCallback_WithPopupReturnUrlAndServerError_RedirectsWithFailedCode()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var returnUrl = Uri.EscapeDataString("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi?popup=true&attempt=att_456");
        var resp = await client.GetAsync($"/api/Auth/ExternalLoginCallback?returnUrl={returnUrl}&remoteError=server_error");

        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        var location = resp.Headers.Location?.ToString() ?? string.Empty;
        Assert.StartsWith("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi?popup=true&attempt=att_456&error=external_login_failed", location);
    }

    [Fact]
    public async Task ExchangeExternalCode_ValidSingleUse_ReturnsTokensAndRejectsReuse()
    {
        using var factory = new TestApiFactory();
        var jwt = CreateJwt("ext-user-1", SD.Student);
        factory.ExternalLoginServiceMock
            .Setup(x => x.HandleExternalLoginCallbackAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new EduLab_Application.DTOs.Auth.ExternalLoginCallbackResultDTO
            {
                Email = "extuser@example.com",
                IsNewUser = false,
                Token = jwt,
                RefreshToken = "refresh-token-123",
                RefreshTokenExpiry = DateTime.UtcNow.AddDays(7)
            });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var returnUrl = Uri.EscapeDataString("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi?popup=true");
        var cbResp = await client.GetAsync($"/api/Auth/ExternalLoginCallback?returnUrl={returnUrl}");
        Assert.Equal(HttpStatusCode.Redirect, cbResp.StatusCode);

        var location = cbResp.Headers.Location ?? throw new InvalidOperationException("Missing Location header");
        var query = System.Web.HttpUtility.ParseQueryString(location.Query);
        var code = query["code"];
        var tx = query["tx"];
        Assert.False(string.IsNullOrWhiteSpace(code));
        Assert.False(string.IsNullOrWhiteSpace(tx));

        // First exchange succeeds
        var firstExchange = await client.PostAsJsonAsync("/api/Auth/exchange-external-code", new { Code = code, TransactionId = tx });
        Assert.Equal(HttpStatusCode.OK, firstExchange.StatusCode);
        var body = await firstExchange.Content.ReadAsStringAsync();
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        var data = doc.RootElement.GetProperty("data");
        Assert.Equal(jwt, data.GetProperty("token").GetString());
        Assert.Equal("refresh-token-123", data.GetProperty("refreshToken").GetString());

        // Second exchange with the same code is rejected (single-use)
        var secondExchange = await client.PostAsJsonAsync("/api/Auth/exchange-external-code", new { Code = code, TransactionId = tx });
        Assert.Equal(HttpStatusCode.BadRequest, secondExchange.StatusCode);
    }

    [Fact]
    public async Task ExchangeExternalCode_WrongTransactionId_Returns400()
    {
        using var factory = new TestApiFactory();
        var jwt = CreateJwt("ext-user-2", SD.Student);
        factory.ExternalLoginServiceMock
            .Setup(x => x.HandleExternalLoginCallbackAsync(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new EduLab_Application.DTOs.Auth.ExternalLoginCallbackResultDTO
            {
                Email = "extuser2@example.com",
                IsNewUser = false,
                Token = jwt,
                RefreshToken = "refresh-token-456",
                RefreshTokenExpiry = DateTime.UtcNow.AddDays(7)
            });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var returnUrl = Uri.EscapeDataString("http://127.0.0.1:5199/Learner/Auth/ExternalLoginCallbackFromApi");
        var cbResp = await client.GetAsync($"/api/Auth/ExternalLoginCallback?returnUrl={returnUrl}");
        Assert.Equal(HttpStatusCode.Redirect, cbResp.StatusCode);

        var query = System.Web.HttpUtility.ParseQueryString(cbResp.Headers.Location!.Query);
        var code = query["code"];
        Assert.False(string.IsNullOrWhiteSpace(code));

        var resp = await client.PostAsJsonAsync("/api/Auth/exchange-external-code", new { Code = code, TransactionId = "wrong-tx-id" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task ExchangeExternalCode_MissingCode_Returns400()
    {
        using var factory = new TestApiFactory();
        using var client = factory.CreateClient();

        var resp = await client.PostAsJsonAsync("/api/Auth/exchange-external-code", new { Code = "", TransactionId = "any" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }
}
