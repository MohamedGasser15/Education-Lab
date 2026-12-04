using EduLab_Application.ServiceInterfaces;
using Microsoft.Extensions.Configuration;
using Stripe;
using Stripe.Checkout;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Services
{
    /// <summary>
    /// Stripe Test Mode implementation of <see cref="IPaymentGateway"/>.
    /// Isolates all Stripe.net SDK types within EduLab_Infrastructure.
    /// </summary>
    public class StripePaymentGateway : IPaymentGateway
    {
        private readonly string _secretKey;

        public StripePaymentGateway(IConfiguration configuration)
        {
            _secretKey = configuration["Stripe:SecretKey"] ?? configuration["stripe:SecretKey"] ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(_secretKey))
            {
                StripeConfiguration.ApiKey = _secretKey;
            }
        }

        public async Task<GatewayPaymentIntent?> GetPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default)
        {
            EnsureConfigured();
            var pi = await new PaymentIntentService().GetAsync(paymentIntentId, cancellationToken: cancellationToken);
            return pi == null ? null : MapPaymentIntent(pi);
        }

        public async Task<GatewayPaymentIntent> CreatePaymentIntentAsync(
            long amountMinorUnits,
            string currency,
            string? description,
            string? receiptEmail,
            IReadOnlyDictionary<string, string> metadata,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            EnsureConfigured();
            var options = new PaymentIntentCreateOptions
            {
                Amount = amountMinorUnits,
                Currency = currency,
                PaymentMethodTypes = new List<string> { "card" },
                Description = description,
                ReceiptEmail = receiptEmail,
                Metadata = new Dictionary<string, string>(metadata)
            };
            var reqOpts = string.IsNullOrWhiteSpace(idempotencyKey)
                ? null
                : new RequestOptions { IdempotencyKey = idempotencyKey };
            try
            {
                var pi = await new PaymentIntentService().CreateAsync(options, reqOpts, cancellationToken);
                return MapPaymentIntent(pi);
            }
            catch (StripeException ex)
            {
                throw new PaymentGatewayException(ex.Message, ex);
            }
        }

        public async Task<GatewayCheckoutSession?> GetCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            EnsureConfigured();
            var session = await new SessionService().GetAsync(sessionId, cancellationToken: cancellationToken);
            return session == null ? null : MapCheckoutSession(session);
        }

        public async Task<GatewayCheckoutSession> CreateCheckoutSessionAsync(
            string successUrl,
            string cancelUrl,
            IReadOnlyList<GatewayCheckoutLineItem> lineItems,
            IReadOnlyDictionary<string, string> metadata,
            string? customerEmail,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            EnsureConfigured();
            var metaDict = new Dictionary<string, string>(metadata);
            var options = new SessionCreateOptions
            {
                PaymentMethodTypes = new List<string> { "card" },
                Mode = "payment",
                SuccessUrl = successUrl,
                CancelUrl = cancelUrl,
                CustomerEmail = customerEmail,
                Metadata = metaDict,
                PaymentIntentData = new SessionPaymentIntentDataOptions { Metadata = metaDict },
                LineItems = lineItems.Select(li => new SessionLineItemOptions
                {
                    PriceData = new SessionLineItemPriceDataOptions
                    {
                        UnitAmount = li.UnitAmountMinorUnits,
                        Currency = li.Currency,
                        ProductData = new SessionLineItemPriceDataProductDataOptions
                        {
                            Name = li.Name,
                            Description = li.Description
                        }
                    },
                    Quantity = li.Quantity
                }).ToList()
            };
            var reqOpts = string.IsNullOrWhiteSpace(idempotencyKey)
                ? null
                : new RequestOptions { IdempotencyKey = idempotencyKey };
            var session = await new SessionService().CreateAsync(options, reqOpts, cancellationToken);
            return MapCheckoutSession(session);
        }

        public GatewayWebhookEvent ConstructWebhookEvent(string jsonPayload, string signatureHeader, string webhookSecret)
        {
            var stripeEvent = EventUtility.ConstructEvent(jsonPayload, signatureHeader, webhookSecret, throwOnApiVersionMismatch: false);
            GatewayPaymentIntent? pi = stripeEvent.Data.Object is PaymentIntent rawPi ? MapPaymentIntent(rawPi) : null;
            GatewayCheckoutSession? cs = stripeEvent.Data.Object is Session rawCs ? MapCheckoutSession(rawCs) : null;
            GatewayRefund? rf = stripeEvent.Data.Object is Refund rawRf
                ? new GatewayRefund(rawRf.Id, rawRf.Status ?? "succeeded", rawRf.Amount)
                : null;
            return new GatewayWebhookEvent(stripeEvent.Id, stripeEvent.Type, stripeEvent.Livemode, pi, cs, rf);
        }

        public async Task<GatewayRefund> CreateRefundAsync(
            string? paymentIntentId,
            string? chargeId,
            long amountMinorUnits,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            EnsureConfigured();
            var options = new RefundCreateOptions
            {
                PaymentIntent = paymentIntentId,
                Charge = paymentIntentId == null ? chargeId : null,
                Amount = amountMinorUnits,
                Reason = "requested_by_customer"
            };
            var reqOpts = string.IsNullOrWhiteSpace(idempotencyKey)
                ? null
                : new RequestOptions { IdempotencyKey = idempotencyKey };
            try
            {
                var refund = await new RefundService().CreateAsync(options, reqOpts, cancellationToken);
                return new GatewayRefund(refund.Id, refund.Status ?? "succeeded", refund.Amount);
            }
            catch (StripeException ex)
            {
                throw new PaymentGatewayException(ex.Message, ex);
            }
        }

        private void EnsureConfigured()
        {
            if (string.IsNullOrWhiteSpace(_secretKey))
                throw new InvalidOperationException("Stripe Secret Key is missing.");
            StripeConfiguration.ApiKey = _secretKey;
        }

        private static GatewayPaymentIntent MapPaymentIntent(PaymentIntent pi) => new(
            pi.Id,
            pi.ClientSecret,
            pi.Status ?? string.Empty,
            pi.Amount,
            pi.AmountReceived,
            pi.Currency ?? "usd",
            pi.LatestChargeId,
            pi.Metadata != null ? new Dictionary<string, string>(pi.Metadata) : new Dictionary<string, string>());

        private static GatewayCheckoutSession MapCheckoutSession(Session s) => new(
            s.Id,
            s.Url,
            s.Status,
            s.PaymentStatus,
            s.PaymentIntentId,
            s.ClientSecret,
            s.AmountTotal,
            s.Currency,
            s.ExpiresAt,
            s.Metadata != null ? new Dictionary<string, string>(s.Metadata) : new Dictionary<string, string>());
    }
}
