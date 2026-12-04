using EduLab_API;
using EduLab_API.MappingConfig;
using EduLab_API.Settings;
using EduLab_API.Errors;
using EduLab_Application.Config;
using EduLab_Application.Utitlites;
using EduLab_Domain;
using EduLab_Domain.Entities;
using EduLab_Infrastructure.Config;
using EduLab_Infrastructure.DB;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Stripe;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Localization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();
var trustedProxyAddresses = builder.Configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [];
if (trustedProxyAddresses.Length > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        foreach (var address in trustedProxyAddresses)
            options.KnownProxies.Add(IPAddress.Parse(address));
    });
}

// Validate critical configuration at startup
var jwtKey = builder.Configuration["Jwt:Key"] ?? builder.Configuration["JWT:Key"];
var defaultConnectionString = builder.Configuration.GetConnectionString("DefaultConnectionString");
var isNonProdTestOrDev = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing");

if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException("Configuration error: 'Jwt:Key' must be configured (e.g., via User Secrets or environment variables) and be at least 32 bytes.");
}

if (!isNonProdTestOrDev)
{
    if (jwtKey.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Configuration error: 'Jwt:Key' still contains a placeholder value in a non-development environment.");
    if (string.IsNullOrWhiteSpace(defaultConnectionString) || defaultConnectionString.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Configuration error: 'ConnectionStrings:DefaultConnectionString' must be configured without placeholders.");
}

// Add services to the container.
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddApplicationServices();
builder.Services.AddAutoMapper(cfg => { }, typeof(MappingConfig).Assembly);
builder.Services.Configure<StripeSettings>(builder.Configuration.GetSection("Stripe"));
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 524288000; // 500MB
});
builder.Services.AddControllers(options =>
{
    options.Conventions.Add(new EduLab_API.Authorization.AdminAreaAuthorizationConvention());
    options.Filters.Add<EduLab_API.Errors.ApiResponseStatusFilter>();
});
builder.Services.AddMemoryCache(options =>
{
    options.SizeLimit = 4096;
});
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.AddHttpClient();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthPolicy", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Environment.IsEnvironment("Testing") ? 100 : 15,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminArea", policy =>
        policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(EduLab_Application.Common.Constants.SD.Admin) ||
            ctx.User.Claims.Any(c =>
                EduLab_Application.Common.Constants.AdminClaims.All.Contains(c.Type, StringComparer.OrdinalIgnoreCase) &&
                string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))));

    foreach (var claimType in EduLab_Application.Common.Constants.AdminClaims.All)
    {
        options.AddPolicy(claimType, policy =>
            policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(EduLab_Application.Common.Constants.SD.Admin) ||
                ctx.User.Claims.Any(c =>
                    string.Equals(c.Type, claimType, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(c.Value, "true", StringComparison.OrdinalIgnoreCase))));
    }
});

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(@"C:\KeyRing\EduLab"))
    .SetApplicationName("EduLabSharedCookie");

// 🔑 JWT Authentication
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateAudience = true,
            ValidateIssuer = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidIssuer = builder.Configuration["JWT:Issuer"],
            ValidAudiences = new[] { builder.Configuration["JWT:Audience"]!, "edulab-signalr" },
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["JWT:Key"]!)
            ),
            NameClaimType = ClaimTypes.NameIdentifier,
            RoleClaimType = ClaimTypes.Role
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // SignalR clients send the token via the "access_token" query string
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var path = context.HttpContext.Request.Path;
                var principal = context.Principal;
                var purpose = principal?.FindFirst("purpose")?.Value;
                var isSignalRTicket = string.Equals(purpose, "signalr", StringComparison.OrdinalIgnoreCase)
                    || principal?.HasClaim("aud", "edulab-signalr") == true;

                if (path.StartsWithSegments("/hubs"))
                {
                    if (!isSignalRTicket || !path.StartsWithSegments("/hubs/support"))
                    {
                        context.Fail("SignalR connections require a SignalR-scoped ticket for /hubs/support.");
                        return;
                    }

                    var hubClaim = principal?.FindFirst("hub")?.Value;
                    if (!string.IsNullOrEmpty(hubClaim) && !path.StartsWithSegments(hubClaim))
                    {
                        context.Fail("SignalR ticket is not valid for this hub.");
                        return;
                    }

                    var uid = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? principal?.FindFirst("sub")?.Value;
                    if (!string.IsNullOrEmpty(uid))
                    {
                        var userManager = context.HttpContext.RequestServices.GetService<UserManager<ApplicationUser>>();
                        if (userManager != null)
                        {
                            var user = await userManager.FindByIdAsync(uid);
                            if (user != null && (user.IsBanned || await userManager.IsLockedOutAsync(user)))
                            {
                                context.Fail("Account is banned or locked.");
                                return;
                            }
                        }
                    }
                }
                else if (isSignalRTicket)
                {
                    context.Fail("SignalR tickets cannot authenticate REST API requests.");
                }
            }
        };
    })
    .AddFacebook(facebookOptions =>
    {
        facebookOptions.AppId = builder.Configuration["Authentication:Facebook:AppId"] ?? string.Empty;
        facebookOptions.AppSecret = builder.Configuration["Authentication:Facebook:AppSecret"] ?? string.Empty;
        facebookOptions.Scope.Add("email");
    })
    .AddGoogle(googleOptions =>
    {
        googleOptions.ClientId = builder.Configuration["Authentication:Google:ClientId"] ?? string.Empty;
        googleOptions.ClientSecret = builder.Configuration["Authentication:Google:ClientSecret"] ?? string.Empty;
    })
    .AddMicrosoftAccount(options =>
    {
        options.ClientId =
            builder.Configuration["Authentication:Microsoft:ClientId"] ?? string.Empty;

        options.ClientSecret =
            builder.Configuration["Authentication:Microsoft:ClientSecret"] ?? string.Empty;

        options.CallbackPath = "/signin-microsoft";
    });

// =======================
// OpenAPI + Scalar
// =======================
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info = new OpenApiInfo
        {
            Title = "EduLab API",
            Version = "v1",
            Description = "Education Lab API Documentation"
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
        {
            ["Bearer"] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Bearer {your JWT token}"
            }
        };

        foreach (var path in document.Paths.Values)
        {
            if (path.Operations == null) continue;
            foreach (var operation in path.Operations)
            {
                operation.Value.Security = new List<OpenApiSecurityRequirement>
                {
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Bearer", document)] = new List<string>()
                    }
                };
            }
        }

        return Task.CompletedTask;
    });
});

StripeConfiguration.ApiKey = builder.Configuration.GetSection("Stripe:SecretKey").Get<string>();

// Real-time support chat
builder.Services.AddSignalR();

// CORS — allows the MVC app (browser) to call the API directly for SignalR (exact origin match only)
var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
var allowedOrigins = (configuredOrigins is { Length: > 0 })
    ? configuredOrigins
    : new[]
    {
        "https://edulab.runasp.net",
        "http://edulab.runasp.net",
        "https://localhost:7204",
        "http://localhost:5154"
    };

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowMvcApp", policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

// Localization — register IStringLocalizer for EmailResources (resx files inside EduLab_Application)
builder.Services.AddLocalization();

// Localization — detect user language from Accept-Language header
var supportedCultures = new[] { "ar", "en", "zh", "nl", "fr", "de", "hi", "id", "it", "ja", "ko", "ms", "pt", "ru", "es", "vi", "tr", "uk", "ur", "pl" };
var requestLocalizationOptions = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("en"),
    SupportedCultures = supportedCultures.Select(c => new CultureInfo(c)).ToList(),
    SupportedUICultures = supportedCultures.Select(c => new CultureInfo(c)).ToList(),
    RequestCultureProviders = new List<IRequestCultureProvider>
    {
        new AcceptLanguageHeaderRequestCultureProvider()
    }
};

var app = builder.Build();
app.UseExceptionHandler();
if (trustedProxyAddresses.Length > 0)
    app.UseForwardedHeaders();

var applyMigrationsOnStartup = app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedDemoDataOnStartup = app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Database:SeedDemoData");

if (!app.Environment.IsEnvironment("Testing") && (applyMigrationsOnStartup || seedDemoDataOnStartup))
{
    using var scope = app.Services.CreateScope();
    var services = scope.ServiceProvider;
    try
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();

        await DbInitializer.InitializeAsync(db, userManager, roleManager, applyMigrationsOnStartup, seedDemoDataOnStartup);
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "حدث خطأ أثناء تهيئة قاعدة البيانات");
        throw;
    }
}

app.UseHttpsRedirection();

app.Use(async (context, next) =>
{
    context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
    context.Response.Headers.TryAdd("X-Frame-Options", "DENY");
    context.Response.Headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
    context.Response.Headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    await next();
});

app.UseResponseCompression();

app.UseRequestLocalization(requestLocalizationOptions);

// Block direct anonymous static file access to private lecture resources, protected videos, instructor CVs, and certificates
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/Resources", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Videos/Courses", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Videos/Lectures", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/cvs", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Images/cv-files", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/uploads/certificates", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(
        app.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")),
    RequestPath = "",
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.Append("Cache-Control", "public,max-age=604800");
        ctx.Context.Response.Headers.TryAdd("X-Content-Type-Options", "nosniff");
    }
});

app.UseRouting();

app.UseCors("AllowMvcApp");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<EduLab_API.Hubs.SupportHub>("/hubs/support");

app.MapGet("/health", async (ApplicationDbContext db, CancellationToken cancellationToken) =>
{
    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

    try
    {
        var canConnect = await db.Database.CanConnectAsync(timeoutCts.Token);
        return canConnect
            ? Results.Ok(new { status = "Healthy", database = "Connected" })
            : Results.Json(new { status = "Unhealthy", database = "Unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch
    {
        return Results.Json(new { status = "Unhealthy", database = "Unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();

// Scalar endpoints
app.MapOpenApi();
app.MapScalarApiReference(options =>
{
    options.Title = "EduLab API Docs";
    options.Theme = ScalarTheme.BluePlanet;
});

app.MapGet("/", context =>
{
    context.Response.Redirect("/scalar");
    return Task.CompletedTask;
});

app.Run();

public partial class Program { }
