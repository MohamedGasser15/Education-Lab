using EduLab_Application.Common;
using EduLab_Application.ServiceInterfaces;
using Microsoft.AspNetCore.Http;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Services
{
    /// <summary>
    /// Service implementation for file storage operations
    /// </summary>
    public class FileStorageService : IFileStorageService
    {
        private readonly string _webRootPath;

        public FileStorageService(string? webRootPath = null)
        {
            _webRootPath = string.IsNullOrWhiteSpace(webRootPath) ? "wwwroot" : webRootPath;
        }

        public async Task<string?> UploadFileAsync(IFormFile file, string folder, CancellationToken cancellationToken = default)
        {
            if (file == null || file.Length == 0)
                return null;

            var sanitizedFolder = SanitizeFolder(folder);
            var category = FileValidationHelper.InferCategoryFromFolder(sanitizedFolder);

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();
            var headerLen = Math.Min(bytes.Length, 16);
            var ext = FileValidationHelper.ValidateAndGetExtension(file, category, bytes.AsSpan(0, headerLen));

            var folderPath = FileValidationHelper.ResolveSafePath(_webRootPath, sanitizedFolder)
                ?? throw new ArgumentException("Invalid target folder.");

            if (!Directory.Exists(folderPath))
            {
                Directory.CreateDirectory(folderPath);
            }

            var fileName = $"{Guid.NewGuid()}{ext}";
            var filePath = Path.Combine(folderPath, fileName);

            await File.WriteAllBytesAsync(filePath, bytes, cancellationToken);

            return $"/{sanitizedFolder.Replace('\\', '/')}/{fileName}";
        }

        public async Task<string?> UploadBase64FileAsync(string base64String, string folder, string fileExtension, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(base64String))
                return null;

            var sanitizedFolder = SanitizeFolder(folder);
            var parts = base64String.Split(',');
            var base64Data = parts.Length > 1 ? parts[1] : throw new IndexOutOfRangeException("Invalid base64 data URI.");
            var bytes = Convert.FromBase64String(base64Data);

            var ext = Path.GetExtension(fileExtension ?? string.Empty).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext) || !FileValidationHelper.MatchesMagicBytes(ext, bytes.AsSpan(0, Math.Min(bytes.Length, 16))))
            {
                throw new ArgumentException("Invalid or unsupported base64 file content.");
            }

            var folderPath = FileValidationHelper.ResolveSafePath(_webRootPath, sanitizedFolder)
                ?? throw new ArgumentException("Invalid target folder.");

            if (!Directory.Exists(folderPath))
            {
                Directory.CreateDirectory(folderPath);
            }

            var fileName = $"{Guid.NewGuid()}{ext}";
            var filePath = Path.Combine(folderPath, fileName);

            await File.WriteAllBytesAsync(filePath, bytes, cancellationToken);
            return $"/{sanitizedFolder.Replace('\\', '/')}/{fileName}";
        }

        public bool DeleteFile(string fileUrl) => DeleteFromWwwRoot(fileUrl);
        public bool DeleteFileIfExists(string fileUrl) => DeleteFromWwwRoot(fileUrl);
        public bool DeleteVideoFile(string videoUrl) => DeleteFromWwwRoot(videoUrl);
        public bool DeleteVideoFileIfExists(string videoUrl) => DeleteFromWwwRoot(videoUrl);

        private bool DeleteFromWwwRoot(string? fileUrl)
        {
            if (string.IsNullOrWhiteSpace(fileUrl) || fileUrl == "/Images/Courses/default.jpg")
                return false;

            try
            {
                var safePath = FileValidationHelper.ResolveSafePath(_webRootPath, fileUrl);
                if (safePath == null)
                    return false;

                if (File.Exists(safePath))
                {
                    File.Delete(safePath);
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static string SanitizeFolder(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                throw new ArgumentException("Target folder is required.");
            return folder.Trim().Trim('/', '\\');
        }
    }
}