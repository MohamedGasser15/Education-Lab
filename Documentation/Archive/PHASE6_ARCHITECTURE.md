# EducationLab — Phase 6 Architecture & Dependency Boundaries

## 1. Layer Responsibilities & Dependency Direction

```text
  EduLab_MVC (Razor + HTTP Client) ──▶ EduLab_Contracts (Shared HTTP DTOs)
                                              ▲
  EduLab_API (Composition Root) ──────┬───────┼───────┐
                                      │       │       │
                                      ▼       │       ▼
                          EduLab_Application ─┘   EduLab_Infrastructure
                                  │                   │
                                  ▼                   │
                            EduLab_Domain ◀───────────┘
```

- **`EduLab_Contracts`** (`apps/shared/EduLab_Contracts`): Framework-independent JSON HTTP request/response DTOs shared between `EduLab_API`, `EduLab_Application`, and `EduLab_MVC`. Zero dependencies on Domain, Application, Infrastructure, EF Core, or ASP.NET Core.
- **`EduLab_Domain`** (`apps/api/EduLab_Domain`): Entities, enums, and repository interfaces. Depends on **zero** other EducationLab projects and **zero** EF Core, Stripe, MailKit, AutoMapper, SkiaSharp, or ASP.NET Core HTTP packages.
  - *Documented Compromise:* `EduLab_Domain` retains `Microsoft.Extensions.Identity.Stores` (`10.0.15`) solely so `ApplicationUser` and `ApplicationRole` inherit `IdentityUser` / `IdentityRole`, preserving `AspNetUsers`/`AspNetRoles` schemas and ASP.NET Core Identity compatibility without breaking existing data.
- **`EduLab_Application`** (`apps/api/EduLab_Application`): Business use-case services, domain/service abstractions (`IPaymentGateway`, `ICertificateRenderer`, `IEmailSender`, `IFileStorageService`, `IVideoDurationService`, `IIpService`, `ILinkBuilderService`, `ICurrentUserService`, `IPushNotificationService`, `IOtpSecurityStore`), and `EduLab_Contracts` / Application DTOs. Depends only on `EduLab_Domain` and `EduLab_Contracts` (zero references to `EduLab_Infrastructure`, `EduLab_API`, `EduLab_MVC`, `Stripe.net`, `SkiaSharp`, `HarfBuzzSharp`, `MailKit`, `FirebaseAdmin`, `FFMpegCore`, or `QRCoder`).
- **`EduLab_Infrastructure`** (`apps/api/EduLab_Infrastructure`): EF Core `ApplicationDbContext`, SQL Server repositories, `DbInitializer`, Identity persistence, `StripePaymentGateway`, `SkiaCertificateRenderer`, `CertificateTypefaceProvider`, `EmailSender`, `FileStorageService`, `VideoDurationService`, `IpService`, `LinkBuilderService`, `CurrentUserService`, and `PushNotificationService`.
- **`EduLab_API`** (`apps/api/EduLab_API`): Backend composition root (`Program.cs` calls `AddInfrastructureServices`, `AddApplicationServices`, `AddMemoryCache(SizeLimit = 4096)`, `AddHttpClient`), REST controllers, `SupportHub`, and `MappingConfig`.
- **`EduLab_MVC`** (`apps/web/EduLab_MVC`): Presentation composition root consuming `EduLab_API` over HTTP (`IHttpClientFactory`) and sharing contracts via `EduLab_Contracts` (no direct references to `EduLab_Domain`, `EduLab_Infrastructure`, EF Core, or MailKit).

## 2. Transaction & Security State Boundaries
- Financial checkout, coupon reservations, webhook idempotency (`IsStripeEventProcessedAsync`), and atomic refunds are owned by `ICheckoutLedgerRepository` in `EduLab_Infrastructure` using explicit SQL Server transactions inside EF Core execution strategies.
- `IOtpSecurityStore` (`OtpSecurityStore`, registered as a Singleton) isolates OTP HMAC codes, attempt counters, resend cooldowns, and verification flags from the shared `IMemoryCache` (`SizeLimit = 4096`), ensuring cache pressure cannot reset security limits.

## 3. Adding a New Feature Without Violating Boundaries
1. Add entities/repository interfaces to `EduLab_Domain`.
2. Add shared HTTP DTOs (if consumed by both API and MVC) to `EduLab_Contracts`, or internal use-case DTOs to `EduLab_Application`.
3. Define any new external-provider abstraction in `EduLab_Application/ServiceInterfaces/` using pure POCO models.
4. Implement repositories and external adapters in `EduLab_Infrastructure` and register them in `InfrastructureContainer.cs`.
5. Run `CleanArchitectureBoundaryTests` in `EduLab.Tests` to verify zero boundary regressions.
