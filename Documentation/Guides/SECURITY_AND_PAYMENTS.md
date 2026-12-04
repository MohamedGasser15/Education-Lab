# Security, Financial Integrity & Database Operations

## 1. Authentication & Authorization Controls

- **JWT & Refresh Tokens:** HS256-signed JWTs (`Jwt:Key` >= 32 bytes, strict issuer/audience/lifetime validation, `alg:none` rejected). Refresh tokens use rotation and replay protection.
- **Account Enforcement:** Banned and locked users are blocked on login, token refresh, and protected endpoints.
- **OTP Security:** Stored using keyed HMAC-SHA256 (`Otp:HmacKey`), bound by purpose, rate-limited on resend, bounded in capacity, and invalidated after max failed attempts or single-use consumption.
- **OAuth Transaction Binding:** External login flows bind callback verification with a cryptographic `edulab_ext_tx` `HttpOnly` cookie using constant-time comparison.
- **MVC Security:** `HttpOnly` auth cookies, `SameSiteMode.Lax` Session cookies, `[ValidateAntiForgeryToken]` CSRF enforcement on state-changing actions, `textContent`-based toast rendering (`site.js`), and `MaintenanceModeMiddleware` role/path enforcement.
- **Data Protection:** Persisted under `App_Data/DataProtectionKeys` and excluded from Git (`.gitignore`) and Release publish outputs (`EduLab_MVC.csproj`).

## 2. Payment & Financial Integrity (Stripe Test Mode)

- **Authoritative Server Pricing:** Totals, coupon discounts, and instructor splits are computed server-side from database records inside atomic transactions.
- **Signed Webhooks:** Stripe webhooks are verified via `Stripe:WebhookSecret` before state transitions.
- **Concurrency & Idempotency:** SQL Server unique filtered indexes and check constraints (`CK_Payments_RefundedAmount_Lte_Amount`, `CK_Coupons_Percentage_Range`, `IX_RefundRequests_PaymentId`) protect against double checkouts, over-refunds, and duplicate refund processing.
- **Enrollment Ownership:** Streaming videos, lecture resource downloads, certificates, and `SaveCurrentLecture` verify active enrollment and resource ownership.

## 3. Database & Migration Policy

- **Migrations:** All 55 historical EF Core migrations in `apps/api/EduLab_Infrastructure/Migrations` are preserved intact.
- **Production Safety Gate:** `EduLab_API/Program.cs` and `DbInitializer.InitializeAsync` only auto-apply migrations or seed demo accounts when `ASPNETCORE_ENVIRONMENT=Development` or explicitly enabled via `Database:ApplyMigrationsOnStartup` / `Database:SeedDemoData`. Production deployments must use an explicit migration approval gate rather than automatic startup migrations.

## 4. Manual Credential Rotation Notes

Before deploying to any shared or hosted environment, rotate:
1. `Jwt:Key` and `Otp:HmacKey`
2. SQL Server credentials in `ConnectionStrings:DefaultConnectionString`
3. `Stripe:SecretKey` and `Stripe:WebhookSecret` (keep Test Mode keys in non-commercial portfolio environments)
4. `EmailSettings:Password`, OAuth client secrets, and MonsterASP Web Deploy credentials
5. Remove any locally cached Firebase service-account JSON from developer machines if compromised.
