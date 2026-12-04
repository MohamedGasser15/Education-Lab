using Microsoft.AspNetCore.Http;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EduLab_Application.Common
{
    public enum UploadFileCategory
    {
        Image,
        Video,
        Document,
        Resource
    }

    /// <summary>
    /// Centralized file upload validation (extension allowlist, magic-byte inspection, size caps)
    /// and canonical path-containment resolution.
    /// </summary>
    public static class FileValidationHelper
    {
        public const long MaxImageBytes = 10 * 1024 * 1024;     // 10 MB
        public const long MaxDocumentBytes = 10 * 1024 * 1024;  // 10 MB
        public const long MaxResourceBytes = 100 * 1024 * 1024; // 100 MB
        public const long MaxVideoBytes = 500 * 1024 * 1024;    // 500 MB

        private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".gif"
        };

        private static readonly HashSet<string> AllowedVideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".webm", ".mov", ".mkv", ".avi"
        };

        private static readonly HashSet<string> AllowedDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".doc", ".docx"
        };

        private static readonly HashSet<string> AllowedResourceExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".zip", ".rar", ".7z", ".txt", ".md",
            ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx",
            ".jpg", ".jpeg", ".png", ".webp", ".mp3", ".mp4"
        };

        public static UploadFileCategory InferCategoryFromFolder(string? folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
                return UploadFileCategory.Resource;

            var f = folder.Trim().ToLowerInvariant();
            if (f.Contains("video"))
                return UploadFileCategory.Video;
            if (f.Contains("cv") || f.Contains("application"))
                return UploadFileCategory.Document;
            if (f.Contains("resource"))
                return UploadFileCategory.Resource;
            if (f.Contains("image") || f.Contains("user") || f.Contains("profile") || f.Contains("setting") || f.Contains("course") || f.Contains("category"))
                return UploadFileCategory.Image;

            return UploadFileCategory.Resource;
        }

        public static string ValidateAndGetExtension(IFormFile file, UploadFileCategory category, ReadOnlySpan<byte> headerBytes)
        {
            if (file == null || file.Length <= 0)
                throw new ArgumentException("File is empty.");

            var maxBytes = category switch
            {
                UploadFileCategory.Image => MaxImageBytes,
                UploadFileCategory.Document => MaxDocumentBytes,
                UploadFileCategory.Video => MaxVideoBytes,
                _ => MaxResourceBytes
            };

            if (file.Length > maxBytes)
                throw new ArgumentException($"File size exceeds the maximum allowed limit ({maxBytes / (1024 * 1024)} MB).");

            var ext = Path.GetExtension(file.FileName ?? string.Empty);
            if (string.IsNullOrWhiteSpace(ext))
                throw new ArgumentException("File extension is required.");

            var allowed = category switch
            {
                UploadFileCategory.Image => AllowedImageExtensions,
                UploadFileCategory.Video => AllowedVideoExtensions,
                UploadFileCategory.Document => AllowedDocumentExtensions,
                _ => AllowedResourceExtensions
            };

            if (!allowed.Contains(ext))
                throw new ArgumentException($"File extension '{ext}' is not permitted for this upload type.");

            if (!MatchesMagicBytes(ext, headerBytes))
                throw new ArgumentException($"File content does not match the declared '{ext}' file type.");

            return ext.ToLowerInvariant();
        }

        public static bool MatchesMagicBytes(string extension, ReadOnlySpan<byte> header)
        {
            if (header.Length == 0)
                return false;

            var ext = extension.ToLowerInvariant();
            return ext switch
            {
                ".jpg" or ".jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
                ".png" => header.Length >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                                             && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A,
                ".gif" => header.Length >= 6 && (Encoding.ASCII.GetString(header[..6]) is "GIF87a" or "GIF89a"),
                ".webp" => header.Length >= 12 && Encoding.ASCII.GetString(header[..4]) == "RIFF" && Encoding.ASCII.GetString(header[8..12]) == "WEBP",
                ".pdf" => header.Length >= 5 && Encoding.ASCII.GetString(header[..5]) == "%PDF-",
                ".zip" or ".docx" or ".pptx" or ".xlsx" => header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B
                                                                             && (header[2] == 0x03 || header[2] == 0x05 || header[2] == 0x07),
                ".doc" or ".ppt" or ".xls" => header.Length >= 4 && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0,
                ".rar" => header.Length >= 4 && header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21,
                ".7z" => header.Length >= 6 && header[0] == 0x37 && header[1] == 0x7A && header[2] == 0xBC && header[3] == 0xAF && header[4] == 0x27 && header[5] == 0x1C,
                ".mp4" or ".mov" => header.Length >= 8 && Encoding.ASCII.GetString(header[4..8]) == "ftyp",
                ".webm" or ".mkv" => header.Length >= 4 && header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3,
                ".avi" => header.Length >= 12 && Encoding.ASCII.GetString(header[..4]) == "RIFF" && Encoding.ASCII.GetString(header[8..12]) == "AVI ",
                ".mp3" => (header.Length >= 3 && Encoding.ASCII.GetString(header[..3]) == "ID3") || (header.Length >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0),
                ".txt" or ".md" => !ContainsNullByte(header),
                _ => false
            };
        }

        private static bool ContainsNullByte(ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                if (b == 0) return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves a relative URL/path under <paramref name="rootDirectory"/> and guarantees canonical containment.
        /// Returns null if the path escapes <paramref name="rootDirectory"/>.
        /// </summary>
        public static string? ResolveSafePath(string rootDirectory, string? relativeUrl)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(relativeUrl))
                return null;

            var cleanRelative = relativeUrl.Trim().TrimStart('/', '\\')
                .Replace('/', Path.DirectorySeparatorChar)
                .Replace('\\', Path.DirectorySeparatorChar);

            if (string.IsNullOrWhiteSpace(cleanRelative) || Path.IsPathRooted(cleanRelative))
                return null;

            var rootFullPath = Path.GetFullPath(rootDirectory);
            if (!rootFullPath.EndsWith(Path.DirectorySeparatorChar))
                rootFullPath += Path.DirectorySeparatorChar;

            var candidateFullPath = Path.GetFullPath(Path.Combine(rootFullPath, cleanRelative));
            return candidateFullPath.StartsWith(rootFullPath, StringComparison.OrdinalIgnoreCase)
                ? candidateFullPath
                : null;
        }
    }
}
