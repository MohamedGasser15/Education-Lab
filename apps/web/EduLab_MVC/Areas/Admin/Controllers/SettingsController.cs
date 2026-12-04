using EduLab_MVC.Common;
using EduLab_MVC.Models.DTOs.Settings;
using EduLab_MVC.Resources;
using EduLab_MVC.Services.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace EduLab_MVC.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = "AdminArea")]
    /// <summary>
    /// Manages global site settings from the admin panel.
    /// </summary>
    public class SettingsController : Controller
    {
        private readonly ISiteSettingsService _siteSettingsService;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<SettingsController> _logger;
        private readonly IStringLocalizer<SharedResources> _localizer;

        public SettingsController(ISiteSettingsService siteSettingsService, IWebHostEnvironment env, ILogger<SettingsController> logger, IStringLocalizer<SharedResources> localizer)
        {
            _siteSettingsService = siteSettingsService;
            _env = env;
            _logger = logger;
            _localizer = localizer;
        }

        public async Task<IActionResult> Index()
        {
            if (!User.HasClaim(c => c.Type == "ViewSiteSettings"))
                return Forbid();

            var settings = await _siteSettingsService.GetSettingsAsync();
            return View(settings ?? new SiteSettingsDTO());
        }

        [HttpPost]
        public async Task<IActionResult> Save([FromBody] SiteSettingsDTO dto)
        {
            if (!User.HasClaim(c => c.Type == "EditSiteSettings"))
                return Json(new { success = false, message = _localizer["NoPermissionEditSettings"].Value });

            try
            {
                var result = await _siteSettingsService.UpdateSettingsAsync(dto);
                if (result)
                    return Json(new { success = true, message = _localizer["SettingsSavedSuccessfully"].Value });

                return Json(new { success = false, message = _localizer["FailedToSaveSettings"].Value });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving settings");
                return Json(new { success = false, message = _localizer["ErrorSavingSettings"].Value });
            }
        }

        [HttpPost]
        public async Task<IActionResult> UploadImage(IFormFile file)
        {
            try
            {
                if (file == null || file.Length == 0)
                    return Json(new { success = false, message = _localizer["NoFileProvided"].Value });

                const long maxBytes = 10 * 1024 * 1024;
                if (file.Length > maxBytes)
                    return Json(new { success = false, message = _localizer["ErrorUploadingImage"].Value });

                var ext = Path.GetExtension(file.FileName ?? string.Empty).ToLowerInvariant();
                var allowedExts = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
                if (!allowedExts.Contains(ext))
                    return Json(new { success = false, message = _localizer["ErrorUploadingImage"].Value });

                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer);
                var bytes = buffer.ToArray();
                if (!IsValidImageHeader(ext, bytes))
                    return Json(new { success = false, message = _localizer["ErrorUploadingImage"].Value });

                var uploadsDir = Path.Combine(_env.WebRootPath, "uploads", "settings");
                Directory.CreateDirectory(uploadsDir);

                var fileName = $"{Guid.NewGuid()}{ext}";
                var filePath = Path.Combine(uploadsDir, fileName);

                await System.IO.File.WriteAllBytesAsync(filePath, bytes);

                var url = $"/uploads/settings/{fileName}";
                _logger.LogInformation("Uploaded settings image: {Url}", url);

                return Json(new { success = true, url });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error uploading settings image");
                return Json(new { success = false, message = _localizer["ErrorUploadingImage"].Value });
            }
        }

        private static bool IsValidImageHeader(string ext, ReadOnlySpan<byte> header) => ext switch
        {
            ".jpg" or ".jpeg" => header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => header.Length >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                                         && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A,
            ".gif" => header.Length >= 6 && (System.Text.Encoding.ASCII.GetString(header[..6]) is "GIF87a" or "GIF89a"),
            ".webp" => header.Length >= 12 && System.Text.Encoding.ASCII.GetString(header[..4]) == "RIFF" && System.Text.Encoding.ASCII.GetString(header[8..12]) == "WEBP",
            _ => false
        };
    }
}
