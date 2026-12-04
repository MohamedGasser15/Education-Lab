using System.Net;
using System.Text.Json;
using EduLab.Tests.Fakes;
using EduLab_Infrastructure.DB;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace EduLab.Tests.Security;

public class HealthEndpointTests
{
    private sealed class HealthyHealthApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbName = $"EduLabHealthTest_{Guid.NewGuid():N}";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnectionString"] = "Server=(localdb)\\mssqllocaldb;Database=EduLab_Health_Unused;Trusted_Connection=True;",
                    ["Jwt:Key"] = "HealthTestJwtKey_AtLeast32BytesLong!",
                    ["Jwt:Issuer"] = "https://edulabapi.runasp.net",
                    ["Jwt:Audience"] = "https://edulabapi.runasp.net",
                    ["Otp:HmacKey"] = "HealthTestOtpHmacKey_AtLeast32Bytes!",
                    ["Stripe:SecretKey"] = "sk_test_dummy_for_health",
                    ["Stripe:PublishKey"] = "pk_test_dummy_for_health",
                    ["Stripe:WebhookSecret"] = "whsec_test_dummy_for_health"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(opts =>
                    opts.UseInMemoryDatabase(_dbName));
            });
        }
    }

    private sealed class UnhealthyHealthApiFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnectionString"] = "Server=127.0.0.1,1;Database=DoesNotExist;User Id=bad;Password=SecretPassword123!;Connect Timeout=1;Encrypt=False;",
                    ["Jwt:Key"] = "HealthTestJwtKey_AtLeast32BytesLong!",
                    ["Jwt:Issuer"] = "https://edulabapi.runasp.net",
                    ["Jwt:Audience"] = "https://edulabapi.runasp.net",
                    ["Otp:HmacKey"] = "HealthTestOtpHmacKey_AtLeast32Bytes!",
                    ["Stripe:SecretKey"] = "sk_test_dummy_for_health",
                    ["Stripe:PublishKey"] = "pk_test_dummy_for_health",
                    ["Stripe:WebhookSecret"] = "whsec_test_dummy_for_health"
                });
            });
        }
    }

    [Fact]
    public async Task HealthEndpoint_WhenDatabaseIsReachable_Returns200Healthy()
    {
        using var factory = new HealthyHealthApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Connected", doc.RootElement.GetProperty("database").GetString());
    }

    [Fact]
    public async Task HealthEndpoint_WhenDatabaseIsUnavailable_Returns503WithoutSecrets()
    {
        using var factory = new UnhealthyHealthApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Unhealthy", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Unavailable", doc.RootElement.GetProperty("database").GetString());
        Assert.DoesNotContain("SecretPassword123", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", json, StringComparison.OrdinalIgnoreCase);
    }
}
