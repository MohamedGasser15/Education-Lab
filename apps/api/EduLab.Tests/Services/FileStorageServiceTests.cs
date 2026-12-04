using EduLab_Application.Services;
using EduLab_Infrastructure.Services;
using EduLab_Domain.Entities;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace EduLab.Tests.Services;

public class FileStorageServiceTests
{
    private readonly FileStorageService _service;

    public FileStorageServiceTests()
    {
        _service = new FileStorageService();
    }

    [Fact]
    public async Task UploadFileAsync_NullFile_ReturnsNull()
    {
        var result = await _service.UploadFileAsync(null!, "users");

        Assert.Null(result);
    }

    [Fact]
    public async Task UploadFileAsync_EmptyFile_ReturnsNull()
    {
        var file = new Mock<IFormFile>();
        file.Setup(x => x.Length).Returns(0);

        var result = await _service.UploadFileAsync(file.Object, "users");

        Assert.Null(result);
    }

    [Fact]
    public async Task UploadFileAsync_SavesFileAndReturnsUrl()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"edulab-test-{Guid.NewGuid():N}");
        var webRoot = Path.Combine(tempRoot, "wwwroot");
        Directory.CreateDirectory(webRoot);
        try
        {
            var service = new FileStorageService(webRoot);

            var content = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
            var file = new Mock<IFormFile>();
            file.Setup(x => x.Length).Returns(content.Length);
            file.Setup(x => x.FileName).Returns("avatar.png");
            file.Setup(x => x.CopyToAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                .Callback<Stream, CancellationToken>((stream, _) => stream.Write(content, 0, content.Length))
                .Returns(Task.CompletedTask);

            var result = await service.UploadFileAsync(file.Object, "users");

            Assert.NotNull(result);
            Assert.StartsWith("/users/", result);
            Assert.EndsWith(".png", result);

            var savedPath = Path.Combine(webRoot, "users", Path.GetFileName(result));
            Assert.True(File.Exists(savedPath));
            Assert.Equal(content, File.ReadAllBytes(savedPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public async Task UploadBase64FileAsync_WithoutDataPrefix_Throws()
    {
        await Assert.ThrowsAsync<IndexOutOfRangeException>(
            () => _service.UploadBase64FileAsync("not-base64!!", "users", "test.png"));
    }

    [Fact]
    public async Task UploadBase64FileAsync_ValidBase64_SavesFile()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"edulab-test-{Guid.NewGuid():N}");
        var webRoot = Path.Combine(tempRoot, "wwwroot");
        Directory.CreateDirectory(webRoot);
        try
        {
            var service = new FileStorageService(webRoot);

            var pdfBytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n");
            var result = await service.UploadBase64FileAsync(
                $"data:application/pdf;base64,{Convert.ToBase64String(pdfBytes)}", "cvs", ".pdf");

            Assert.NotNull(result);
            Assert.StartsWith("/cvs/", result);
            Assert.True(File.Exists(Path.Combine(webRoot, "cvs", Path.GetFileName(result))));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
    }

    [Fact]
    public void DeleteFile_NonExistingUrl_ReturnsFalse()
    {
        var result = _service.DeleteFile("/users/does-not-exist.png");

        Assert.False(result);
    }

    [Fact]
    public void DeleteFile_ExistingFile_ReturnsTrue()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"edulab-test-{Guid.NewGuid():N}");
        var webRoot = Path.Combine(tempRoot, "wwwroot");
        var folder = Path.Combine(webRoot, "users");
        Directory.CreateDirectory(folder);
        var filePath = Path.Combine(folder, "file.txt");
        File.WriteAllText(filePath, "x");
        try
        {
            var service = new FileStorageService(webRoot);

            var result = service.DeleteFile("/users/file.txt");

            Assert.True(result);
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
    }
}
