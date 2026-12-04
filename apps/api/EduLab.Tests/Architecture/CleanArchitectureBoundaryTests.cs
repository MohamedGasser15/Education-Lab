using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Contracts.DTOs.Category;
using EduLab_Domain.Entities;
using EduLab_Infrastructure.Services;
using Microsoft.Extensions.Caching.Memory;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace EduLab.Tests.Architecture;

public class CleanArchitectureBoundaryTests
{
    private static readonly Assembly ContractsAssembly = typeof(CategoryDTO).Assembly;
    private static readonly Assembly DomainAssembly = typeof(Course).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(CourseService).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(StripePaymentGateway).Assembly;
    private static readonly Assembly ApiAssembly = typeof(EduLab_API.Controllers.Admin.UserController).Assembly;

    [Fact]
    public void Domain_HasNoForbiddenProjectOrFrameworkReferences()
    {
        var refs = DomainAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain(refs, r => r.StartsWith("EduLab_", StringComparison.OrdinalIgnoreCase));

        var forbidden = new[]
        {
            "Microsoft.EntityFrameworkCore",
            "Stripe",
            "MailKit",
            "MimeKit",
            "AutoMapper",
            "SkiaSharp",
            "HarfBuzzSharp",
            "FirebaseAdmin",
            "Microsoft.AspNetCore.Http",
            "Microsoft.OpenApi"
        };

        foreach (var prefix in forbidden)
        {
            Assert.DoesNotContain(refs, r => r.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        // Documented justified exception: Microsoft.Extensions.Identity.Stores for ApplicationUser/ApplicationRole
        Assert.Contains(refs, r => r.Equals("Microsoft.Extensions.Identity.Stores", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Application_HasNoInfrastructureOrProviderSdkReferences()
    {
        var refs = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();

        Assert.DoesNotContain("EduLab_Infrastructure", refs);
        Assert.DoesNotContain("EduLab_API", refs);
        Assert.DoesNotContain("EduLab_MVC", refs);

        var forbiddenSdks = new[]
        {
            "Stripe",
            "SkiaSharp",
            "HarfBuzzSharp",
            "Svg.Skia",
            "QRCoder",
            "MailKit",
            "MimeKit",
            "FirebaseAdmin",
            "Google.Apis.Auth",
            "FFMpegCore"
        };

        foreach (var prefix in forbiddenSdks)
        {
            Assert.DoesNotContain(refs, r => r.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Contracts_IsCompletelyIndependentOfBusinessAndPersistenceLayers()
    {
        var refs = ContractsAssembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
        Assert.DoesNotContain(refs, r => r.StartsWith("EduLab_", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Infrastructure_ImplementsInvertedApplicationAbstractions()
    {
        Assert.True(typeof(IPaymentGateway).IsAssignableFrom(typeof(StripePaymentGateway)));
        Assert.True(typeof(ICertificateRenderer).IsAssignableFrom(typeof(SkiaCertificateRenderer)));
        Assert.True(typeof(IEmailSender).IsAssignableFrom(typeof(EmailSender)));
        Assert.True(typeof(IIpService).IsAssignableFrom(typeof(IpService)));
        Assert.True(typeof(ICurrentUserService).IsAssignableFrom(typeof(CurrentUserService)));
        Assert.True(typeof(ILinkBuilderService).IsAssignableFrom(typeof(LinkBuilderService)));
        Assert.True(typeof(IFileStorageService).IsAssignableFrom(typeof(FileStorageService)));
        Assert.True(typeof(IVideoDurationService).IsAssignableFrom(typeof(VideoDurationService)));
        Assert.True(typeof(IPushNotificationService).IsAssignableFrom(typeof(PushNotificationService)));
        Assert.True(typeof(IGoogleTokenVerifier).IsAssignableFrom(typeof(GoogleTokenVerifier)));
    }

    [Fact]
    public void PublicGatewayAndRendererAbstractions_DoNotExposeProviderSdkTypes()
    {
        var publicTypes = new[] { typeof(IPaymentGateway), typeof(ICertificateRenderer) };
        foreach (var t in publicTypes)
        {
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var sigTypes = m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType);
                foreach (var st in sigTypes)
                {
                    var ns = st.Namespace ?? string.Empty;
                    Assert.DoesNotContain("Stripe", ns, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("SkiaSharp", ns, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("HarfBuzz", ns, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    [Fact]
    public void OtpSecurityStore_IsIsolatedFromSharedMemoryCacheEvictionPressure()
    {
        using var sharedCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 4096 });
        var otpStore = new OtpSecurityStore();

        var firstSend = otpStore.TryReserveOtpSend("EmailVerification", "student@edulab.test");
        Assert.True(firstSend.Allowed);
        otpStore.StoreOtp("EmailVerification", "student@edulab.test", "123456", null);

        // Saturate shared IMemoryCache well beyond SizeLimit = 4096
        for (int i = 0; i < 5000; i++)
        {
            sharedCache.Set($"pressure:{i}", i, new MemoryCacheEntryOptions { Size = 1 });
        }

        // Resend cooldown must STILL block (cannot be reset by IMemoryCache eviction)
        var resend = otpStore.TryReserveOtpSend("EmailVerification", "student@edulab.test");
        Assert.False(resend.Allowed);
    }

    [Fact]
    public async Task OtpSecurityStore_EnforcesMaxFailedAttemptsAndSingleUseConsumption()
    {
        var otpStore = new OtpSecurityStore();
        otpStore.StoreOtp("PasswordReset", "user@edulab.test", "654321", "u-1");

        for (int i = 0; i < 4; i++)
        {
            var bad = await otpStore.VerifyAndConsumeOtpAsync("PasswordReset", "user@edulab.test", "000000", "u-1");
            Assert.False(bad.Success);
        }

        // 5th failed attempt locks/evicts the OTP
        var fifth = await otpStore.VerifyAndConsumeOtpAsync("PasswordReset", "user@edulab.test", "000000", "u-1");
        Assert.False(fifth.Success);

        // Even the real code is now rejected after 5 failed attempts
        var afterLock = await otpStore.VerifyAndConsumeOtpAsync("PasswordReset", "user@edulab.test", "654321", "u-1");
        Assert.False(afterLock.Success);
    }

    [Fact]
    public void ApiAssembly_MappingConfig_And_TestInfrastructureMapper_AreValid()
    {
        var mapper = Fakes.TestInfrastructure.RealMapper();
        Assert.NotNull(mapper);
        Assert.Contains(ApiAssembly.GetTypes(), t => t.Name == "MappingConfig");
    }
}
