using EduLab_Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Domain.IRepository
{
    public sealed record CheckoutItemSnapshot(int CourseId, decimal UnitPrice, decimal DiscountAmount, decimal FinalPrice);

    /// <summary>
    /// Transactional ledger repository for server-authoritative checkouts, webhook idempotency,
    /// atomic coupon reservations, and concurrent-safe refunds.
    /// </summary>
    public interface ICheckoutLedgerRepository
    {
        Task<CheckoutTransaction?> FindActivePendingCheckoutAsync(
            string userId,
            string courseIdsJson,
            int? couponId,
            decimal finalAmount,
            string currency,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default);

        Task<int> ReconcileExpiredPendingCheckoutsAsync(
            CancellationToken cancellationToken = default);

        Task<CheckoutTransaction> CreateCheckoutWithOptionalCouponReservationAsync(
            CheckoutTransaction transaction,
            int? couponId,
            int? usageLimitPerUser,
            CancellationToken cancellationToken = default);

        Task UpdateCheckoutStripeIdsAsync(
            int checkoutId,
            string? paymentIntentId,
            string? sessionId,
            CancellationToken cancellationToken = default);

        Task<CheckoutTransaction?> GetCheckoutByAnyRefAsync(
            string referenceOrStripeId,
            CancellationToken cancellationToken = default);

        Task<bool> IsStripeEventProcessedAsync(
            string eventId,
            CancellationToken cancellationToken = default);

        Task<bool> FinalizePaidCheckoutAtomicallyAsync(
            int checkoutId,
            string? stripeEventId,
            string? eventType,
            string? paymentIntentId,
            string? sessionId,
            string? chargeId,
            long amountReceivedMinorUnits,
            string currency,
            CancellationToken cancellationToken = default);

        Task<bool> FinalizeFreeCheckoutAtomicallyAsync(
            CheckoutTransaction transaction,
            int? couponId,
            int? usageLimitPerUser,
            CancellationToken cancellationToken = default);

        Task MarkCheckoutNeedsReconciliationAsync(
            int checkoutId,
            CancellationToken cancellationToken = default);

        Task ReleaseCheckoutReservationAsync(
            int checkoutId,
            string newStatus,
            string? stripeEventId = null,
            string? eventType = null,
            CancellationToken cancellationToken = default);

        Task<bool> TryTransitionRefundRequestToProcessingAsync(
            int refundRequestId,
            CancellationToken cancellationToken = default);

        Task FinalizeRefundAtomicallyAsync(
            int refundRequestId,
            int paymentId,
            string userId,
            int courseId,
            string adminId,
            string stripeRefundId,
            decimal refundAmount,
            string refundStatus,
            bool removeEnrollment,
            CancellationToken cancellationToken = default);

        Task MarkRefundFailedAsync(
            int refundRequestId,
            string adminId,
            string failureReason,
            CancellationToken cancellationToken = default);
    }
}
