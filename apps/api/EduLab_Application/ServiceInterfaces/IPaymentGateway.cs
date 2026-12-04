using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.ServiceInterfaces
{
    public sealed record GatewayPaymentIntent(
        string Id,
        string? ClientSecret,
        string Status,
        long Amount,
        long AmountReceived,
        string Currency,
        string? LatestChargeId,
        IReadOnlyDictionary<string, string> Metadata);

    public sealed class PaymentGatewayException : Exception
    {
        public PaymentGatewayException(string message, Exception? innerException = null)
            : base(message, innerException) { }
    }

    public sealed record GatewayCheckoutSession(
        string Id,
        string? Url,
        string? Status,
        string? PaymentStatus,
        string? PaymentIntentId,
        string? ClientSecret,
        long? AmountTotal,
        string? Currency,
        DateTime ExpiresAtUtc,
        IReadOnlyDictionary<string, string> Metadata);

    public sealed record GatewayCheckoutLineItem(
        string Name,
        string? Description,
        long UnitAmountMinorUnits,
        string Currency,
        long Quantity = 1);

    public sealed record GatewayRefund(
        string Id,
        string Status,
        long Amount);

    public sealed record GatewayWebhookEvent(
        string Id,
        string Type,
        bool Livemode,
        GatewayPaymentIntent? PaymentIntent,
        GatewayCheckoutSession? CheckoutSession,
        GatewayRefund? Refund);

    /// <summary>
    /// Framework-independent payment provider gateway abstraction.
    /// Keeps Stripe SDK types isolated inside EduLab_Infrastructure.
    /// </summary>
    public interface IPaymentGateway
    {
        Task<GatewayPaymentIntent?> GetPaymentIntentAsync(string paymentIntentId, CancellationToken cancellationToken = default);

        Task<GatewayPaymentIntent> CreatePaymentIntentAsync(
            long amountMinorUnits,
            string currency,
            string? description,
            string? receiptEmail,
            IReadOnlyDictionary<string, string> metadata,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default);

        Task<GatewayCheckoutSession?> GetCheckoutSessionAsync(string sessionId, CancellationToken cancellationToken = default);

        Task<GatewayCheckoutSession> CreateCheckoutSessionAsync(
            string successUrl,
            string cancelUrl,
            IReadOnlyList<GatewayCheckoutLineItem> lineItems,
            IReadOnlyDictionary<string, string> metadata,
            string? customerEmail,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default);

        GatewayWebhookEvent ConstructWebhookEvent(string jsonPayload, string signatureHeader, string webhookSecret);

        Task<GatewayRefund> CreateRefundAsync(
            string? paymentIntentId,
            string? chargeId,
            long amountMinorUnits,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default);
    }
}
