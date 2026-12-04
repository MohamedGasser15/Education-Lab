using EduLab_Application.ServiceInterfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Stripe;
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_API.Controllers.Learner
{
    /// <summary>
    /// Signed Stripe Test Mode webhook receiver.
    /// Exempt from browser antiforgery; authenticity is enforced via Stripe-Signature HMAC verification.
    /// </summary>
    [ApiController]
    [Route("api/webhooks/stripe")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public class StripeWebhookController : ControllerBase
    {
        private readonly IPaymentService _paymentService;
        private readonly ILogger<StripeWebhookController> _logger;

        public StripeWebhookController(
            IPaymentService paymentService,
            ILogger<StripeWebhookController> logger)
        {
            _paymentService = paymentService ?? throw new ArgumentNullException(nameof(paymentService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpPost]
        public async Task<IActionResult> Handle(CancellationToken cancellationToken = default)
        {
            string jsonPayload;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
            {
                jsonPayload = await reader.ReadToEndAsync(cancellationToken);
            }

            var signatureHeader = Request.Headers["Stripe-Signature"].ToString();
            if (string.IsNullOrWhiteSpace(signatureHeader))
            {
                _logger.LogWarning("Stripe webhook rejected: missing Stripe-Signature header");
                return BadRequest(new { message = "Missing Stripe-Signature header." });
            }

            try
            {
                await _paymentService.HandleStripeWebhookAsync(jsonPayload, signatureHeader, cancellationToken);
                return Ok(new { received = true });
            }
            catch (StripeException ex)
            {
                _logger.LogWarning(ex, "Stripe webhook signature or payload validation failed");
                return BadRequest(new { message = "Invalid Stripe webhook signature or payload." });
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "Stripe webhook authorization failed");
                return BadRequest(new { message = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Stripe webhook business validation failed");
                return BadRequest(new { message = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogWarning(ex, "Stripe webhook target checkout not found");
                return NotFound(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Recoverable error processing Stripe webhook; returning 500 for retry");
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "Webhook processing error." });
            }
        }
    }
}
