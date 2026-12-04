using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Domain.Entities;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace EduLab.Tests.Services;

public class ExternalLoginServiceTests
{
    private readonly ExternalLoginService _service;

    public ExternalLoginServiceTests()
    {
        var userManager = TestData.MockUserManager();
        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
            new Mock<IHttpContextAccessor>().Object,
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            new Mock<IOptions<IdentityOptions>>().Object,
            Mock.Of<ILogger<SignInManager<ApplicationUser>>>(),
            new Mock<IAuthenticationSchemeProvider>().Object,
            new Mock<IUserConfirmation<ApplicationUser>>().Object);

        _service = new ExternalLoginService(
            userManager.Object,
            signInManager.Object,
            TestData.NullLogger<ExternalLoginService>(),
            Mock.Of<ITokenService>(),
            Mock.Of<IEmailSender>(),
            Mock.Of<IEmailTemplateService>(),
            Mock.Of<IIpService>(),
            Mock.Of<ILinkBuilderService>());
    }

    [Fact]
    public async Task FindByExternalLoginAsync_NullProvider_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.FindByExternalLoginAsync(null, "key"));
    }

    [Fact]
    public async Task FindByExternalLoginAsync_EmptyKey_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.FindByExternalLoginAsync("Google", ""));
    }

    [Fact]
    public void ConfigureExternalAuthProperties_NullProvider_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => _service.ConfigureExternalAuthProperties(null, "https://return"));
    }

    [Fact]
    public void ConfigureExternalAuthProperties_EmptyRedirectUrl_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => _service.ConfigureExternalAuthProperties("Google", ""));
    }

    [Fact]
    public async Task ExternalLoginSignInAsync_EmptyProvider_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.ExternalLoginSignInAsync("", "key", false));
    }

    [Fact]
    public async Task AddExternalLoginAsync_NullUser_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => _service.AddExternalLoginAsync(null, null));
    }

    [Fact]
    public async Task HandleExternalLoginCallbackAsync_EmptyRemoteError_ProceedsToExternalLoginInfo()
    {
        var userManager = TestData.MockUserManager();
        var user = TestData.User("ext-1", "External User");
        user.Email = "ext@example.com";
        userManager.Setup(x => x.FindByLoginAsync("Google", "google-key-1")).ReturnsAsync(user);
        userManager.Setup(x => x.IsLockedOutAsync(user)).ReturnsAsync(false);
        userManager.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string> { "Student" });
        userManager.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(false);

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
            new Mock<IHttpContextAccessor>().Object,
            new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>().Object,
            new Mock<IOptions<IdentityOptions>>().Object,
            Mock.Of<ILogger<SignInManager<ApplicationUser>>>(),
            new Mock<IAuthenticationSchemeProvider>().Object,
            new Mock<IUserConfirmation<ApplicationUser>>().Object);

        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]
        {
            new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Email, "ext@example.com")
        }, "Google"));
        var info = new ExternalLoginInfo(principal, "Google", "google-key-1", "Google");

        signInManager.Setup(x => x.GetExternalLoginInfoAsync(null)).ReturnsAsync(info);
        signInManager.Setup(x => x.ExternalLoginSignInAsync("Google", "google-key-1", false))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        signInManager.Setup(x => x.UpdateExternalAuthenticationTokensAsync(info))
            .ReturnsAsync(IdentityResult.Success);

        var tokenService = new Mock<ITokenService>();
        tokenService.Setup(x => x.GenerateAccessToken(user)).ReturnsAsync("jwt-ext-token");
        tokenService.Setup(x => x.GenerateRefreshToken()).Returns("refresh-ext-token");

        var svc = new ExternalLoginService(
            userManager.Object,
            signInManager.Object,
            TestData.NullLogger<ExternalLoginService>(),
            tokenService.Object,
            Mock.Of<IEmailSender>(),
            Mock.Of<IEmailTemplateService>(),
            Mock.Of<IIpService>(),
            Mock.Of<ILinkBuilderService>());

        var result = await svc.HandleExternalLoginCallbackAsync(string.Empty, "/Learner/Auth/ExternalLoginCallbackFromApi");

        Assert.Equal("ext@example.com", result.Email);
        Assert.Equal("jwt-ext-token", result.Token);
        Assert.Equal("refresh-ext-token", result.RefreshToken);
    }
}
