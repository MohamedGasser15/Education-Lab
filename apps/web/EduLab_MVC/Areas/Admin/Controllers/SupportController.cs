using EduLab_MVC.Common;
using EduLab_MVC.Services.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System;
using System.Threading.Tasks;

namespace EduLab_MVC.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = "AdminArea")]
    /// <summary>
    /// Manages support conversations from the admin panel.
    /// </summary>
    public class SupportController : Controller
    {
        private readonly ISupportService _supportService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<SupportController> _logger;

        public SupportController(
            ISupportService supportService,
            IConfiguration configuration,
            ILogger<SupportController> logger)
        {
            _supportService = supportService;
            _configuration = configuration;
            _logger = logger;
        }

        [HttpGet]
        [Authorize(Policy = "ViewSupport")]
        public async Task<IActionResult> Index()
        {
            try
            {
                ViewBag.UnreadCount = await _supportService.GetAgentUnreadCountAsync();
                var apiBase = _configuration["ApiBaseUrl"] ?? "";
                ViewBag.ApiBaseUrl = apiBase.Replace("/api/", "").TrimEnd('/');
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading support inbox");
            }

            return View();
        }

        [HttpGet]
        [Authorize(Policy = "ViewSupport")]
        public async Task<IActionResult> GetConversations()
        {
            var conversations = await _supportService.GetAllConversationsAsync();
            return Json(conversations);
        }

        [HttpGet]
        [Authorize(Policy = "ViewSupport")]
        public async Task<IActionResult> GetConversation(int id)
        {
            var detail = await _supportService.GetConversationDetailAsync(id);
            return Json(detail);
        }

        [HttpPost]
        [Authorize(Policy = "HandleSupport")]
        public async Task<IActionResult> SendMessage(int id, [FromBody] string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return Json(new { success = false, message = "Message is required" });

            var message = await _supportService.SendAgentMessageAsync(id, content);
            return Json(new { success = message != null, message });
        }

        [HttpPost]
        [Authorize(Policy = "HandleSupport")]
        public async Task<IActionResult> SetStatus(int id, [FromQuery] bool open)
        {
            var success = await _supportService.SetConversationStatusAsync(id, open);
            return Json(new { success });
        }

        [HttpPost]
        [Authorize(Policy = "HandleSupport")]
        public async Task<IActionResult> MarkAllRead()
        {
            var marked = await _supportService.MarkAllReadAsync();
            return Json(new { success = true, marked });
        }

        [HttpGet]
        [Authorize(Policy = "ViewSupport")]
        public async Task<IActionResult> UnreadCount()
        {
            var count = await _supportService.GetAgentUnreadCountAsync();
            return Json(count);
        }
    }
}
