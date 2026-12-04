using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Infrastructure.Persistence.Repositories
{
    /// <summary>
    /// EF Core transactional implementation of <see cref="ICheckoutLedgerRepository"/>.
    /// Compatible with SQL Server execution strategies and InMemory test contexts.
    /// </summary>
    public class CheckoutLedgerRepository : ICheckoutLedgerRepository
    {
        private readonly ApplicationDbContext _db;
        private static readonly object _inMemoryLock = new();

        public CheckoutLedgerRepository(ApplicationDbContext db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        private Task ExecuteInTransactionAsync(Func<Task> action, CancellationToken ct)
        {
            if (!_db.Database.IsRelational())
                return action();

            var strategy = _db.Database.CreateExecutionStrategy();
            return strategy.ExecuteAsync(async () =>
            {
                await using IDbContextTransaction tx = await _db.Database.BeginTransactionAsync(ct);
                await action();
                await tx.CommitAsync(ct);
            });
        }

        public async Task<CheckoutTransaction?> FindActivePendingCheckoutAsync(
            string userId,
            string courseIdsJson,
            int? couponId,
            decimal finalAmount,
            string currency,
            string? idempotencyKey = null,
            CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var byRef = await _db.CheckoutTransactions
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c =>
                        c.UserId == userId &&
                        c.ReferenceId == idempotencyKey &&
                        c.Status == "pending" &&
                        c.ExpiresAt > now, cancellationToken);
                if (byRef != null)
                    return byRef;
            }

            return await _db.CheckoutTransactions
                .AsNoTracking()
                .Where(c =>
                    c.UserId == userId &&
                    c.Status == "pending" &&
                    c.ExpiresAt > now &&
                    c.CourseIdsJson == courseIdsJson &&
                    c.CouponId == couponId &&
                    c.FinalAmount == finalAmount &&
                    c.Currency == currency &&
                    (c.StripePaymentIntentId != null || c.StripeSessionId != null))
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<int> ReconcileExpiredPendingCheckoutsAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;
            var expiredOrphaned = await _db.CheckoutTransactions
                .Where(c =>
                    c.Status == "pending" &&
                    c.ExpiresAt <= now &&
                    c.StripePaymentIntentId == null &&
                    c.StripeSessionId == null)
                .ToListAsync(cancellationToken);

            var count = 0;
            foreach (var tx in expiredOrphaned)
            {
                await ReleaseCheckoutReservationAsync(tx.Id, "expired", null, null, cancellationToken);
                count++;
            }
            return count;
        }

        public async Task<CheckoutTransaction> CreateCheckoutWithOptionalCouponReservationAsync(
            CheckoutTransaction transaction,
            int? couponId,
            int? usageLimitPerUser,
            CancellationToken cancellationToken = default)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                if (couponId.HasValue)
                {
                    await ReserveCouponSlotAsync(couponId.Value, transaction.UserId, usageLimitPerUser, cancellationToken);
                    transaction.CouponReserved = true;
                }

                _db.CheckoutTransactions.Add(transaction);
                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            return transaction;
        }

        public async Task UpdateCheckoutStripeIdsAsync(
            int checkoutId,
            string? paymentIntentId,
            string? sessionId,
            CancellationToken cancellationToken = default)
        {
            if (_db.Database.IsRelational())
            {
                await _db.CheckoutTransactions
                    .Where(c => c.Id == checkoutId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.StripePaymentIntentId, paymentIntentId)
                        .SetProperty(c => c.StripeSessionId, sessionId), cancellationToken);
            }
            else
            {
                var tx = await _db.CheckoutTransactions.FirstOrDefaultAsync(c => c.Id == checkoutId, cancellationToken);
                if (tx != null)
                {
                    tx.StripePaymentIntentId = paymentIntentId;
                    tx.StripeSessionId = sessionId;
                    await _db.SaveChangesAsync(cancellationToken);
                }
            }
        }

        public async Task<CheckoutTransaction?> GetCheckoutByAnyRefAsync(
            string referenceOrStripeId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(referenceOrStripeId))
                return null;

            return await _db.CheckoutTransactions
                .AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    c.ReferenceId == referenceOrStripeId ||
                    c.StripePaymentIntentId == referenceOrStripeId ||
                    c.StripeSessionId == referenceOrStripeId,
                    cancellationToken);
        }

        public Task<bool> IsStripeEventProcessedAsync(string eventId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(eventId))
                return Task.FromResult(false);

            return _db.ProcessedStripeEvents.AnyAsync(e => e.EventId == eventId, cancellationToken);
        }

        public async Task<bool> FinalizePaidCheckoutAtomicallyAsync(
            int checkoutId,
            string? stripeEventId,
            string? eventType,
            string? paymentIntentId,
            string? sessionId,
            string? chargeId,
            long amountReceivedMinorUnits,
            string currency,
            CancellationToken cancellationToken = default)
        {
            var finalized = false;

            await ExecuteInTransactionAsync(async () =>
            {
                if (!string.IsNullOrWhiteSpace(stripeEventId) &&
                    await _db.ProcessedStripeEvents.AnyAsync(e => e.EventId == stripeEventId, cancellationToken))
                {
                    finalized = true;
                    return;
                }

                var tx = await _db.CheckoutTransactions
                    .FirstOrDefaultAsync(c => c.Id == checkoutId, cancellationToken);
                if (tx == null)
                    throw new KeyNotFoundException($"Checkout transaction {checkoutId} not found.");

                if (string.Equals(tx.Status, "completed", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(stripeEventId))
                    {
                        _db.ProcessedStripeEvents.Add(new ProcessedStripeEvent
                        {
                            EventId = stripeEventId,
                            EventType = eventType ?? "stripe.event",
                            Status = "duplicate_completed",
                            ProcessedAt = DateTime.UtcNow
                        });
                        await _db.SaveChangesAsync(cancellationToken);
                    }
                    finalized = true;
                    return;
                }

                var expectedMinorUnits = (long)Math.Round(tx.FinalAmount * 100m, 0, MidpointRounding.AwayFromZero);
                if (amountReceivedMinorUnits < expectedMinorUnits ||
                    !string.Equals(tx.Currency, currency, StringComparison.OrdinalIgnoreCase))
                {
                    tx.Status = "amount_mismatch";
                    await _db.SaveChangesAsync(cancellationToken);
                    throw new InvalidOperationException(
                        $"Payment amount/currency mismatch. Expected {expectedMinorUnits} {tx.Currency}, got {amountReceivedMinorUnits} {currency}.");
                }

                var items = JsonSerializer.Deserialize<List<CheckoutItemSnapshot>>(tx.ItemsSnapshotJson)
                            ?? new List<CheckoutItemSnapshot>();
                var now = DateTime.UtcNow;
                var effectiveIntentId = paymentIntentId ?? tx.StripePaymentIntentId ?? tx.ReferenceId;
                var effectiveSessionId = sessionId ?? tx.StripeSessionId ?? effectiveIntentId;

                foreach (var item in items)
                {
                    var paymentExists = await _db.Payments.AnyAsync(p =>
                        p.PaymentIntentId == effectiveIntentId && p.CourseId == item.CourseId, cancellationToken);
                    if (!paymentExists)
                    {
                        _db.Payments.Add(new Payment
                        {
                            UserId = tx.UserId,
                            CourseId = item.CourseId,
                            Amount = item.FinalPrice,
                            Currency = tx.Currency,
                            PaymentMethod = "stripe",
                            Status = "completed",
                            PaidAt = now,
                            CreatedAt = now,
                            StripeSessionId = effectiveSessionId,
                            PaymentIntentId = effectiveIntentId,
                            ChargeId = chargeId,
                            CheckoutTransactionId = tx.Id,
                            CouponId = tx.CouponId,
                            DiscountAmount = item.DiscountAmount,
                            RefundedAmount = 0m
                        });
                    }

                    var enrolled = await _db.Enrollments.AnyAsync(e =>
                        e.UserId == tx.UserId && e.CourseId == item.CourseId, cancellationToken);
                    if (!enrolled)
                    {
                        _db.Enrollments.Add(new Enrollment
                        {
                            UserId = tx.UserId,
                            CourseId = item.CourseId,
                            EnrolledAt = now
                        });
                    }
                }

                if (tx.CouponId.HasValue)
                {
                    var usageExists = await _db.CouponUsages.AnyAsync(cu =>
                        cu.CouponId == tx.CouponId.Value && cu.PaymentIntentId == effectiveIntentId, cancellationToken);
                    if (!usageExists)
                    {
                        // User has already been charged by Stripe; never deny enrollment if a reservation was released.
                        if (!tx.CouponReserved)
                        {
                            if (_db.Database.IsRelational())
                            {
                                await _db.Coupons
                                    .Where(c => c.Id == tx.CouponId.Value)
                                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.TimesUsed, c => c.TimesUsed + 1), cancellationToken);
                            }
                            else
                            {
                                var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Id == tx.CouponId.Value, cancellationToken);
                                if (coupon != null)
                                    coupon.TimesUsed++;
                            }
                            tx.CouponReserved = true;
                        }

                        _db.CouponUsages.Add(new CouponUsage
                        {
                            CouponId = tx.CouponId.Value,
                            UserId = tx.UserId,
                            DiscountAmount = tx.DiscountAmount,
                            PaymentIntentId = effectiveIntentId,
                            CheckoutTransactionId = tx.Id,
                            UsedAt = now
                        });
                    }
                }

                // Clear user's cart atomically
                var cart = await _db.Carts
                    .Include(c => c.CartItems)
                    .FirstOrDefaultAsync(c => c.UserId == tx.UserId, cancellationToken);
                if (cart != null)
                {
                    if (cart.CartItems.Count > 0)
                        _db.CartItems.RemoveRange(cart.CartItems);
                    cart.AppliedCouponId = null;
                }

                tx.Status = "completed";
                tx.CompletedAt = now;
                if (!string.IsNullOrWhiteSpace(paymentIntentId))
                    tx.StripePaymentIntentId = paymentIntentId;
                if (!string.IsNullOrWhiteSpace(sessionId))
                    tx.StripeSessionId = sessionId;

                if (!string.IsNullOrWhiteSpace(stripeEventId))
                {
                    _db.ProcessedStripeEvents.Add(new ProcessedStripeEvent
                    {
                        EventId = stripeEventId,
                        EventType = eventType ?? "stripe.event",
                        Status = "processed",
                        ProcessedAt = now
                    });
                }

                await _db.SaveChangesAsync(cancellationToken);
                finalized = true;
            }, cancellationToken);

            return finalized;
        }

        public async Task<bool> FinalizeFreeCheckoutAtomicallyAsync(
            CheckoutTransaction transaction,
            int? couponId,
            int? usageLimitPerUser,
            CancellationToken cancellationToken = default)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                if (couponId.HasValue)
                {
                    await ReserveCouponSlotAsync(couponId.Value, transaction.UserId, usageLimitPerUser, cancellationToken);
                    transaction.CouponReserved = true;
                }

                var now = DateTime.UtcNow;
                transaction.Status = "completed";
                transaction.CompletedAt = now;
                _db.CheckoutTransactions.Add(transaction);
                await _db.SaveChangesAsync(cancellationToken);

                var items = JsonSerializer.Deserialize<List<CheckoutItemSnapshot>>(transaction.ItemsSnapshotJson)
                            ?? new List<CheckoutItemSnapshot>();

                foreach (var item in items)
                {
                    _db.Payments.Add(new Payment
                    {
                        UserId = transaction.UserId,
                        CourseId = item.CourseId,
                        Amount = 0m,
                        Currency = transaction.Currency,
                        PaymentMethod = "free",
                        Status = "completed",
                        PaidAt = now,
                        CreatedAt = now,
                        StripeSessionId = transaction.ReferenceId,
                        PaymentIntentId = transaction.ReferenceId,
                        CheckoutTransactionId = transaction.Id,
                        CouponId = couponId,
                        DiscountAmount = item.DiscountAmount,
                        RefundedAmount = 0m
                    });

                    var enrolled = await _db.Enrollments.AnyAsync(e =>
                        e.UserId == transaction.UserId && e.CourseId == item.CourseId, cancellationToken);
                    if (!enrolled)
                    {
                        _db.Enrollments.Add(new Enrollment
                        {
                            UserId = transaction.UserId,
                            CourseId = item.CourseId,
                            EnrolledAt = now
                        });
                    }
                }

                if (couponId.HasValue)
                {
                    _db.CouponUsages.Add(new CouponUsage
                    {
                        CouponId = couponId.Value,
                        UserId = transaction.UserId,
                        DiscountAmount = transaction.DiscountAmount,
                        PaymentIntentId = transaction.ReferenceId,
                        CheckoutTransactionId = transaction.Id,
                        UsedAt = now
                    });
                }

                var cart = await _db.Carts
                    .Include(c => c.CartItems)
                    .FirstOrDefaultAsync(c => c.UserId == transaction.UserId, cancellationToken);
                if (cart != null)
                {
                    if (cart.CartItems.Count > 0)
                        _db.CartItems.RemoveRange(cart.CartItems);
                    cart.AppliedCouponId = null;
                }

                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            return true;
        }

        public async Task MarkCheckoutNeedsReconciliationAsync(int checkoutId, CancellationToken cancellationToken = default)
        {
            if (_db.Database.IsRelational())
            {
                await _db.CheckoutTransactions
                    .Where(c => c.Id == checkoutId && c.Status != "completed")
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "needs_reconciliation"), cancellationToken);
            }
            else
            {
                var tx = await _db.CheckoutTransactions.FirstOrDefaultAsync(c => c.Id == checkoutId, cancellationToken);
                if (tx != null && tx.Status != "completed")
                {
                    tx.Status = "needs_reconciliation";
                    await _db.SaveChangesAsync(cancellationToken);
                }
            }
        }

        public async Task ReleaseCheckoutReservationAsync(
            int checkoutId,
            string newStatus,
            string? stripeEventId = null,
            string? eventType = null,
            CancellationToken cancellationToken = default)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                if (!string.IsNullOrWhiteSpace(stripeEventId) &&
                    await _db.ProcessedStripeEvents.AnyAsync(e => e.EventId == stripeEventId, cancellationToken))
                {
                    return;
                }

                var tx = await _db.CheckoutTransactions.FirstOrDefaultAsync(c => c.Id == checkoutId, cancellationToken);
                if (tx == null || string.Equals(tx.Status, "completed", StringComparison.OrdinalIgnoreCase))
                    return;

                if (tx.CouponReserved && tx.CouponId.HasValue)
                {
                    if (_db.Database.IsRelational())
                    {
                        await _db.Coupons
                            .Where(c => c.Id == tx.CouponId.Value && c.TimesUsed > 0)
                            .ExecuteUpdateAsync(s => s.SetProperty(c => c.TimesUsed, c => c.TimesUsed - 1), cancellationToken);
                    }
                    else
                    {
                        var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Id == tx.CouponId.Value, cancellationToken);
                        if (coupon != null && coupon.TimesUsed > 0)
                            coupon.TimesUsed--;
                    }
                    tx.CouponReserved = false;
                }

                tx.Status = newStatus;

                if (!string.IsNullOrWhiteSpace(stripeEventId))
                {
                    _db.ProcessedStripeEvents.Add(new ProcessedStripeEvent
                    {
                        EventId = stripeEventId,
                        EventType = eventType ?? "stripe.event",
                        Status = "processed",
                        ProcessedAt = DateTime.UtcNow
                    });
                }

                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
        }

        public async Task<bool> TryTransitionRefundRequestToProcessingAsync(int refundRequestId, CancellationToken cancellationToken = default)
        {
            if (_db.Database.IsRelational())
            {
                var updated = await _db.RefundRequests
                    .Where(r => r.Id == refundRequestId && r.Status == "pending")
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "processing"), cancellationToken);
                return updated == 1;
            }

            lock (_inMemoryLock)
            {
                var req = _db.RefundRequests.FirstOrDefault(r => r.Id == refundRequestId);
                if (req == null || !string.Equals(req.Status, "pending", StringComparison.OrdinalIgnoreCase))
                    return false;
                req.Status = "processing";
                _db.SaveChanges();
                return true;
            }
        }

        public async Task FinalizeRefundAtomicallyAsync(
            int refundRequestId,
            int paymentId,
            string userId,
            int courseId,
            string adminId,
            string stripeRefundId,
            decimal refundAmount,
            string refundStatus,
            bool removeEnrollment,
            CancellationToken cancellationToken = default)
        {
            await ExecuteInTransactionAsync(async () =>
            {
                var req = await _db.RefundRequests.FirstOrDefaultAsync(r => r.Id == refundRequestId, cancellationToken);
                var payment = await _db.Payments.FirstOrDefaultAsync(p => p.Id == paymentId, cancellationToken);
                if (req == null || payment == null)
                    throw new KeyNotFoundException("Refund request or payment not found.");

                if (refundAmount <= 0 || payment.RefundedAmount + refundAmount > payment.Amount)
                    throw new InvalidOperationException("Refund amount exceeds refundable payment balance.");

                var now = DateTime.UtcNow;
                req.Status = refundStatus;
                req.StripeRefundId = stripeRefundId;
                req.RefundedAmount = refundAmount;
                req.ProcessedAt = now;
                req.ProcessedBy = adminId;
                req.FailureReason = null;

                payment.RefundedAmount += refundAmount;
                payment.Status = payment.RefundedAmount >= payment.Amount ? "refunded" : "partially_refunded";

                if (removeEnrollment)
                {
                    var enrollment = await _db.Enrollments
                        .FirstOrDefaultAsync(e => e.UserId == userId && e.CourseId == courseId, cancellationToken);
                    if (enrollment != null)
                        _db.Enrollments.Remove(enrollment);
                }

                await _db.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
        }

        public async Task MarkRefundFailedAsync(
            int refundRequestId,
            string adminId,
            string failureReason,
            CancellationToken cancellationToken = default)
        {
            var req = await _db.RefundRequests.FirstOrDefaultAsync(r => r.Id == refundRequestId, cancellationToken);
            if (req != null)
            {
                req.Status = "failed";
                req.ProcessedAt = DateTime.UtcNow;
                req.ProcessedBy = adminId;
                req.FailureReason = failureReason.Length > 500 ? failureReason[..500] : failureReason;
                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        private async Task ReserveCouponSlotAsync(int couponId, string userId, int? usageLimitPerUser, CancellationToken ct)
        {
            var now = DateTime.UtcNow;

            if (usageLimitPerUser.HasValue)
            {
                var completedUsages = await _db.CouponUsages.CountAsync(cu => cu.CouponId == couponId && cu.UserId == userId, ct);
                var activeReserved = await _db.CheckoutTransactions.CountAsync(ctTx =>
                    ctTx.CouponId == couponId &&
                    ctTx.UserId == userId &&
                    ctTx.CouponReserved &&
                    ctTx.Status == "pending" &&
                    ctTx.ExpiresAt > now, ct);

                if (completedUsages + activeReserved >= usageLimitPerUser.Value)
                    throw new InvalidOperationException("Per-user coupon usage limit reached.");
            }

            if (_db.Database.IsRelational())
            {
                var updated = await _db.Coupons
                    .Where(c => c.Id == couponId &&
                                c.IsActive &&
                                (!c.StartDate.HasValue || c.StartDate.Value <= now) &&
                                (!c.ExpiryDate.HasValue || c.ExpiryDate.Value >= now) &&
                                (!c.UsageLimit.HasValue || c.TimesUsed < c.UsageLimit.Value))
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.TimesUsed, c => c.TimesUsed + 1), ct);

                if (updated != 1)
                    throw new InvalidOperationException("Coupon usage limit reached or coupon is no longer valid.");
            }
            else
            {
                lock (_inMemoryLock)
                {
                    var coupon = _db.Coupons.FirstOrDefault(c => c.Id == couponId);
                    if (coupon == null || !coupon.IsActive ||
                        (coupon.StartDate.HasValue && coupon.StartDate.Value > now) ||
                        (coupon.ExpiryDate.HasValue && coupon.ExpiryDate.Value < now) ||
                        (coupon.UsageLimit.HasValue && coupon.TimesUsed >= coupon.UsageLimit.Value))
                    {
                        throw new InvalidOperationException("Coupon usage limit reached or coupon is no longer valid.");
                    }
                    coupon.TimesUsed++;
                    _db.SaveChanges();
                }
            }
        }
    }
}
