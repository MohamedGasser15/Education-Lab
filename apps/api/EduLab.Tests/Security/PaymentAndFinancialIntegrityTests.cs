using EduLab_Application.Common.Constants;
using EduLab_Application.DTOs.Coupon;
using EduLab.Tests.Fakes;
using EduLab_Application.DTOs.Payment;
using EduLab_Application.ServiceInterfaces;
using EduLab_Application.Services;
using EduLab_Domain.Entities;
using EduLab_Domain.IRepository;
using EduLab_Infrastructure.DB;
using EduLab_Infrastructure.Persistence.Repositories;
using EduLab.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace EduLab.Tests.Security;

public class PaymentAndFinancialIntegrityTests
{
    private const string TestJwtKey = "Phase3IntegrationTestJwtKey_AtLeast32Bytes!";
    private const string TestIssuer = "https://edulabapi.runasp.net";
    private const string TestAudience = "https://edulabapi.runasp.net";
    private const string TestWebhookSecret = "whsec_test_phase3_webhook_secret_32bytes!";

    private static string MintJwt(string userId, IEnumerable<string>? roles = null, IEnumerable<Claim>? extraClaims = null)
    {
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtKey)), SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId),
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, $"User-{userId}")
        };
        if (roles != null)
        {
            foreach (var r in roles)
                claims.Add(new Claim(ClaimTypes.Role, r));
        }
        if (extraClaims != null)
            claims.AddRange(extraClaims);

        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-5),
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static WebApplicationFactory<Program> CreateApiFactory(string? dbName = null)
    {
        var inMemDb = dbName ?? $"EduLab_Phase3_{Guid.NewGuid():N}";
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
                builder.UseEnvironment("Testing");
                builder.UseSetting("Jwt:Key", TestJwtKey);
                builder.UseSetting("Jwt:Issuer", TestIssuer);
                builder.UseSetting("Jwt:Audience", TestAudience);
                builder.UseSetting("Stripe:SecretKey", "sk_test_phase3_dummy_key_for_local_tests");
                builder.UseSetting("Stripe:WebhookSecret", TestWebhookSecret);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Jwt:Key"] = TestJwtKey,
                        ["Jwt:Issuer"] = TestIssuer,
                        ["Jwt:Audience"] = TestAudience,
                        ["Stripe:SecretKey"] = "sk_test_phase3_dummy_key_for_local_tests",
                        ["Stripe:WebhookSecret"] = TestWebhookSecret,
                        ["ConnectionStrings:DefaultConnectionString"] = "Server=(localdb)\\mssqllocaldb;Database=EduLab_Test_Dummy;Trusted_Connection=True;"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<ApplicationDbContext>>();
                    services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(inMemDb));
                });
            });
    }

    private static string SignStripeWebhook(string payload, string secret)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var signedPayload = $"{timestamp}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signedPayload));
        var sig = Convert.ToHexString(hash).ToLowerInvariant();
        return $"t={timestamp},v1={sig}";
    }

    [Fact]
    public async Task CheckoutAndEnrollment_EnforcesAuthoritativePricing_AndBlocksBypass()
    {
        await using var factory = CreateApiFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Users.AddRange(
                new ApplicationUser { Id = "learner-a", UserName = "a@t.com", Email = "a@t.com", FullName = "Learner A" },
                new ApplicationUser { Id = "learner-b", UserName = "b@t.com", Email = "b@t.com", FullName = "Learner B" },
                new ApplicationUser { Id = "inst-1", UserName = "i@t.com", Email = "i@t.com", FullName = "Instructor" });
            db.Categories.Add(new Category { Category_Id = 1, Category_Name = "Dev" });
            db.Courses.AddRange(
                new Course
                {
                    Id = 10, Title = "Paid Course", ShortDescription = "S", Description = "D", Price = 120m,
                    Status = Coursestatus.Approved, CategoryId = 1, InstructorId = "inst-1",
                    ThumbnailUrl = "/t.jpg", Learnings = new List<string> { "L" }, Requirements = new List<string> { "R" },
                    Language = "English", Level = "Beginner", TargetAudience = "All"
                },
                new Course
                {
                    Id = 11, Title = "Free Course", ShortDescription = "S", Description = "D", Price = 0m,
                    Status = Coursestatus.Approved, CategoryId = 1, InstructorId = "inst-1",
                    ThumbnailUrl = "/t.jpg", Learnings = new List<string> { "L" }, Requirements = new List<string> { "R" },
                    Language = "English", Level = "Beginner", TargetAudience = "All"
                },
                new Course
                {
                    Id = 12, Title = "Draft Course", ShortDescription = "S", Description = "D", Price = 0m,
                    Status = Coursestatus.Pending, CategoryId = 1, InstructorId = "inst-1",
                    ThumbnailUrl = "/t.jpg", Learnings = new List<string> { "L" }, Requirements = new List<string> { "R" },
                    Language = "English", Level = "Beginner", TargetAudience = "All"
                });
            db.Coupons.Add(new Coupon
            {
                Id = 1, Code = "FULL100", DiscountType = DiscountType.Percentage, DiscountValue = 100m,
                IsActive = true, UsageLimit = 5, UsageLimitPerUser = 1
            });
            db.Carts.Add(new Cart
            {
                Id = 1, UserId = "learner-a", AppliedCouponId = 1,
                CartItems = new List<CartItem> { new() { Id = 1, CartId = 1, CourseId = 10 } }
            });
            db.CheckoutTransactions.Add(new CheckoutTransaction
            {
                Id = 99, ReferenceId = "chk_other_user", UserId = "learner-b",
                CourseIdsJson = "[10]", ItemsSnapshotJson = "[]", Subtotal = 120m,
                FinalAmount = 120m, Currency = "usd", StripePaymentIntentId = "pi_other_user", Status = "pending"
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();

        // Anonymous success URL rejected (401)
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/Payment/success?session_id=cs_fake")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("learner-a", new[] { SD.Student }));

        // Direct unpaid enrollment in paid course rejected (402 PaymentRequired)
        Assert.Equal(HttpStatusCode.PaymentRequired, (await client.PostAsync("/api/Enrollment/course/10", null)).StatusCode);

        // Direct enrollment in unapproved course rejected (409 Conflict)
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/Enrollment/course/12", null)).StatusCode);

        // Direct enrollment in free approved course succeeds (201 Created), duplicate rejected (409)
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/Enrollment/course/11", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/Enrollment/course/11", null)).StatusCode);

        // Manipulated CourseIds overriding cart rejected (400)
        var overrideResp = await client.PostAsync("/api/Payment/create-payment-intent",
            new StringContent("{\"amount\":0,\"currency\":\"usd\",\"courseIds\":[11]}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, overrideResp.StatusCode);

        // Unsupported currency rejected (400)
        var badCurrencyResp = await client.PostAsync("/api/Payment/create-payment-intent",
            new StringContent("{\"amount\":120,\"currency\":\"xyz\",\"courseIds\":[10]}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, badCurrencyResp.StatusCode);

        // Empty cart zero-payment bypass rejected for learner-b (400)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("learner-b", new[] { SD.Student }));
        var emptyCartResp = await client.PostAsync("/api/Payment/create-payment-intent",
            new StringContent("{\"amount\":0,\"currency\":\"usd\",\"courseIds\":[]}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, emptyCartResp.StatusCode);

        // Unapproved course checkout rejected (400)
        var draftCheckoutResp = await client.PostAsync("/api/Payment/create-payment-intent",
            new StringContent("{\"amount\":0,\"currency\":\"usd\",\"courseIds\":[12]}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, draftCheckoutResp.StatusCode);

        // Learner A cannot confirm Learner B's payment (403)
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MintJwt("learner-a", new[] { SD.Student }));
        var confirmOtherResp = await client.PostAsync("/api/Payment/confirm-payment",
            new StringContent("\"pi_other_user\"", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Forbidden, confirmOtherResp.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/Payment/checkout-status/chk_other_user")).StatusCode);

        // Legitimate 100%-discounted checkout with validated coupon succeeds & creates enrollment
        var fullCouponResp = await client.PostAsync("/api/Payment/create-payment-intent",
            new StringContent("{\"amount\":999,\"currency\":\"usd\",\"courseIds\":[10]}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, fullCouponResp.StatusCode);
        using var fullDoc = JsonDocument.Parse(await fullCouponResp.Content.ReadAsStringAsync());
        Assert.Equal(0m, fullDoc.RootElement.GetProperty("amount").GetDecimal());
        Assert.StartsWith("free_", fullDoc.RootElement.GetProperty("paymentIntentId").GetString());
    }

    [Fact]
    public async Task StripeWebhook_EnforcesSignatureIdempotencyAmountAndAtomicRollback_OnSqlServer()
    {
        var dbName = $"EduLab_Phase3_Webhook_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var setupDb = new ApplicationDbContext(opts);
        try
        {
            await setupDb.Database.MigrateAsync();
            setupDb.Users.AddRange(
                new ApplicationUser { Id = "u-wh", UserName = "wh@t.com", Email = "wh@t.com", FullName = "Webhook User" },
                new ApplicationUser { Id = "inst-wh", UserName = "iwh@t.com", Email = "iwh@t.com", FullName = "Inst" });
            setupDb.Categories.Add(new Category { Category_Name = "Dev" });
            await setupDb.SaveChangesAsync();
            var catId = await setupDb.Categories.Select(c => c.Category_Id).FirstAsync();

            var course = new Course
            {
                Title = "SQL Paid Course", ShortDescription = "S", Description = "D", Price = 80m,
                Status = Coursestatus.Approved, CategoryId = catId, InstructorId = "inst-wh",
                ThumbnailUrl = "/t.jpg", Learnings = new List<string> { "L" }, Requirements = new List<string> { "R" },
                Language = "English", Level = "Beginner", TargetAudience = "All"
            };
            setupDb.Courses.Add(course);
            await setupDb.SaveChangesAsync();

            var coupon = new Coupon
            {
                Code = "SAVE20", DiscountType = DiscountType.FixedAmount, DiscountValue = 20m,
                IsActive = true, UsageLimit = 5, UsageLimitPerUser = 2, TimesUsed = 1
            };
            setupDb.Coupons.Add(coupon);
            await setupDb.SaveChangesAsync();

            var snapshotJson = JsonSerializer.Serialize(new[]
            {
                new CheckoutItemSnapshot(course.Id, 80m, 20m, 60m)
            });
            var tx = new CheckoutTransaction
            {
                ReferenceId = "chk_wh_1",
                UserId = "u-wh",
                CourseIdsJson = JsonSerializer.Serialize(new[] { course.Id }),
                ItemsSnapshotJson = snapshotJson,
                Subtotal = 80m,
                DiscountAmount = 20m,
                FinalAmount = 60m,
                Currency = "usd",
                CouponId = coupon.Id,
                CouponReserved = true,
                StripePaymentIntentId = "pi_wh_1",
                Status = "pending"
            };
            setupDb.CheckoutTransactions.Add(tx);
            await setupDb.SaveChangesAsync();

            // 1. Test HTTP webhook endpoint rejects invalid signature
            await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseContentRoot(TestInfrastructure.ResolveApiContentRoot());
                b.UseEnvironment("Testing");
                b.UseSetting("Jwt:Key", TestJwtKey);
                b.UseSetting("Jwt:Issuer", TestIssuer);
                b.UseSetting("Jwt:Audience", TestAudience);
                b.UseSetting("Stripe:SecretKey", "sk_test_phase3_dummy_key_for_local_tests");
                b.UseSetting("Stripe:WebhookSecret", TestWebhookSecret);
                b.UseSetting("ConnectionStrings:DefaultConnectionString", connStr);
            });
            using var client = factory.CreateClient();
            var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
            {
                Content = new StringContent("{\"id\":\"evt_bad\"}", Encoding.UTF8, "application/json")
            };
            badReq.Headers.Add("Stripe-Signature", "t=123,v1=deadbeef");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(badReq)).StatusCode);

            // 2. Test amount mismatch throws and does NOT create enrollment
            var mismatchRepo = new CheckoutLedgerRepository(new ApplicationDbContext(opts));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                mismatchRepo.FinalizePaidCheckoutAtomicallyAsync(
                    tx.Id, "evt_mismatch", "payment_intent.succeeded", "pi_wh_1", null, "ch_1", 100, "usd"));
            Assert.Equal(0, await setupDb.Enrollments.CountAsync(e => e.UserId == "u-wh"));

            // Reset status to pending after mismatch check
            await setupDb.CheckoutTransactions.Where(c => c.Id == tx.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "pending"));

            // 3. Concurrent webhook finalization across 6 separate SQL Server LocalDB DbContexts
            var concurrentTasks = Enumerable.Range(0, 6).Select(async i =>
            {
                await using var db = new ApplicationDbContext(opts);
                var ledger = new CheckoutLedgerRepository(db);
                try
                {
                    return await ledger.FinalizePaidCheckoutAtomicallyAsync(
                        tx.Id, $"evt_concurrent_{i}", "payment_intent.succeeded", "pi_wh_1", null, "ch_1", 6000, "usd");
                }
                catch
                {
                    return false;
                }
            }).ToArray();
            var results = await Task.WhenAll(concurrentTasks);
            Assert.Contains(true, results);

            await using var verifyDb = new ApplicationDbContext(opts);
            Assert.Equal(1, await verifyDb.Payments.CountAsync(p => p.PaymentIntentId == "pi_wh_1"));
            Assert.Equal(1, await verifyDb.Enrollments.CountAsync(e => e.UserId == "u-wh" && e.CourseId == course.Id));
            Assert.Equal(1, await verifyDb.CouponUsages.CountAsync(cu => cu.PaymentIntentId == "pi_wh_1"));
            Assert.Equal("completed", (await verifyDb.CheckoutTransactions.FindAsync(tx.Id))!.Status);

            // 4. Out-of-order failure event cannot revert completed checkout
            verifyDb.ChangeTracker.Clear();
            var outOfOrderRepo = new CheckoutLedgerRepository(verifyDb);
            await outOfOrderRepo.ReleaseCheckoutReservationAsync(tx.Id, "failed", "evt_late_fail", "payment_intent.payment_failed");
            Assert.Equal("completed", (await verifyDb.CheckoutTransactions.AsNoTracking().FirstAsync(c => c.Id == tx.Id)).Status);

            // 5. Valid signed HTTP webhook event (duplicate for completed checkout) returns 200 OK idempotently
            var evtPayload = new Stripe.Event
            {
                Id = "evt_http_dup_1",
                Object = "event",
                ApiVersion = Stripe.StripeConfiguration.ApiVersion,
                Created = DateTime.UtcNow,
                Type = "payment_intent.succeeded",
                Data = new Stripe.EventData
                {
                    Object = new Stripe.PaymentIntent
                    {
                        Id = "pi_wh_1",
                        Object = "payment_intent",
                        Amount = 6000,
                        AmountReceived = 6000,
                        Currency = "usd",
                        Status = "succeeded",
                        Metadata = new Dictionary<string, string> { ["userId"] = "u-wh", ["checkoutRef"] = "chk_wh_1" }
                    }
                }
            }.ToJson();
            var okReq = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
            {
                Content = new StringContent(evtPayload, Encoding.UTF8, "application/json")
            };
            okReq.Headers.Add("Stripe-Signature", SignStripeWebhook(evtPayload, TestWebhookSecret));
            var okResp = await client.SendAsync(okReq);
            Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
        }
        finally
        {
            await setupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task CouponAndRefundConcurrency_AndCascadeProtection_WorkOnSqlServer()
    {
        var dbName = $"EduLab_Phase3_Conc_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var setupDb = new ApplicationDbContext(opts);
        try
        {
            await setupDb.Database.MigrateAsync();
            for (int i = 0; i < 8; i++)
                setupDb.Users.Add(new ApplicationUser { Id = $"u-c-{i}", UserName = $"uc{i}@t.com", Email = $"uc{i}@t.com", FullName = $"User {i}" });
            setupDb.Users.Add(new ApplicationUser { Id = "inst-c", UserName = "ic@t.com", Email = "ic@t.com", FullName = "Inst" });
            setupDb.Categories.Add(new Category { Category_Name = "Dev" });
            await setupDb.SaveChangesAsync();
            var catId = await setupDb.Categories.Select(c => c.Category_Id).FirstAsync();

            var course = new Course
            {
                Title = "Conc Course", ShortDescription = "S", Description = "D", Price = 50m,
                Status = Coursestatus.Approved, CategoryId = catId, InstructorId = "inst-c",
                ThumbnailUrl = "/t.jpg", Learnings = new List<string> { "L" }, Requirements = new List<string> { "R" },
                Language = "English", Level = "Beginner", TargetAudience = "All"
            };
            setupDb.Courses.Add(course);
            var coupon = new Coupon
            {
                Code = "CAP2", DiscountType = DiscountType.Percentage, DiscountValue = 50m,
                IsActive = true, UsageLimit = 2, UsageLimitPerUser = 1
            };
            setupDb.Coupons.Add(coupon);
            await setupDb.SaveChangesAsync();

            // 1. 8 concurrent coupon reservations against UsageLimit = 2 -> only 2 succeed
            var reserveTasks = Enumerable.Range(0, 8).Select(async i =>
            {
                await using var db = new ApplicationDbContext(opts);
                var ledger = new CheckoutLedgerRepository(db);
                var tx = new CheckoutTransaction
                {
                    ReferenceId = $"chk_cap_{i}", UserId = $"u-c-{i}", CourseIdsJson = $"[{course.Id}]",
                    ItemsSnapshotJson = "[]", Subtotal = 50m, DiscountAmount = 25m, FinalAmount = 25m,
                    Currency = "usd", CouponId = coupon.Id, Status = "pending"
                };
                try
                {
                    await ledger.CreateCheckoutWithOptionalCouponReservationAsync(tx, coupon.Id, 1);
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }).ToArray();

            var reserveResults = await Task.WhenAll(reserveTasks);
            Assert.Equal(2, reserveResults.Count(r => r));
            Assert.Equal(2, (await setupDb.Coupons.AsNoTracking().FirstAsync(c => c.Id == coupon.Id)).TimesUsed);

            // 2. Invalid percentage coupon (>100%) rejected by CouponService
            var couponSvc = new CouponService(
                new CouponRepository(setupDb, TestData.NullLogger<CouponRepository>()),
                new CartRepository(setupDb, TestData.NullLogger<CartRepository>()),
                TestInfrastructure.RealMapper(), TestData.NullLogger<CouponService>());
            await Assert.ThrowsAsync<InvalidOperationException>(() => couponSvc.CreateAsync(new CreateCouponDto
            {
                Code = "BAD150", DiscountType = DiscountType.Percentage, DiscountValue = 150m
            }));

            // 3. Concurrent refund processing lock + historical payment Restrict protection
            var payment = new Payment
            {
                UserId = "u-c-0", CourseId = course.Id, Amount = 50m, Currency = "usd",
                PaymentMethod = "stripe", Status = "completed", PaidAt = DateTime.UtcNow,
                StripeSessionId = "pi_ref_1", PaymentIntentId = "pi_ref_1"
            };
            setupDb.Payments.Add(payment);
            await setupDb.SaveChangesAsync();

            var refundReq = new RefundRequest
            {
                PaymentId = payment.Id, UserId = "u-c-0", Reason = "Test",
                RequestedAmount = 50m, Status = "pending"
            };
            setupDb.RefundRequests.Add(refundReq);
            await setupDb.SaveChangesAsync();

            var refundLockTasks = Enumerable.Range(0, 5).Select(async _ =>
            {
                await using var db = new ApplicationDbContext(opts);
                var ledger = new CheckoutLedgerRepository(db);
                return await ledger.TryTransitionRefundRequestToProcessingAsync(refundReq.Id);
            }).ToArray();
            var lockResults = await Task.WhenAll(refundLockTasks);
            Assert.Equal(1, lockResults.Count(r => r));

            // Deleting user or course with financial history fails due to Restrict FK (preserves historical payments)
            await using var delDb = new ApplicationDbContext(opts);
            var userToDel = await delDb.Users.FirstAsync(u => u.Id == "u-c-0");
            delDb.Users.Remove(userToDel);
            await Assert.ThrowsAsync<DbUpdateException>(() => delDb.SaveChangesAsync());
        }
        finally
        {
            await setupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task CheckoutIdempotency_LatePaidEnrollment_AndDbConstraints_HoldOnSqlServer()
    {
        var dbName = $"EduLab_Phase3_Final_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var setupDb = new ApplicationDbContext(opts);
        try
        {
            await setupDb.Database.MigrateAsync();

            var user = new ApplicationUser
            {
                Id = "u-fin-1", UserName = "ufin1@test.com", Email = "ufin1@test.com",
                FullName = "Fin User", Role = "Student"
            };
            setupDb.Users.Add(user);
            var cat = new Category { Category_Name = "Security" };
            setupDb.Categories.Add(cat);
            await setupDb.SaveChangesAsync();

            var course = new Course
            {
                Title = "Secure Payments", ShortDescription = "Short", Description = "Desc",
                Price = 100m, Discount = 0m, Level = "Intermediate", Language = "en",
                Status = Coursestatus.Approved, CategoryId = cat.Category_Id, InstructorId = "u-fin-1",
                Requirements = new List<string>(), Learnings = new List<string>(), TargetAudience = "All"
            };
            setupDb.Courses.Add(course);
            var coupon = new Coupon
            {
                Code = "FULLSLOT", DiscountType = DiscountType.Percentage, DiscountValue = 25m,
                UsageLimit = 1, TimesUsed = 1, UsageLimitPerUser = 1, IsActive = true
            };
            setupDb.Coupons.Add(coupon);
            await setupDb.SaveChangesAsync();

            var ledger = new CheckoutLedgerRepository(setupDb);

            // 1. Active pending checkout with Stripe ID is reused idempotently
            var activeTx = new CheckoutTransaction
            {
                ReferenceId = "chk_idem_1",
                UserId = "u-fin-1",
                CourseIdsJson = $"[{course.Id}]",
                ItemsSnapshotJson = JsonSerializer.Serialize(new[] { new CheckoutItemSnapshot(course.Id, 100m, 25m, 75m) }),
                Subtotal = 100m, DiscountAmount = 25m, FinalAmount = 75m, Currency = "usd",
                CouponId = coupon.Id, CouponReserved = false,
                StripeSessionId = "cs_test_active_1", Status = "pending",
                ExpiresAt = DateTime.UtcNow.AddHours(1)
            };
            setupDb.CheckoutTransactions.Add(activeTx);
            await setupDb.SaveChangesAsync();

            var found = await ledger.FindActivePendingCheckoutAsync(
                "u-fin-1", $"[{course.Id}]", coupon.Id, 75m, "usd");
            Assert.NotNull(found);
            Assert.Equal("chk_idem_1", found!.ReferenceId);

            // 2. Expired orphaned checkout (no Stripe IDs) is released by reconciliation
            var orphanTx = new CheckoutTransaction
            {
                ReferenceId = "chk_orphan_1",
                UserId = "u-fin-1",
                CourseIdsJson = $"[{course.Id}]",
                ItemsSnapshotJson = "[]",
                Subtotal = 100m, DiscountAmount = 25m, FinalAmount = 75m, Currency = "usd",
                CouponId = coupon.Id, CouponReserved = true,
                Status = "pending", ExpiresAt = DateTime.UtcNow.AddMinutes(-10)
            };
            setupDb.CheckoutTransactions.Add(orphanTx);
            await setupDb.SaveChangesAsync();

            var reconciled = await ledger.ReconcileExpiredPendingCheckoutsAsync();
            Assert.Equal(1, reconciled);
            var orphanReloaded = await setupDb.CheckoutTransactions.AsNoTracking().FirstAsync(c => c.Id == orphanTx.Id);
            Assert.Equal("expired", orphanReloaded.Status);
            Assert.False(orphanReloaded.CouponReserved);

            // 3. Late paid webhook STILL enrolls paid user even if coupon TimesUsed == UsageLimit and CouponReserved == false
            var finalized = await ledger.FinalizePaidCheckoutAtomicallyAsync(
                activeTx.Id, "evt_late_paid_1", "checkout.session.completed",
                "pi_late_paid_1", "cs_test_active_1", "ch_late_1", 7500, "usd");
            Assert.True(finalized);
            Assert.True(await setupDb.Enrollments.AnyAsync(e => e.UserId == "u-fin-1" && e.CourseId == course.Id));

            // 4. SQL Check Constraints reject RefundedAmount > Amount and Percentage > 100
            var paidPayment = await setupDb.Payments.FirstAsync(p => p.PaymentIntentId == "pi_late_paid_1");
            var tooBigRefund = new RefundRequest
            {
                PaymentId = paidPayment.Id, UserId = "u-fin-1", Reason = "Too big",
                RequestedAmount = 200m, Status = "processing"
            };
            setupDb.RefundRequests.Add(tooBigRefund);
            await setupDb.SaveChangesAsync();

            await using var constraintDb = new ApplicationDbContext(opts);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new CheckoutLedgerRepository(constraintDb).FinalizeRefundAtomicallyAsync(
                    tooBigRefund.Id, paidPayment.Id, "u-fin-1", course.Id, "admin-1", "re_1", 200m, "accepted", false));

            constraintDb.ChangeTracker.Clear();
            var trackedPayment = await constraintDb.Payments.FirstAsync(p => p.Id == paidPayment.Id);
            trackedPayment.RefundedAmount = 999m;
            await Assert.ThrowsAsync<DbUpdateException>(() => constraintDb.SaveChangesAsync());
            constraintDb.ChangeTracker.Clear();

            constraintDb.Coupons.Add(new Coupon
            {
                Code = "OVER100", DiscountType = DiscountType.Percentage, DiscountValue = 120m, IsActive = true
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => constraintDb.SaveChangesAsync());
        }
        finally
        {
            await setupDb.Database.EnsureDeletedAsync();
        }
    }

    [Fact]
    public async Task StripeWebhook_RejectsLiveModeEvents_InTestMode()
    {
        await using var factory = CreateApiFactory();
        using var client = factory.CreateClient();

        var liveEventPayload = new Stripe.Event
        {
            Id = "evt_live_reject_1",
            Object = "event",
            Livemode = true,
            ApiVersion = Stripe.StripeConfiguration.ApiVersion,
            Created = DateTime.UtcNow,
            Type = "payment_intent.succeeded",
            Data = new Stripe.EventData
            {
                Object = new Stripe.PaymentIntent
                {
                    Id = "pi_live_1",
                    Object = "payment_intent",
                    Amount = 5000,
                    AmountReceived = 5000,
                    Currency = "usd",
                    Status = "succeeded"
                }
            }
        }.ToJson();

        var req = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/stripe")
        {
            Content = new StringContent(liveEventPayload, Encoding.UTF8, "application/json")
        };
        req.Headers.Add("Stripe-Signature", SignStripeWebhook(liveEventPayload, TestWebhookSecret));

        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task PopulatedPhase2Database_UpgradesToPhase3_PreservingLegacyFinancialRecords()
    {
        var dbName = $"EduLab_Phase2_To_Phase3_{Guid.NewGuid():N}";
        var connStr = $"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=true";
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connStr).Options;

        await using var setupDb = new ApplicationDbContext(opts);
        try
        {
            var migrator = setupDb.Database.GetInfrastructure()
                .GetRequiredService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
            await migrator.MigrateAsync("20260927034409_Add_Coupons_Table");

            // Seed representative Phase 2 records using raw SQL before Phase 3 columns exist
            await setupDb.Database.ExecuteSqlRawAsync(@"
                INSERT INTO AspNetUsers (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount, FullName, IsBanned, CreatedAt)
                VALUES ('legacy-u1', 'legacy@test.com', 'LEGACY@TEST.COM', 'legacy@test.com', 'LEGACY@TEST.COM', 1, 0, 0, 0, 0, 'Legacy User', 0, GETUTCDATE());
                INSERT INTO Categories (Category_Name, CreatedAt) VALUES ('Legacy Category', GETUTCDATE());
                DECLARE @catId INT = SCOPE_IDENTITY();
                INSERT INTO Courses (Title, ShortDescription, Description, Price, Discount, Level, Language, Status, CategoryId, InstructorId, Requirements, Learnings, TargetAudience, CreatedAt)
                VALUES ('Legacy Course', 'Short', 'Desc', 99.50, 0, 'Beginner', 'en', 1, @catId, 'legacy-u1', '[]', '[]', 'All', GETUTCDATE());
                DECLARE @courseId INT = SCOPE_IDENTITY();
                INSERT INTO Enrollments (UserId, CourseId, EnrolledAt) VALUES ('legacy-u1', @courseId, GETUTCDATE());
                INSERT INTO Coupons (Code, DiscountType, DiscountValue, TimesUsed, IsActive, CreatedAt)
                VALUES ('LEGACY20', 1, 20.00, 1, 1, GETUTCDATE());
                INSERT INTO Payments (UserId, CourseId, Amount, PaymentMethod, Status, PaidAt, CreatedAt, StripeSessionId)
                VALUES ('legacy-u1', @courseId, 99.50, 'stripe', 'completed', GETUTCDATE(), GETUTCDATE(), 'cs_legacy_123');
                DECLARE @payId INT = SCOPE_IDENTITY();
                INSERT INTO RefundRequests (PaymentId, UserId, Reason, Status, CreatedAt)
                VALUES (@payId, 'legacy-u1', 'Legacy refund', 'pending', GETUTCDATE());
            ");

            // Upgrade populated Phase 2 DB through all Phase 3 migrations
            await migrator.MigrateAsync();

            await using var verifyDb = new ApplicationDbContext(opts);
            var legacyPayment = await verifyDb.Payments.AsNoTracking().SingleAsync(p => p.UserId == "legacy-u1");
            Assert.Equal(99.50m, legacyPayment.Amount);
            Assert.Equal(0m, legacyPayment.RefundedAmount);
            Assert.Equal("cs_legacy_123", legacyPayment.StripeSessionId);
            Assert.Null(legacyPayment.PaymentIntentId);
            Assert.Null(legacyPayment.CheckoutTransactionId);

            var legacyRefund = await verifyDb.RefundRequests.AsNoTracking().SingleAsync(r => r.PaymentId == legacyPayment.Id);
            Assert.Equal("pending", legacyRefund.Status);

            var legacyCoupon = await verifyDb.Coupons.AsNoTracking().SingleAsync(c => c.Code == "LEGACY20");
            Assert.Equal(20.00m, legacyCoupon.DiscountValue);
        }
        finally
        {
            await setupDb.Database.EnsureDeletedAsync();
        }
    }
}
