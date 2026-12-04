using AutoMapper;
using EduLab_Application.Common;
using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Notification;
using EduLab_Application.DTOs.Payment;
using EduLab_Application.ServiceInterfaces;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using DomainCoupon = EduLab_Domain.Entities.Coupon;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EduLab_Application.Services
{
    /// <summary>
    /// Server-authoritative payment, Stripe Test Mode lifecycle, webhook, and refund service.
    /// </summary>
    public class PaymentService : IPaymentService
    {
        private static readonly HashSet<string> SupportedCurrencies = new(StringComparer.OrdinalIgnoreCase) { "usd" };

        private readonly IPaymentRepository _paymentRepository;
        private readonly ICourseRepository _courseRepository;
        private readonly ICartRepository _cartRepository;
        private readonly IMapper _mapper;
        private readonly ILogger<PaymentService> _logger;
        private readonly string _stripeSecretKey;
        private readonly string? _webhookSecret;
        private readonly string[] _allowedReturnOrigins;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEmailTemplateService _emailTemplateService;
        private readonly IEmailSender _emailSender;
        private readonly IEnrollmentRepository _enrollmentRepository;
        private readonly INotificationService _notificationService;
        private readonly ICourseProgressService _courseProgressService;
        private readonly IRefundRequestRepository _refundRequestRepository;
        private readonly ICouponRepository? _couponRepository;
        private readonly ICheckoutLedgerRepository? _checkoutLedgerRepository;
        private readonly IPaymentGateway? _paymentGateway;

        public PaymentService(
            IPaymentRepository paymentRepository,
            ICartRepository cartRepository,
            IMapper mapper,
            IConfiguration configuration,
            ILogger<PaymentService> logger,
            UserManager<ApplicationUser> userManager,
            IEmailTemplateService emailTemplateService,
            IEmailSender emailSender,
            ICourseRepository courseRepository,
            IEnrollmentRepository enrollmentRepository,
            INotificationService notificationService,
            ICourseProgressService courseProgressService,
            IRefundRequestRepository refundRequestRepository,
            ICouponRepository? couponRepository = null,
            ICheckoutLedgerRepository? checkoutLedgerRepository = null,
            IPaymentGateway? paymentGateway = null)
        {
            _paymentRepository = paymentRepository ?? throw new ArgumentNullException(nameof(paymentRepository));
            _cartRepository = cartRepository ?? throw new ArgumentNullException(nameof(cartRepository));
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _emailTemplateService = emailTemplateService ?? throw new ArgumentNullException(nameof(emailTemplateService));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _courseRepository = courseRepository ?? throw new ArgumentNullException(nameof(courseRepository));
            _enrollmentRepository = enrollmentRepository ?? throw new ArgumentNullException(nameof(enrollmentRepository));
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _courseProgressService = courseProgressService ?? throw new ArgumentNullException(nameof(courseProgressService));
            _refundRequestRepository = refundRequestRepository ?? throw new ArgumentNullException(nameof(refundRequestRepository));
            _couponRepository = couponRepository;
            _checkoutLedgerRepository = checkoutLedgerRepository;
            _paymentGateway = paymentGateway;

            _stripeSecretKey = configuration["Stripe:SecretKey"] ?? configuration["stripe:SecretKey"] ?? string.Empty;
            if (string.IsNullOrEmpty(_stripeSecretKey))
            {
                _logger.LogError("Stripe Secret Key is missing or empty");
                throw new ArgumentException("Stripe Secret Key is required");
            }

            _webhookSecret = configuration["Stripe:WebhookSecret"] ?? configuration["stripe:WebhookSecret"];
            var corsOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
            _allowedReturnOrigins = corsOrigins
                .Concat(new[]
                {
                    "https://edulab.runasp.net",
                    "https://localhost:7000",
                    "http://localhost:5154",
                    "http://localhost:5000",
                    "https://localhost:5001"
                })
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private IPaymentGateway RequireGateway() =>
            _paymentGateway ?? throw new InvalidOperationException("Payment gateway is not configured.");

        private sealed record AuthoritativeCheckoutPlan(
            ApplicationUser User,
            List<Course> Courses,
            List<CheckoutItemSnapshot> Snapshots,
            decimal Subtotal,
            decimal DiscountAmount,
            decimal FinalAmount,
            string Currency,
            int? CouponId,
            int? UsageLimitPerUser,
            string ReferenceId,
            CheckoutTransaction Transaction);

        private async Task<AuthoritativeCheckoutPlan> BuildAuthoritativeCheckoutAsync(
            string userId,
            List<int>? requestedCourseIds,
            string? requestedCurrency,
            string? couponCode,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new ApplicationException("User not authenticated");

            var currency = string.IsNullOrWhiteSpace(requestedCurrency) ? "usd" : requestedCurrency.Trim().ToLowerInvariant();
            if (!SupportedCurrencies.Contains(currency))
                throw new ApplicationException($"Unsupported currency '{currency}'.");

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null || string.IsNullOrEmpty(user.Email))
                throw new ApplicationException("User email is required for payment");

            if (user.IsBanned)
                throw new ApplicationException("Account is suspended.");

            var cart = await _cartRepository.GetCartByUserIdAsync(userId, cancellationToken);
            List<int> resolvedCourseIds;

            if (cart != null && cart.CartItems != null && cart.CartItems.Count > 0)
            {
                var cartCourseIds = cart.CartItems.Select(i => i.CourseId).Distinct().OrderBy(id => id).ToList();
                if (requestedCourseIds != null && requestedCourseIds.Count > 0)
                {
                    var reqDistinct = requestedCourseIds.Distinct().OrderBy(id => id).ToList();
                    if (!cartCourseIds.SequenceEqual(reqDistinct))
                        throw new ApplicationException("Selected courses do not match your cart.");
                }
                resolvedCourseIds = cartCourseIds;
            }
            else
            {
                if (requestedCourseIds == null || requestedCourseIds.Count == 0)
                    throw new ApplicationException("No courses selected for checkout");

                resolvedCourseIds = requestedCourseIds.Distinct().ToList();
            }

            var courses = new List<Course>();
            foreach (var courseId in resolvedCourseIds)
            {
                var course = await _courseRepository.GetCourseByIdAsync(courseId, false, cancellationToken);
                if (course == null || course.Status != Coursestatus.Approved)
                    throw new ApplicationException("One or more selected courses are unavailable for purchase.");

                if (course.Price < 0)
                    throw new ApplicationException("Invalid course price.");

                if (await _enrollmentRepository.IsUserEnrolledInCourseAsync(userId, courseId, cancellationToken))
                    throw new ApplicationException($"You are already enrolled in '{course.Title}'.");

                courses.Add(course);
            }

            var subtotal = Math.Round(courses.Sum(c => c.Price), 2, MidpointRounding.AwayFromZero);
            if (subtotal < 0)
                throw new ApplicationException("Invalid checkout subtotal.");

            decimal discountAmount = 0m;
            int? couponId = null;
            int? usageLimitPerUser = null;

            if (_couponRepository != null && (cart?.AppliedCouponId.HasValue == true || !string.IsNullOrWhiteSpace(couponCode)))
            {
                DomainCoupon? coupon = null;
                if (cart?.AppliedCouponId.HasValue == true)
                    coupon = await _couponRepository.GetAsync(c => c.Id == cart.AppliedCouponId.Value, cancellationToken: cancellationToken);
                else if (!string.IsNullOrWhiteSpace(couponCode))
                    coupon = await _couponRepository.GetByCodeAsync(couponCode.Trim().ToUpperInvariant(), cancellationToken);

                if (coupon == null)
                    throw new ApplicationException("Applied coupon is invalid.");

                var now = DateTime.UtcNow;
                if (!coupon.IsActive ||
                    (coupon.StartDate.HasValue && now < coupon.StartDate.Value) ||
                    (coupon.ExpiryDate.HasValue && now > coupon.ExpiryDate.Value))
                {
                    throw new ApplicationException("Applied coupon is expired or inactive.");
                }

                if (coupon.UsageLimit.HasValue && coupon.TimesUsed >= coupon.UsageLimit.Value)
                    throw new ApplicationException("Coupon usage limit has been reached.");

                if (coupon.UsageLimitPerUser.HasValue)
                {
                    var usedCount = await _couponRepository.GetUserUsageCountAsync(coupon.Id, userId, cancellationToken);
                    if (usedCount >= coupon.UsageLimitPerUser.Value)
                        throw new ApplicationException("Per-user coupon usage limit has been reached.");
                }

                if (coupon.MinimumSpend.HasValue && subtotal < coupon.MinimumSpend.Value)
                    throw new ApplicationException($"Minimum spend of {coupon.MinimumSpend.Value:N2} is required for this coupon.");

                discountAmount = coupon.CalculateDiscount(subtotal);
                couponId = coupon.Id;
                usageLimitPerUser = coupon.UsageLimitPerUser;
            }

            var finalAmount = Math.Max(0m, Math.Round(subtotal - discountAmount, 2, MidpointRounding.AwayFromZero));

            // Build per-course snapshots with exact rounding reconciliation on the last item
            var snapshots = new List<CheckoutItemSnapshot>();
            decimal allocatedFinal = 0m;
            for (int i = 0; i < courses.Count; i++)
            {
                var c = courses[i];
                decimal itemFinal;
                if (subtotal <= 0m || finalAmount <= 0m)
                {
                    itemFinal = 0m;
                }
                else if (i == courses.Count - 1)
                {
                    itemFinal = Math.Max(0m, Math.Round(finalAmount - allocatedFinal, 2, MidpointRounding.AwayFromZero));
                }
                else
                {
                    itemFinal = Math.Round(finalAmount * (c.Price / subtotal), 2, MidpointRounding.AwayFromZero);
                    allocatedFinal += itemFinal;
                }
                var itemDiscount = Math.Max(0m, Math.Round(c.Price - itemFinal, 2, MidpointRounding.AwayFromZero));
                snapshots.Add(new CheckoutItemSnapshot(c.Id, c.Price, itemDiscount, itemFinal));
            }

            var refPrefix = finalAmount == 0m ? "free" : "chk";
            var referenceId = $"{refPrefix}_{Guid.NewGuid():N}";
            var tx = new CheckoutTransaction
            {
                ReferenceId = referenceId,
                UserId = userId,
                CourseIdsJson = JsonSerializer.Serialize(resolvedCourseIds),
                ItemsSnapshotJson = JsonSerializer.Serialize(snapshots),
                Subtotal = subtotal,
                DiscountAmount = discountAmount,
                FinalAmount = finalAmount,
                Currency = currency,
                CouponId = couponId,
                Status = "pending",
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddHours(2)
            };

            return new AuthoritativeCheckoutPlan(
                user, courses, snapshots, subtotal, discountAmount, finalAmount, currency, couponId, usageLimitPerUser, referenceId, tx);
        }

        private string ValidateReturnUrl(string? returnUrl, string fallbackPath)
        {
            if (string.IsNullOrWhiteSpace(returnUrl))
                return $"http://localhost:5154{fallbackPath}";

            if (Uri.TryCreate(returnUrl, UriKind.Absolute, out var abs))
            {
                var origin = $"{abs.Scheme}://{abs.Authority}";
                if (_allowedReturnOrigins.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase)))
                    return abs.ToString();
            }

            throw new ApplicationException("Invalid return URL.");
        }

        #region Payment Intent Operations

        public async Task<PaymentResponse> CreatePaymentIntentAsync(string userId, PaymentRequest request, CancellationToken cancellationToken = default)
        {
            using var scope = _logger.BeginScope("Creating payment intent for user {UserId}", userId);

            try
            {
                if (request == null)
                    throw new ApplicationException("Payment request is required.");

                var plan = await BuildAuthoritativeCheckoutAsync(
                    userId, request.CourseIds, request.Currency, request.CouponCode, cancellationToken);

                await UpdateUserInformationAsync(plan.User, request, cancellationToken);

                // Legitimate zero-cost checkout (free courses or 100% validated coupon)
                if (plan.FinalAmount == 0m)
                {
                    await ExecuteFreeCheckoutPlanAsync(plan, cancellationToken);
                    return new PaymentResponse
                    {
                        Success = true,
                        PaymentIntentId = plan.ReferenceId,
                        CheckoutReferenceId = plan.ReferenceId,
                        ClientSecret = null,
                        Amount = 0m,
                        Currency = plan.Currency,
                        Status = "completed",
                        CreatedAt = DateTime.UtcNow
                    };
                }

                if (_checkoutLedgerRepository != null)
                {
                    var existingPending = await _checkoutLedgerRepository.FindActivePendingCheckoutAsync(
                        userId, plan.Transaction.CourseIdsJson, plan.CouponId, plan.FinalAmount, plan.Currency,
                        request.IdempotencyKey, cancellationToken);
                    if (existingPending != null && !string.IsNullOrWhiteSpace(existingPending.StripePaymentIntentId))
                    {
                        var existingPi = await RequireGateway().GetPaymentIntentAsync(
                            existingPending.StripePaymentIntentId, cancellationToken);
                        if (existingPi != null && !string.Equals(existingPi.Status, "canceled", StringComparison.OrdinalIgnoreCase))
                        {
                            return new PaymentResponse
                            {
                                Success = true,
                                PaymentIntentId = existingPi.Id,
                                ClientSecret = existingPi.ClientSecret,
                                CheckoutReferenceId = existingPending.ReferenceId,
                                Amount = existingPending.FinalAmount,
                                Currency = existingPending.Currency,
                                Status = existingPi.Status,
                                CreatedAt = existingPending.CreatedAt
                            };
                        }
                    }

                    await _checkoutLedgerRepository.CreateCheckoutWithOptionalCouponReservationAsync(
                        plan.Transaction, plan.CouponId, plan.UsageLimitPerUser, cancellationToken);
                }

                try
                {
                    var minorAmount = (long)Math.Round(plan.FinalAmount * 100m, 0, MidpointRounding.AwayFromZero);
                    var description = string.IsNullOrWhiteSpace(request.Description)
                        ? $"EduLab purchase ({plan.Courses.Count} course(s))"
                        : request.Description;
                    var metadata = new Dictionary<string, string>
                    {
                        { "userId", userId },
                        { "courseIds", string.Join(",", plan.Courses.Select(c => c.Id)) },
                        { "checkoutRef", plan.ReferenceId },
                        { "checkoutId", plan.Transaction.Id.ToString() },
                        { "postalCode", request.PostalCode ?? "" }
                    };

                    var paymentIntent = await RequireGateway().CreatePaymentIntentAsync(
                        minorAmount,
                        plan.Currency,
                        description,
                        plan.User.Email,
                        metadata,
                        $"pi_{plan.ReferenceId}",
                        cancellationToken);

                    if (_checkoutLedgerRepository != null && plan.Transaction.Id > 0)
                    {
                        await _checkoutLedgerRepository.UpdateCheckoutStripeIdsAsync(
                            plan.Transaction.Id, paymentIntent.Id, null, cancellationToken);
                    }

                    return new PaymentResponse
                    {
                        Success = true,
                        PaymentIntentId = paymentIntent.Id,
                        ClientSecret = paymentIntent.ClientSecret,
                        CheckoutReferenceId = plan.ReferenceId,
                        Amount = plan.FinalAmount,
                        Currency = plan.Currency,
                        Status = paymentIntent.Status,
                        CreatedAt = DateTime.UtcNow
                    };
                }
                catch
                {
                    if (_checkoutLedgerRepository != null && plan.Transaction.Id > 0)
                    {
                        await _checkoutLedgerRepository.ReleaseCheckoutReservationAsync(
                            plan.Transaction.Id, "failed", cancellationToken: cancellationToken);
                    }
                    throw;
                }
            }
            catch (PaymentGatewayException ex)
            {
                _logger.LogError(ex, "Stripe error creating payment intent for user ID: {UserId}", userId);
                throw new ApplicationException($"Stripe error: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                throw new ApplicationException(ex.Message);
            }
            catch (ApplicationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error creating payment intent for user ID: {UserId}", userId);
                throw new ApplicationException("An unexpected error occurred while creating payment intent");
            }
        }

        public Task<PaymentResponse> ConfirmPaymentAsync(string paymentIntentId, CancellationToken cancellationToken = default)
            => ConfirmPaymentInternalAsync(null, paymentIntentId, cancellationToken);

        public Task<PaymentResponse> ConfirmPaymentForUserAsync(string userId, string paymentIntentId, CancellationToken cancellationToken = default)
            => ConfirmPaymentInternalAsync(userId, paymentIntentId, cancellationToken);

        private async Task<PaymentResponse> ConfirmPaymentInternalAsync(string? requestingUserId, string paymentIntentId, CancellationToken cancellationToken)
        {
            using var scope = _logger.BeginScope("Confirming payment intent {PaymentIntentId}", paymentIntentId);

            try
            {
                if (string.IsNullOrWhiteSpace(paymentIntentId))
                    throw new ApplicationException("Payment intent ID is required");

                if (paymentIntentId.StartsWith("free_", StringComparison.OrdinalIgnoreCase))
                {
                    if (_checkoutLedgerRepository != null)
                    {
                        var freeTx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(paymentIntentId, cancellationToken);
                        if (freeTx == null || (!string.IsNullOrEmpty(requestingUserId) && !string.Equals(freeTx.UserId, requestingUserId, StringComparison.Ordinal)))
                            throw new UnauthorizedAccessException("Checkout reference not found for this user.");
                    }

                    return new PaymentResponse
                    {
                        Success = true,
                        Message = "Free checkout completed successfully",
                        PaymentIntentId = paymentIntentId,
                        Amount = 0m,
                        Status = "completed",
                        CreatedAt = DateTime.UtcNow
                    };
                }

                if (_checkoutLedgerRepository != null && !string.IsNullOrEmpty(requestingUserId))
                {
                    var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(paymentIntentId, cancellationToken);
                    if (tx != null && !string.Equals(tx.UserId, requestingUserId, StringComparison.Ordinal))
                        throw new UnauthorizedAccessException("You are not authorized to confirm another user's payment.");
                }

                var paymentIntent = await RequireGateway().GetPaymentIntentAsync(paymentIntentId, cancellationToken)
                    ?? throw new InvalidOperationException("PaymentIntent not found.");

                if (!string.IsNullOrEmpty(requestingUserId) &&
                    paymentIntent.Metadata != null &&
                    paymentIntent.Metadata.TryGetValue("userId", out var metaUserId) &&
                    !string.Equals(metaUserId, requestingUserId, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("You are not authorized to confirm another user's payment.");
                }

                if (string.Equals(paymentIntent.Status, "succeeded", StringComparison.OrdinalIgnoreCase))
                {
                    await FinalizeFromPaymentIntentAsync(paymentIntent, null, null, cancellationToken);

                    return new PaymentResponse
                    {
                        Success = true,
                        Message = "Payment confirmed successfully",
                        PaymentIntentId = paymentIntent.Id,
                        Amount = paymentIntent.Amount / 100m,
                        Currency = paymentIntent.Currency,
                        Status = "completed",
                        CreatedAt = DateTime.UtcNow
                    };
                }

                return new PaymentResponse
                {
                    Success = false,
                    Message = $"Payment status: {paymentIntent.Status}",
                    PaymentIntentId = paymentIntent.Id,
                    Status = paymentIntent.Status
                };
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (ApplicationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error confirming payment intent: {PaymentIntentId}", paymentIntentId);
                throw new ApplicationException("An error occurred while confirming payment");
            }
        }

        #endregion

        #region Checkout Session, Status & Webhook Operations

        public async Task<PaymentResponse> CreateCheckoutSessionAsync(string userId, CheckoutRequest request, CancellationToken cancellationToken = default)
        {
            using var scope = _logger.BeginScope("Creating checkout session for user {UserId}", userId);

            try
            {
                if (request == null)
                    throw new ApplicationException("Checkout request is required.");

                var plan = await BuildAuthoritativeCheckoutAsync(
                    userId, request.CourseIds, request.Currency, request.CouponCode, cancellationToken);

                if (plan.FinalAmount == 0m)
                {
                    await ExecuteFreeCheckoutPlanAsync(plan, cancellationToken);
                    return new PaymentResponse
                    {
                        Success = true,
                        PaymentIntentId = plan.ReferenceId,
                        CheckoutReferenceId = plan.ReferenceId,
                        Amount = 0m,
                        Currency = plan.Currency,
                        Status = "completed",
                        CreatedAt = DateTime.UtcNow
                    };
                }

                var safeSuccessBase = ValidateReturnUrl(request.ReturnUrl, "/Learner/Payment/PaymentResult");
                var safeCancelBase = string.IsNullOrWhiteSpace(request.CancelUrl)
                    ? safeSuccessBase
                    : ValidateReturnUrl(request.CancelUrl, "/Learner/Payment/PaymentResult");

                var sepSuccess = safeSuccessBase.Contains('?') ? "&" : "?";
                var sepCancel = safeCancelBase.Contains('?') ? "&" : "?";

                if (_checkoutLedgerRepository != null)
                {
                    var existingPending = await _checkoutLedgerRepository.FindActivePendingCheckoutAsync(
                        userId, plan.Transaction.CourseIdsJson, plan.CouponId, plan.FinalAmount, plan.Currency,
                        request.IdempotencyKey, cancellationToken);
                    if (existingPending != null && !string.IsNullOrWhiteSpace(existingPending.StripeSessionId))
                    {
                        var existingSession = await RequireGateway().GetCheckoutSessionAsync(
                            existingPending.StripeSessionId, cancellationToken);
                        if (existingSession != null && string.Equals(existingSession.Status, "open", StringComparison.OrdinalIgnoreCase))
                        {
                            return new PaymentResponse
                            {
                                Success = true,
                                PaymentIntentId = existingSession.PaymentIntentId ?? existingSession.Id,
                                SessionId = existingSession.Id,
                                ClientSecret = existingSession.ClientSecret,
                                CheckoutUrl = existingSession.Url,
                                CheckoutReferenceId = existingPending.ReferenceId,
                                Amount = existingPending.FinalAmount,
                                Currency = existingPending.Currency,
                                Status = "pending",
                                CreatedAt = existingPending.CreatedAt
                            };
                        }
                    }

                    await _checkoutLedgerRepository.CreateCheckoutWithOptionalCouponReservationAsync(
                        plan.Transaction, plan.CouponId, plan.UsageLimitPerUser, cancellationToken);
                }

                try
                {
                    var lineItems = plan.Snapshots.Select(snap =>
                    {
                        var course = plan.Courses.First(c => c.Id == snap.CourseId);
                        return new GatewayCheckoutLineItem(
                            course.Title,
                            $"Course by {course.Instructor?.FullName ?? "EduLab Instructor"}",
                            (long)Math.Round(snap.FinalPrice * 100m, 0, MidpointRounding.AwayFromZero),
                            plan.Currency,
                            1);
                    }).ToList();

                    var metadata = new Dictionary<string, string>
                    {
                        { "userId", userId },
                        { "courseIds", string.Join(",", plan.Courses.Select(c => c.Id)) },
                        { "checkoutRef", plan.ReferenceId },
                        { "checkoutId", plan.Transaction.Id.ToString() }
                    };

                    var session = await RequireGateway().CreateCheckoutSessionAsync(
                        $"{safeSuccessBase}{sepSuccess}success=true&session_id={{CHECKOUT_SESSION_ID}}",
                        $"{safeCancelBase}{sepCancel}canceled=true&ref={Uri.EscapeDataString(plan.ReferenceId)}",
                        lineItems,
                        metadata,
                        plan.User.Email,
                        $"cs_{plan.ReferenceId}",
                        cancellationToken);

                    if (_checkoutLedgerRepository != null && plan.Transaction.Id > 0)
                    {
                        await _checkoutLedgerRepository.UpdateCheckoutStripeIdsAsync(
                            plan.Transaction.Id, session.PaymentIntentId, session.Id, cancellationToken);
                    }

                    return new PaymentResponse
                    {
                        Success = true,
                        PaymentIntentId = session.PaymentIntentId ?? session.Id,
                        SessionId = session.Id,
                        ClientSecret = session.ClientSecret,
                        CheckoutUrl = session.Url,
                        CheckoutReferenceId = plan.ReferenceId,
                        Amount = plan.FinalAmount,
                        Currency = plan.Currency,
                        Status = "pending",
                        CreatedAt = DateTime.UtcNow
                    };
                }
                catch
                {
                    if (_checkoutLedgerRepository != null && plan.Transaction.Id > 0)
                    {
                        await _checkoutLedgerRepository.ReleaseCheckoutReservationAsync(
                            plan.Transaction.Id, "failed", cancellationToken: cancellationToken);
                    }
                    throw;
                }
            }
            catch (InvalidOperationException ex)
            {
                throw new ApplicationException(ex.Message);
            }
            catch (ApplicationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating checkout session for user ID: {UserId}", userId);
                throw new ApplicationException("An error occurred while creating checkout session");
            }
        }

        public async Task<bool> ProcessPaymentSuccessAsync(string paymentIntentId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(paymentIntentId))
                return false;

            if (paymentIntentId.StartsWith("cs_", StringComparison.OrdinalIgnoreCase))
            {
                var session = await RequireGateway().GetCheckoutSessionAsync(paymentIntentId, cancellationToken);
                if (session == null || !string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
                    return false;

                if (!string.IsNullOrEmpty(session.PaymentIntentId))
                {
                    var pi = await RequireGateway().GetPaymentIntentAsync(session.PaymentIntentId, cancellationToken);
                    if (pi == null) return false;
                    return await FinalizeFromPaymentIntentAsync(pi, session.Id, null, cancellationToken);
                }
                return false;
            }

            var paymentIntent = await RequireGateway().GetPaymentIntentAsync(paymentIntentId, cancellationToken);
            if (paymentIntent == null || !string.Equals(paymentIntent.Status, "succeeded", StringComparison.OrdinalIgnoreCase))
                return false;

            return await FinalizeFromPaymentIntentAsync(paymentIntent, null, null, cancellationToken);
        }

        public async Task<PaymentResponse> ProcessCheckoutSuccessForUserAsync(string userId, string sessionId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new UnauthorizedAccessException("User not authenticated.");
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new ApplicationException("Session ID is required.");

            if (_checkoutLedgerRepository != null)
            {
                var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(sessionId, cancellationToken);
                if (tx != null && !string.Equals(tx.UserId, userId, StringComparison.Ordinal))
                    throw new UnauthorizedAccessException("Cannot finalize another user's checkout session.");
            }

            var session = await RequireGateway().GetCheckoutSessionAsync(sessionId, cancellationToken)
                ?? throw new ApplicationException("Checkout session not found.");

            if (session.Metadata != null &&
                session.Metadata.TryGetValue("userId", out var metaUserId) &&
                !string.Equals(metaUserId, userId, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("Cannot finalize another user's checkout session.");
            }

            if (!string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
            {
                return new PaymentResponse
                {
                    Success = false,
                    SessionId = session.Id,
                    PaymentIntentId = session.PaymentIntentId ?? session.Id,
                    Status = session.PaymentStatus ?? "unpaid",
                    Message = "Payment has not been completed."
                };
            }

            if (!string.IsNullOrEmpty(session.PaymentIntentId))
            {
                var pi = await RequireGateway().GetPaymentIntentAsync(session.PaymentIntentId, cancellationToken);
                if (pi != null)
                {
                    await FinalizeFromPaymentIntentAsync(pi, session.Id, null, cancellationToken);
                }
            }

            return new PaymentResponse
            {
                Success = true,
                SessionId = session.Id,
                PaymentIntentId = session.PaymentIntentId ?? session.Id,
                Amount = (session.AmountTotal ?? 0) / 100m,
                Currency = session.Currency ?? "usd",
                Status = "completed",
                Message = "Payment completed successfully.",
                CreatedAt = DateTime.UtcNow
            };
        }

        public async Task<PaymentResponse> GetCheckoutStatusAsync(string userId, string referenceOrStripeId, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(userId))
                throw new UnauthorizedAccessException("User not authenticated.");

            if (_checkoutLedgerRepository == null)
                throw new ApplicationException("Checkout status store unavailable.");

            var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(referenceOrStripeId, cancellationToken);
            if (tx == null || !string.Equals(tx.UserId, userId, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Checkout not found for this user.");

            return new PaymentResponse
            {
                Success = string.Equals(tx.Status, "completed", StringComparison.OrdinalIgnoreCase),
                CheckoutReferenceId = tx.ReferenceId,
                PaymentIntentId = tx.StripePaymentIntentId ?? tx.ReferenceId,
                SessionId = tx.StripeSessionId,
                Amount = tx.FinalAmount,
                Currency = tx.Currency,
                Status = tx.Status,
                CreatedAt = tx.CreatedAt
            };
        }

        public async Task<bool> HandleStripeWebhookAsync(string jsonPayload, string stripeSignature, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_webhookSecret))
            {
                _logger.LogError("Stripe WebhookSecret is not configured.");
                throw new InvalidOperationException("Stripe webhook secret is not configured.");
            }

            if (string.IsNullOrWhiteSpace(stripeSignature))
                throw new UnauthorizedAccessException("Missing Stripe-Signature header.");

            var stripeEvent = RequireGateway().ConstructWebhookEvent(jsonPayload, stripeSignature, _webhookSecret);

            if (stripeEvent.Livemode)
            {
                _logger.LogWarning("Rejected live-mode Stripe event {EventId} in Test Mode", stripeEvent.Id);
                throw new InvalidOperationException("Live-mode Stripe events are not permitted in Test Mode.");
            }

            if (_checkoutLedgerRepository != null &&
                await _checkoutLedgerRepository.IsStripeEventProcessedAsync(stripeEvent.Id, cancellationToken))
            {
                return true;
            }

            switch (stripeEvent.Type)
            {
                case "payment_intent.succeeded":
                {
                    if (stripeEvent.PaymentIntent is { } pi &&
                        string.Equals(pi.Status, "succeeded", StringComparison.OrdinalIgnoreCase))
                    {
                        await FinalizeFromPaymentIntentAsync(pi, null, stripeEvent, cancellationToken);
                    }
                    break;
                }
                case "checkout.session.completed":
                {
                    if (stripeEvent.CheckoutSession is { } session &&
                        string.Equals(session.PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase))
                    {
                        var tx = _checkoutLedgerRepository != null
                            ? await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(session.Id, cancellationToken)
                            : null;
                        if (tx == null && !string.IsNullOrEmpty(session.PaymentIntentId) && _checkoutLedgerRepository != null)
                            tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(session.PaymentIntentId, cancellationToken);

                        if (tx == null)
                            throw new KeyNotFoundException($"Checkout transaction not found for session {session.Id}.");

                        if (session.Metadata != null &&
                            session.Metadata.TryGetValue("userId", out var metaUser) &&
                            !string.Equals(metaUser, tx.UserId, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException("Session userId metadata mismatch.");
                        }

                        var receivedMinor = session.AmountTotal ?? 0L;
                        var currency = session.Currency ?? "usd";
                        try
                        {
                            await _checkoutLedgerRepository!.FinalizePaidCheckoutAtomicallyAsync(
                                tx.Id,
                                stripeEvent.Id,
                                stripeEvent.Type,
                                session.PaymentIntentId ?? tx.StripePaymentIntentId,
                                session.Id,
                                null,
                                receivedMinor,
                                currency,
                                cancellationToken);

                            await NotifyAndEmailAfterFinalizationAsync(tx, cancellationToken);
                        }
                        catch (Exception ex) when (ex is not InvalidOperationException)
                        {
                            await _checkoutLedgerRepository!.MarkCheckoutNeedsReconciliationAsync(tx.Id, cancellationToken);
                            throw;
                        }
                    }
                    break;
                }
                case "payment_intent.payment_failed":
                case "payment_intent.canceled":
                {
                    if (stripeEvent.PaymentIntent is { } failedPi && _checkoutLedgerRepository != null)
                    {
                        var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(failedPi.Id, cancellationToken);
                        if (tx != null)
                        {
                            var targetStatus = stripeEvent.Type == "payment_intent.canceled" ? "canceled" : "failed";
                            await _checkoutLedgerRepository.ReleaseCheckoutReservationAsync(
                                tx.Id, targetStatus, stripeEvent.Id, stripeEvent.Type, cancellationToken);
                        }
                    }
                    break;
                }
                case "checkout.session.expired":
                {
                    if (stripeEvent.CheckoutSession is { } expiredSession && _checkoutLedgerRepository != null)
                    {
                        var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(expiredSession.Id, cancellationToken);
                        if (tx != null)
                        {
                            await _checkoutLedgerRepository.ReleaseCheckoutReservationAsync(
                                tx.Id, "canceled", stripeEvent.Id, stripeEvent.Type, cancellationToken);
                        }
                    }
                    break;
                }
                case "refund.updated":
                case "refund.failed":
                {
                    if (stripeEvent.Refund is { } stripeRefund && _checkoutLedgerRepository != null)
                    {
                        var matchingReq = await _refundRequestRepository.GetByStripeRefundIdAsync(
                            stripeRefund.Id,
                            cancellationToken);
                        if (matchingReq != null && matchingReq.Payment != null)
                        {
                            if (string.Equals(stripeRefund.Status, "succeeded", StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(matchingReq.Status, "pending_stripe", StringComparison.OrdinalIgnoreCase))
                            {
                                var amt = stripeRefund.Amount / 100m;
                                var isFull = (matchingReq.Payment.RefundedAmount + amt) >= matchingReq.Payment.Amount;
                                await _checkoutLedgerRepository.FinalizeRefundAtomicallyAsync(
                                    matchingReq.Id, matchingReq.PaymentId, matchingReq.UserId, matchingReq.Payment.CourseId,
                                    matchingReq.ProcessedBy ?? "stripe_webhook", stripeRefund.Id, amt,
                                    SD.RefundStatusAccepted, isFull, cancellationToken);
                            }
                            else if (string.Equals(stripeRefund.Status, "failed", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(stripeRefund.Status, "canceled", StringComparison.OrdinalIgnoreCase))
                            {
                                await _checkoutLedgerRepository.MarkRefundFailedAsync(
                                    matchingReq.Id, matchingReq.ProcessedBy ?? "stripe_webhook",
                                    $"Stripe refund {stripeRefund.Status}", cancellationToken);
                            }
                        }
                    }
                    break;
                }
                default:
                    _logger.LogInformation("Unhandled Stripe webhook event type: {EventType}", stripeEvent.Type);
                    break;
            }

            return true;
        }

        private async Task<bool> FinalizeFromPaymentIntentAsync(
            GatewayPaymentIntent paymentIntent,
            string? sessionId,
            GatewayWebhookEvent? stripeEvent,
            CancellationToken cancellationToken)
        {
            if (_checkoutLedgerRepository != null)
            {
                var tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(paymentIntent.Id, cancellationToken);
                if (tx == null && paymentIntent.Metadata != null && paymentIntent.Metadata.TryGetValue("checkoutRef", out var chkRef))
                    tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(chkRef, cancellationToken);
                if (tx == null && !string.IsNullOrEmpty(sessionId))
                    tx = await _checkoutLedgerRepository.GetCheckoutByAnyRefAsync(sessionId, cancellationToken);

                if (tx == null)
                    throw new KeyNotFoundException($"Checkout transaction not found for PaymentIntent {paymentIntent.Id}.");

                if (paymentIntent.Metadata != null &&
                    paymentIntent.Metadata.TryGetValue("userId", out var metaUser) &&
                    !string.Equals(metaUser, tx.UserId, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("PaymentIntent userId metadata mismatch.");
                }

                var wasAlreadyCompleted = string.Equals(tx.Status, "completed", StringComparison.OrdinalIgnoreCase);

                try
                {
                    await _checkoutLedgerRepository.FinalizePaidCheckoutAtomicallyAsync(
                        tx.Id,
                        stripeEvent?.Id,
                        stripeEvent?.Type,
                        paymentIntent.Id,
                        sessionId ?? tx.StripeSessionId,
                        paymentIntent.LatestChargeId,
                        paymentIntent.AmountReceived > 0 ? paymentIntent.AmountReceived : paymentIntent.Amount,
                        paymentIntent.Currency ?? "usd",
                        cancellationToken);

                    if (!wasAlreadyCompleted)
                        await NotifyAndEmailAfterFinalizationAsync(tx, cancellationToken);

                    return true;
                }
                catch (Exception ex) when (ex is not InvalidOperationException)
                {
                    await _checkoutLedgerRepository.MarkCheckoutNeedsReconciliationAsync(tx.Id, cancellationToken);
                    throw;
                }
            }

            // Legacy repository fallback when ICheckoutLedgerRepository is not supplied (unit tests)
            if (paymentIntent.Metadata != null &&
                paymentIntent.Metadata.TryGetValue("userId", out var userId) &&
                paymentIntent.Metadata.TryGetValue("courseIds", out var courseIdsStr))
            {
                var courseIds = courseIdsStr.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
                decimal totalPaid = paymentIntent.Amount / 100m;
                decimal perCourseAmount = courseIds.Count > 0 ? Math.Round(totalPaid / courseIds.Count, 2) : 0;

                var payments = courseIds.Select(courseId => new Payment
                {
                    UserId = userId,
                    CourseId = courseId,
                    Amount = perCourseAmount,
                    Currency = paymentIntent.Currency ?? "usd",
                    PaymentMethod = "stripe",
                    Status = "completed",
                    PaidAt = DateTime.UtcNow,
                    StripeSessionId = sessionId ?? paymentIntent.Id,
                    PaymentIntentId = paymentIntent.Id
                }).ToList();

                await _paymentRepository.CreateBulkPaymentsAsync(payments, cancellationToken);

                var enrollments = courseIds.Select(courseId => new Enrollment
                {
                    UserId = userId,
                    CourseId = courseId,
                    EnrolledAt = DateTime.UtcNow
                }).ToList();

                await _enrollmentRepository.CreateBulkEnrollmentsAsync(enrollments, cancellationToken);

                var cart = await _cartRepository.GetCartByUserIdAsync(userId, cancellationToken);
                if (cart != null)
                    await _cartRepository.ClearCartAsync(cart.Id, cancellationToken);

                return true;
            }

            return false;
        }

        private async Task ExecuteFreeCheckoutPlanAsync(AuthoritativeCheckoutPlan plan, CancellationToken cancellationToken)
        {
            if (_checkoutLedgerRepository != null)
            {
                await _checkoutLedgerRepository.FinalizeFreeCheckoutAtomicallyAsync(
                    plan.Transaction, plan.CouponId, plan.UsageLimitPerUser, cancellationToken);
            }
            else
            {
                var payments = plan.Courses.Select(c => new Payment
                {
                    UserId = plan.User.Id,
                    CourseId = c.Id,
                    Amount = 0m,
                    Currency = plan.Currency,
                    PaymentMethod = "free",
                    Status = "completed",
                    PaidAt = DateTime.UtcNow,
                    StripeSessionId = plan.ReferenceId,
                    PaymentIntentId = plan.ReferenceId
                }).ToList();

                await _paymentRepository.CreateBulkPaymentsAsync(payments, cancellationToken);

                var enrollments = plan.Courses.Select(c => new Enrollment
                {
                    UserId = plan.User.Id,
                    CourseId = c.Id,
                    EnrolledAt = DateTime.UtcNow
                }).ToList();

                await _enrollmentRepository.CreateBulkEnrollmentsAsync(enrollments, cancellationToken);

                var cart = await _cartRepository.GetCartByUserIdAsync(plan.User.Id, cancellationToken);
                if (cart != null)
                    await _cartRepository.ClearCartAsync(cart.Id, cancellationToken);
            }

            await SendFreeCheckoutConfirmationAsync(plan.User.Id, plan.Courses.Select(c => c.Id).ToList(), plan.User, plan.ReferenceId, cancellationToken);
        }

        private async Task NotifyAndEmailAfterFinalizationAsync(CheckoutTransaction tx, CancellationToken cancellationToken)
        {
            try
            {
                var courseIds = JsonSerializer.Deserialize<List<int>>(tx.CourseIdsJson) ?? new List<int>();
                var paidUser = await _userManager.FindByIdAsync(tx.UserId);
                if (paidUser != null && !string.IsNullOrEmpty(paidUser.Email))
                {
                    var purchasedCourses = await GetPurchasedCourses(courseIds, cancellationToken);
                    var emailHtml = _emailTemplateService.GeneratePaymentSuccessEmail(
                        paidUser, purchasedCourses, tx.FinalAmount, "بطاقة ائتمان", DateTime.UtcNow,
                        tx.StripePaymentIntentId ?? tx.ReferenceId, paidUser.PreferredLanguage ?? "en");

                    await _emailSender.SendEmailAsync(
                        paidUser.Email,
                        _emailTemplateService.GetLocalizedText("EmailSubjectPaymentSuccess", paidUser.PreferredLanguage ?? "en"),
                        emailHtml);
                }

                var paidLang = string.IsNullOrWhiteSpace(paidUser?.PreferredLanguage) ? "en" : paidUser.PreferredLanguage.ToLower();
                var formattedAmount = tx.FinalAmount.ToString("N2");
                var paidTitle = _emailTemplateService.GetLocalizedText(NotificationMessages.PaymentSuccess_Title, paidLang);
                var paidMsg = _emailTemplateService.GetFormattedText(NotificationMessages.PaymentSuccess_Msg, paidLang, formattedAmount);

                await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                {
                    Title = paidTitle,
                    Message = paidMsg,
                    TitleKey = NotificationMessages.PaymentSuccess_Title,
                    MessageKey = NotificationMessages.PaymentSuccess_Msg,
                    Parameters = JsonSerializer.Serialize(new { amount = formattedAmount }),
                    Type = NotificationTypeDto.Enrollment,
                    UserId = tx.UserId,
                    RelatedEntityId = tx.StripePaymentIntentId ?? tx.ReferenceId,
                    RelatedEntityType = "Payment"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Post-payment notification/email failed for checkout {CheckoutId}", tx.Id);
            }
        }

        #endregion

        #region Private Helper Methods

        private async Task UpdateUserInformationAsync(ApplicationUser user, PaymentRequest request, CancellationToken cancellationToken)
        {
            bool needsUpdate = false;

            if (!string.IsNullOrEmpty(request.FullName) && user.FullName != request.FullName)
            {
                user.FullName = request.FullName;
                needsUpdate = true;
            }

            if (!string.IsNullOrEmpty(request.PhoneNumber) && user.PhoneNumber != request.PhoneNumber)
            {
                user.PhoneNumber = request.PhoneNumber;
                needsUpdate = true;
            }

            if (!string.IsNullOrEmpty(request.PostalCode) && user.PostalCode != request.PostalCode)
            {
                user.PostalCode = request.PostalCode;
                needsUpdate = true;
            }

            if (needsUpdate)
                await _userManager.UpdateAsync(user);
        }

        private async Task SendFreeCheckoutConfirmationAsync(string userId, List<int> courseIds, ApplicationUser user, string freeRef, CancellationToken cancellationToken)
        {
            try
            {
                if (user != null && !string.IsNullOrEmpty(user.Email))
                {
                    var purchasedCourses = await GetPurchasedCourses(courseIds, cancellationToken);
                    var email = _emailTemplateService.GeneratePaymentSuccessEmail(
                        user, purchasedCourses, 0, "مجاني", DateTime.UtcNow, freeRef, user.PreferredLanguage ?? "en");

                    await _emailSender.SendEmailAsync(
                        user.Email,
                        _emailTemplateService.GetLocalizedText("EmailSubjectPaymentSuccess", user.PreferredLanguage ?? "en"),
                        email);
                }

                var freeUserLang = string.IsNullOrWhiteSpace(user?.PreferredLanguage) ? "en" : user.PreferredLanguage.ToLower();
                var freeTitle = _emailTemplateService.GetLocalizedText(NotificationMessages.EnrollmentSuccess_Title, freeUserLang);
                var freeMsg = _emailTemplateService.GetFormattedText(NotificationMessages.BulkEnrollmentSuccess_Msg, freeUserLang, courseIds.Count);

                await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                {
                    Title = freeTitle,
                    Message = freeMsg,
                    TitleKey = NotificationMessages.EnrollmentSuccess_Title,
                    MessageKey = NotificationMessages.BulkEnrollmentSuccess_Msg,
                    Parameters = JsonSerializer.Serialize(new { count = courseIds.Count }),
                    Type = NotificationTypeDto.Enrollment,
                    UserId = userId,
                    RelatedEntityId = freeRef,
                    RelatedEntityType = "Payment"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Post-free-checkout notification/email failed for user {UserId}", userId);
            }
        }

        private async Task<List<Course>> GetPurchasedCourses(List<int> courseIds, CancellationToken cancellationToken = default)
        {
            var courses = new List<Course>();
            foreach (var courseId in courseIds)
            {
                var course = await _courseRepository.GetCourseByIdAsync(courseId, false, cancellationToken);
                if (course != null)
                    courses.Add(course);
            }
            return courses;
        }

        #endregion

        #region Refund Operations

        public async Task<RefundResponseDto> RefundAsync(string userId, RefundRequestDto request, CancellationToken cancellationToken = default)
        {
            try
            {
                var payment = await _paymentRepository.GetPaymentByIdAsync(request.PaymentId, cancellationToken);
                if (payment == null || !string.Equals(payment.UserId, userId, StringComparison.Ordinal))
                    return new RefundResponseDto { Success = false, Message = "Payment not found or does not belong to this user." };

                if (string.Equals(payment.Status, SD.PaymentStatusRefunded, StringComparison.OrdinalIgnoreCase))
                    return new RefundResponseDto { Success = false, Message = "This payment has already been refunded." };

                if (payment.Amount <= 0)
                    return new RefundResponseDto { Success = false, Message = "Free courses cannot be refunded." };

                var refundableBalance = Math.Round(payment.Amount - payment.RefundedAmount, 2, MidpointRounding.AwayFromZero);
                if (refundableBalance <= 0)
                    return new RefundResponseDto { Success = false, Message = "No refundable balance remains for this payment." };

                if (!string.Equals(payment.Status, SD.PaymentStatusCompleted, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(payment.Status, "partially_refunded", StringComparison.OrdinalIgnoreCase))
                {
                    return new RefundResponseDto { Success = false, Message = "Only completed payments can be refunded." };
                }

                var requestedAmount = request.Amount ?? refundableBalance;
                if (requestedAmount <= 0 || requestedAmount > refundableBalance)
                    return new RefundResponseDto { Success = false, Message = $"Requested refund amount exceeds refundable balance ({refundableBalance:N2})." };

                var existingRequest = await _refundRequestRepository.GetByPaymentIdAsync(request.PaymentId, cancellationToken);
                if (existingRequest != null &&
                    (string.Equals(existingRequest.Status, SD.RefundStatusPending, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(existingRequest.Status, "processing", StringComparison.OrdinalIgnoreCase)))
                {
                    return new RefundResponseDto { Success = false, Message = "A refund request for this payment is already under review." };
                }

                var daysSincePurchase = (DateTime.UtcNow - payment.PaidAt).TotalDays;
                if (daysSincePurchase > 7)
                    return new RefundResponseDto { Success = false, Message = $"Refund window has expired. ({daysSincePurchase:F1} days have passed)" };

                var enrollment = await _enrollmentRepository.GetUserCourseEnrollmentAsync(userId, payment.CourseId, cancellationToken);
                if (enrollment != null)
                {
                    var progressPercent = await _courseProgressService.GetCourseProgressPercentageAsync(enrollment.Id, cancellationToken);
                    if (progressPercent >= 25)
                        return new RefundResponseDto { Success = false, Message = $"Refund not eligible. Course progress is {progressPercent:F1}% (must be less than 25%)." };
                }

                var refundRequest = await _refundRequestRepository.CreateAsync(new RefundRequest
                {
                    PaymentId = request.PaymentId,
                    UserId = userId,
                    Reason = request.Reason ?? "",
                    RequestedAmount = requestedAmount,
                    Status = SD.RefundStatusPending,
                    IdempotencyKey = $"refund_req_{request.PaymentId}_{Guid.NewGuid():N}",
                    CreatedAt = DateTime.UtcNow
                }, cancellationToken);

                var user = await _userManager.FindByIdAsync(userId);
                if (user != null)
                {
                    var reqLang = string.IsNullOrWhiteSpace(user.PreferredLanguage) ? "en" : user.PreferredLanguage.ToLower();
                    var courseTitle = payment.Course?.Title ?? "";
                    await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                    {
                        Title = _emailTemplateService.GetLocalizedText(NotificationMessages.RefundRequestSubmitted_Title, reqLang),
                        Message = _emailTemplateService.GetFormattedText(NotificationMessages.RefundRequestSubmitted_Msg, reqLang, courseTitle),
                        TitleKey = NotificationMessages.RefundRequestSubmitted_Title,
                        MessageKey = NotificationMessages.RefundRequestSubmitted_Msg,
                        Parameters = JsonSerializer.Serialize(new { courseTitle }),
                        Type = NotificationTypeDto.System,
                        UserId = userId,
                        RelatedEntityId = request.PaymentId.ToString(),
                        RelatedEntityType = "Refund"
                    });
                }

                return new RefundResponseDto
                {
                    Success = true,
                    Message = "تم تقديم طلب الاسترداد بنجاح وسيتم مراجعته من الإدارة.",
                    RefundedAmount = requestedAmount
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error processing refund for user {UserId}", userId);
                throw new ApplicationException("An unexpected error occurred while processing the refund.");
            }
        }

        public async Task<List<AdminRefundRequestDto>> AdminGetRefundRequestsAsync(CancellationToken cancellationToken = default)
        {
            var requests = await _refundRequestRepository.GetAllAsync(cancellationToken);
            return requests.Select(r => new AdminRefundRequestDto
            {
                Id = r.Id,
                PaymentId = r.PaymentId,
                UserId = r.UserId,
                UserName = r.User?.FullName ?? r.User?.UserName ?? "Unknown",
                UserEmail = r.User?.Email ?? "",
                CourseTitle = r.Payment?.Course?.Title ?? "Unknown Course",
                CourseThumbnail = r.Payment?.Course?.ThumbnailUrl,
                Amount = r.RequestedAmount ?? r.Payment?.Amount ?? 0,
                Reason = r.Reason,
                Status = r.Status,
                CreatedAt = r.CreatedAt,
                ProcessedAt = r.ProcessedAt,
                ProcessedBy = r.ProcessedBy,
                RejectionReason = r.RejectionReason,
                StripeRefundId = r.StripeRefundId
            }).ToList();
        }

        public async Task<RefundResponseDto> AdminProcessRefundAsync(int requestId, string adminId, bool approve, string? rejectionReason = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var refundRequest = await _refundRequestRepository.GetByIdAsync(requestId, cancellationToken);
                if (refundRequest == null)
                    return new RefundResponseDto { Success = false, Message = "Refund request not found." };

                var isReconcilePendingStripe = approve &&
                    string.Equals(refundRequest.Status, "pending_stripe", StringComparison.OrdinalIgnoreCase);

                if (!string.Equals(refundRequest.Status, SD.RefundStatusPending, StringComparison.OrdinalIgnoreCase) &&
                    !isReconcilePendingStripe)
                {
                    return new RefundResponseDto { Success = false, Message = "This refund request has already been processed." };
                }

                var payment = refundRequest.Payment;
                if (payment == null)
                    return new RefundResponseDto { Success = false, Message = "Associated payment not found." };

                if (!approve)
                {
                    refundRequest.Status = SD.RefundStatusRejected;
                    refundRequest.ProcessedAt = DateTime.UtcNow;
                    refundRequest.ProcessedBy = adminId;
                    refundRequest.RejectionReason = rejectionReason;
                    await _refundRequestRepository.UpdateAsync(refundRequest, cancellationToken);

                    await SendRefundRejectionNotificationAndEmailAsync(
                        refundRequest, payment, rejectionReason, cancellationToken);

                    return new RefundResponseDto { Success = true, Message = "تم رفض طلب الاسترداد." };
                }

                if (!string.Equals(payment.Status, SD.PaymentStatusCompleted, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(payment.Status, SD.PaymentStatusSucceeded, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(payment.Status, SD.PaymentStatusPaid, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(payment.Status, "partially_refunded", StringComparison.OrdinalIgnoreCase))
                {
                    return new RefundResponseDto { Success = false, Message = "Only completed payments can be refunded." };
                }

                // Atomic pending -> processing transition prevents concurrent double-refunds
                if (_checkoutLedgerRepository != null && !isReconcilePendingStripe)
                {
                    var locked = await _checkoutLedgerRepository.TryTransitionRefundRequestToProcessingAsync(requestId, cancellationToken);
                    if (!locked)
                        return new RefundResponseDto { Success = false, Message = "This refund request is already being processed." };
                }

                var refundableBalance = Math.Round(payment.Amount - payment.RefundedAmount, 2, MidpointRounding.AwayFromZero);
                var refundAmount = refundRequest.RequestedAmount ?? refundableBalance;

                if (refundableBalance <= 0 || refundAmount <= 0 || refundAmount > refundableBalance)
                {
                    if (_checkoutLedgerRepository != null)
                        await _checkoutLedgerRepository.MarkRefundFailedAsync(requestId, adminId, "Refund exceeds refundable balance.", cancellationToken);
                    return new RefundResponseDto { Success = false, Message = "Refund amount exceeds refundable payment balance." };
                }

                // Resolve correct Stripe PaymentIntent or Charge identifier (never pass cs_... to PaymentIntent!)
                string? paymentIntentId = !string.IsNullOrWhiteSpace(payment.PaymentIntentId) && payment.PaymentIntentId.StartsWith("pi_", StringComparison.OrdinalIgnoreCase)
                    ? payment.PaymentIntentId
                    : (!string.IsNullOrWhiteSpace(payment.StripeSessionId) && payment.StripeSessionId.StartsWith("pi_", StringComparison.OrdinalIgnoreCase)
                        ? payment.StripeSessionId
                        : null);

                string? chargeId = !string.IsNullOrWhiteSpace(payment.ChargeId) && payment.ChargeId.StartsWith("ch_", StringComparison.OrdinalIgnoreCase)
                    ? payment.ChargeId
                    : null;

                if (paymentIntentId == null && chargeId == null &&
                    !string.IsNullOrWhiteSpace(payment.StripeSessionId) &&
                    payment.StripeSessionId.StartsWith("cs_", StringComparison.OrdinalIgnoreCase))
                {
                    var session = await RequireGateway().GetCheckoutSessionAsync(payment.StripeSessionId, cancellationToken);
                    paymentIntentId = session?.PaymentIntentId;
                }

                string? refundId = null;
                string stripeRefundStatus = "succeeded";

                if (paymentIntentId != null || chargeId != null)
                {
                    try
                    {
                        var stripeRefund = await RequireGateway().CreateRefundAsync(
                            paymentIntentId,
                            chargeId,
                            (long)Math.Round(refundAmount * 100m, 0, MidpointRounding.AwayFromZero),
                            refundRequest.IdempotencyKey ?? $"refund_req_{requestId}",
                            cancellationToken);
                        refundId = stripeRefund.Id;
                        stripeRefundStatus = stripeRefund.Status;

                        if (string.Equals(stripeRefundStatus, "failed", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(stripeRefundStatus, "canceled", StringComparison.OrdinalIgnoreCase))
                        {
                            if (_checkoutLedgerRepository != null)
                                await _checkoutLedgerRepository.MarkRefundFailedAsync(requestId, adminId, $"Stripe refund {stripeRefundStatus}", cancellationToken);
                            return new RefundResponseDto { Success = false, Message = $"Stripe refund {stripeRefundStatus}." };
                        }
                    }
                    catch (PaymentGatewayException ex)
                    {
                        _logger.LogError(ex, "Stripe refund failed for payment {PaymentId}", payment.Id);
                        if (_checkoutLedgerRepository != null)
                            await _checkoutLedgerRepository.MarkRefundFailedAsync(requestId, adminId, ex.Message, cancellationToken);
                        return new RefundResponseDto { Success = false, Message = $"Stripe refund failed: {ex.Message}" };
                    }
                }

                var isFullRefund = (payment.RefundedAmount + refundAmount) >= payment.Amount;
                var finalReqStatus = string.Equals(stripeRefundStatus, "succeeded", StringComparison.OrdinalIgnoreCase)
                    ? SD.RefundStatusAccepted
                    : "pending_stripe";

                if (_checkoutLedgerRepository != null)
                {
                    await _checkoutLedgerRepository.FinalizeRefundAtomicallyAsync(
                        requestId, payment.Id, refundRequest.UserId, payment.CourseId, adminId,
                        refundId ?? string.Empty, refundAmount, finalReqStatus, isFullRefund, cancellationToken);
                }
                else
                {
                    await _paymentRepository.UpdatePaymentStatusAsync(payment.Id, isFullRefund ? "refunded" : "partially_refunded", cancellationToken);
                    if (isFullRefund)
                    {
                        var enrollment = await _enrollmentRepository.GetUserCourseEnrollmentAsync(refundRequest.UserId, payment.CourseId, cancellationToken);
                        if (enrollment != null)
                            await _enrollmentRepository.DeleteEnrollmentAsync(enrollment.Id, cancellationToken);
                    }
                    refundRequest.Status = finalReqStatus;
                    refundRequest.ProcessedAt = DateTime.UtcNow;
                    refundRequest.ProcessedBy = adminId;
                    refundRequest.StripeRefundId = refundId;
                    refundRequest.RefundedAmount = refundAmount;
                    await _refundRequestRepository.UpdateAsync(refundRequest, cancellationToken);
                }

                await SendRefundApprovalNotificationAndEmailAsync(
                    refundRequest, payment, refundAmount, refundId, cancellationToken);

                return new RefundResponseDto
                {
                    Success = true,
                    Message = "تمت الموافقة على طلب الاسترداد وتم استرجاع المبلغ.",
                    RefundId = refundId,
                    RefundedAmount = refundAmount
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error processing refund request {RequestId} by admin {AdminId}", requestId, adminId);
                throw new ApplicationException("An unexpected error occurred while processing the refund.");
            }
        }

        private async Task SendRefundRejectionNotificationAndEmailAsync(
            RefundRequest refundRequest, Payment payment, string? rejectionReason, CancellationToken cancellationToken)
        {
            try
            {
                var user = await _userManager.FindByIdAsync(refundRequest.UserId);
                var course = payment.Course ?? await _courseRepository.GetCourseByIdAsync(payment.CourseId, false, cancellationToken);
                var lang = string.IsNullOrWhiteSpace(user?.PreferredLanguage) ? "en" : user.PreferredLanguage.ToLower();

                if (user != null && !string.IsNullOrEmpty(user.Email) && course != null)
                {
                    var html = _emailTemplateService.GenerateRefundRejectionEmail(
                        user, course, rejectionReason ?? "", lang);
                    await _emailSender.SendEmailAsync(
                        user.Email,
                        _emailTemplateService.GetLocalizedText("EmailSubjectRefundRejected", lang),
                        html);
                }

                await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                {
                    Title = _emailTemplateService.GetLocalizedText(NotificationMessages.RefundRejected_Title, lang),
                    Message = _emailTemplateService.GetFormattedText(
                        NotificationMessages.RefundRejected_Msg, lang, course?.Title ?? "", rejectionReason ?? ""),
                    TitleKey = NotificationMessages.RefundRejected_Title,
                    MessageKey = NotificationMessages.RefundRejected_Msg,
                    Parameters = JsonSerializer.Serialize(new { courseTitle = course?.Title ?? "", reason = rejectionReason ?? "" }),
                    Type = NotificationTypeDto.System,
                    UserId = refundRequest.UserId,
                    RelatedEntityId = payment.Id.ToString(),
                    RelatedEntityType = "Refund"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send refund rejection notification/email for request {RequestId}", refundRequest.Id);
            }
        }

        private async Task SendRefundApprovalNotificationAndEmailAsync(
            RefundRequest refundRequest, Payment payment, decimal refundAmount, string? refundId, CancellationToken cancellationToken)
        {
            try
            {
                var user = await _userManager.FindByIdAsync(refundRequest.UserId);
                var course = payment.Course ?? await _courseRepository.GetCourseByIdAsync(payment.CourseId, false, cancellationToken);
                var lang = string.IsNullOrWhiteSpace(user?.PreferredLanguage) ? "en" : user.PreferredLanguage.ToLower();

                if (user != null && !string.IsNullOrEmpty(user.Email) && course != null)
                {
                    var html = _emailTemplateService.GenerateRefundConfirmationEmail(
                        user, course, refundAmount, DateTime.UtcNow,
                        refundId ?? payment.StripeSessionId ?? payment.Id.ToString(), lang);
                    await _emailSender.SendEmailAsync(
                        user.Email,
                        _emailTemplateService.GetLocalizedText("EmailSubjectRefundApproved", lang),
                        html);
                }

                await _notificationService.CreateNotificationAsync(new CreateNotificationDto
                {
                    Title = _emailTemplateService.GetLocalizedText(NotificationMessages.RefundApproved_Title, lang),
                    Message = _emailTemplateService.GetFormattedText(
                        NotificationMessages.RefundApproved_Msg, lang, refundAmount.ToString("N2"), course?.Title ?? ""),
                    TitleKey = NotificationMessages.RefundApproved_Title,
                    MessageKey = NotificationMessages.RefundApproved_Msg,
                    Parameters = JsonSerializer.Serialize(new { amount = refundAmount.ToString("N2"), courseTitle = course?.Title ?? "" }),
                    Type = NotificationTypeDto.System,
                    UserId = refundRequest.UserId,
                    RelatedEntityId = payment.Id.ToString(),
                    RelatedEntityType = "Refund"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send refund approval notification/email for request {RequestId}", refundRequest.Id);
            }
        }

        #endregion

        public async Task<List<PaymentDto>> GetUserPaymentsAsync(string userId, CancellationToken cancellationToken = default)
        {
            var payments = await _paymentRepository.GetUserPaymentsAsync(userId, cancellationToken);
            var paymentDtos = new List<PaymentDto>();

            foreach (var payment in payments)
            {
                var course = await _courseRepository.GetCourseByIdAsync(payment.CourseId, false, cancellationToken);
                var enrollment = await _enrollmentRepository.GetUserCourseEnrollmentAsync(userId, payment.CourseId, cancellationToken);
                decimal progress = enrollment != null
                    ? await _courseProgressService.GetCourseProgressPercentageAsync(enrollment.Id, cancellationToken)
                    : 0m;

                var refundRequest = await _refundRequestRepository.GetByPaymentIdAsync(payment.Id, cancellationToken);
                var refundStatus = refundRequest?.Status;

                bool isRefundable = payment.Amount > 0 &&
                                    (payment.Amount - payment.RefundedAmount) > 0 &&
                                    (DateTime.UtcNow - payment.PaidAt).TotalDays <= 7 &&
                                    progress < 25 &&
                                    (payment.Status == SD.PaymentStatusCompleted || payment.Status == SD.PaymentStatusSucceeded || payment.Status == SD.PaymentStatusPaid || payment.Status == "partially_refunded") &&
                                    refundStatus != SD.RefundStatusPending &&
                                    refundStatus != "processing" &&
                                    refundStatus != SD.RefundStatusAccepted;

                paymentDtos.Add(new PaymentDto
                {
                    Id = payment.Id,
                    Amount = payment.Amount,
                    Status = payment.Status,
                    PaidAt = payment.PaidAt,
                    StripeSessionId = payment.StripeSessionId,
                    CourseId = payment.CourseId,
                    CourseTitle = course?.Title ?? "Unknown Course",
                    CourseThumbnail = course?.ThumbnailUrl,
                    IsRefundable = isRefundable,
                    RefundStatus = refundStatus
                });
            }

            return paymentDtos.OrderByDescending(p => p.PaidAt).ToList();
        }
    }
}
