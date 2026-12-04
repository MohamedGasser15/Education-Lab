using EduLab_Application.Services;
using EduLab_Infrastructure.Services;
using SkiaSharp;
using Xunit;

namespace EduLab.Tests.Services;

public class CertificateTypefaceProviderTests
{
    private readonly string _fontsDir;

    public CertificateTypefaceProviderTests()
    {
        _fontsDir = Path.Combine(Path.GetTempPath(), "edulab-fonts-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_fontsDir);
    }

    private static string ResolveFontsFixtureDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "apps", "api", "EduLab_API", "wwwroot", "fonts");
            if (Directory.Exists(candidate))
                return candidate;

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not locate 'apps/api/EduLab_API/wwwroot/fonts' from '{AppContext.BaseDirectory}'.");
    }

    private static string RealFont(string name) =>
        Path.Combine(ResolveFontsFixtureDir(), name);

    [Fact]
    public void HealthyInter_ResolvesToInter()
    {
        File.Copy(RealFont("Inter-700.ttf"), Path.Combine(_fontsDir, "Inter-700.ttf"));

        var (typeface, path) = CertificateTypefaceProvider.ResolveWithSource("Inter", 700, _fontsDir);

        Assert.NotNull(typeface);
        Assert.Contains("Inter", typeface.FamilyName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Inter-700.ttf", path);
    }

    [Fact]
    public void MissingInterFile_FallsBackToCairoBold()
    {
        File.Copy(RealFont("Cairo-Bold.ttf"), Path.Combine(_fontsDir, "Cairo-Bold.ttf"));

        var (typeface, path) = CertificateTypefaceProvider.ResolveWithSource("Inter", 700, _fontsDir);

        Assert.NotNull(typeface);
        Assert.Contains("Cairo", typeface.FamilyName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Cairo-Bold.ttf", path);
    }

    [Fact]
    public void MisnamedFontFile_FallsBackToCairoBold()
    {
        File.Copy(RealFont("Cairo-Bold.ttf"), Path.Combine(_fontsDir, "Inter-700.ttf"));
        File.Copy(RealFont("Cairo-Bold.ttf"), Path.Combine(_fontsDir, "Cairo-Bold.ttf"));

        var (typeface, path) = CertificateTypefaceProvider.ResolveWithSource("Inter", 700, _fontsDir);

        Assert.NotNull(typeface);
        Assert.Contains("Cairo", typeface.FamilyName, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Cairo-Bold.ttf", path);
    }

    [Fact]
    public void NoFontFilesAtAll_ReturnsOsDefaultWithNullPath()
    {
        var (typeface, path) = CertificateTypefaceProvider.ResolveWithSource("Inter", 700, _fontsDir);

        Assert.NotNull(typeface);
        Assert.Null(path);
    }

    [Fact]
    public void UnknownFamily_ReturnsOsDefaultWithNullPath()
    {
        File.Copy(RealFont("Inter-700.ttf"), Path.Combine(_fontsDir, "Inter-700.ttf"));

        var (typeface, path) = CertificateTypefaceProvider.ResolveWithSource("SomeOther", 700, _fontsDir);

        Assert.NotNull(typeface);
        Assert.Null(path);
    }
}