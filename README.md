# EducationLab

![EducationLab Banner](Documentation/assets/edulab_readme_banner.png)

**EducationLab** is an educational e-learning platform monorepo built as a full-stack software engineering portfolio project. It combines an **ASP.NET Core (.NET 10 LTS) REST API**, an **ASP.NET Core MVC Web Portal**, a **Flutter Mobile Application**, and **Shared HTTP Contracts** backed by **SQL Server & Entity Framework Core**.

> **Scope Notice:** EducationLab is a non-commercial educational portfolio project. Payment workflows use **Stripe Test Mode** exclusively.

---

## Core Features

- **Role-Based Platform:** Learner, Instructor, and Admin portals with granular authorization policies.
- **Course Catalog & Learning Player:** Multi-section curriculum, protected video range streaming, downloadable lecture resources, completion progress tracking, active-lecture resume, ratings, and PDF/PNG certificate generation.
- **Cart, Wishlist & Checkout:** Server-authoritative pricing, coupon validation and capacity reservation, Stripe Test Mode checkout, webhook reconciliation, and refund request workflows.
- **Instructor & Admin Operations:** Course submission/approval queues, instructor applications, revenue dashboards, user/role management, content moderation reports, and real-time SignalR support chat.
- **Localization & Accessibility:** 20 supported languages (`ar`, `en`, and 18 additional locales), full RTL/LTR support, and light/dark themes.

---

## Technology Stack

- **Backend API:** ASP.NET Core Web API (`.NET 10 LTS`), Entity Framework Core `10.0.15`, ASP.NET Core Identity, JWT Bearer + Refresh Token rotation, SignalR, AutoMapper, Stripe.NET (Test Mode), Firebase Admin SDK, QuestPDF / SkiaSharp.
- **Web Portal:** ASP.NET Core MVC (`.NET 10 LTS`), Razor Views, Tailwind CSS, modular JavaScript, Cookie + JWT authentication, Data Protection.
- **Mobile App:** Flutter (`Dart 3`), `Provider` state management, `GetIt` service locator, `Dio` / HTTP client, `flutter_secure_storage`, `video_player` / `chewie`, `intl` (`20` ARB localizations).
- **Database:** SQL Server / LocalDB (`55` EF Core migrations).

---

## Monorepo Structure

```text
EducationLab/
├── apps/
│   ├── api/
│   │   ├── EduLab_API/              # REST API controllers, middleware, hubs, Program.cs
│   │   ├── EduLab_Application/      # Application services, DTOs, validators, interfaces
│   │   ├── EduLab_Domain/           # Domain entities, enums, repository interfaces
│   │   ├── EduLab_Infrastructure/   # EF Core DbContext, migrations, repositories, gateways
│   │   ├── EduLab_Seeder/           # Standalone data seeding utility
│   │   └── EduLab.Tests/            # xUnit unit, architecture, contract, security & LocalDB tests
│   ├── web/
│   │   └── EduLab_MVC/              # ASP.NET Core MVC portal (Learner, Instructor, Admin areas)
│   ├── mobile/                      # Flutter Android/iOS client + widget/unit tests
│   └── shared/
│       └── EduLab_Contracts/        # Shared HTTP request/response contracts (API <-> MVC)
├── Documentation/
│   ├── Guides/                      # Setup, security/payments, and CI/CD guides
│   ├── Modules/                     # Controller and module reference docs
│   ├── Architecture/                # Evaluation rubrics
│   └── Archive/                     # Historical engineering checkpoints & inventories
├── .github/workflows/               # .NET CI, Flutter CI, and MonsterASP deployment workflows
├── .env.example                     # Environment variable template (placeholders only)
├── global.json                      # Pins .NET SDK 10.0.404
└── EduLab Project.sln               # Full .NET solution
```

---

## Quick Start

### 1. Prerequisites

- [.NET 10 SDK (`10.0.404`)](global.json) & EF Core CLI (`10.0.15`)
- SQL Server or SQL Server LocalDB (`(localdb)\mssqllocaldb`)
- Flutter SDK (`3.x`) & Android SDK (`36.1` + OpenJDK 21 for Android builds)
- Node.js (`18+` for JS syntax checks)

### 2. Configure Environment

Copy `.env.example` or `appsettings.Example.json` templates and populate local development secrets using `dotnet user-secrets` (never commit real secrets). See [Setup & Configuration Guide](Documentation/Guides/SETUP_AND_CONFIGURATION.md) for all required keys.

### 3. Run Database, API & MVC

```powershell
dotnet restore "EduLab Project.sln"
dotnet build "EduLab Project.sln" --no-incremental --no-restore

dotnet ef database update --project apps/api/EduLab_Infrastructure/EduLab_Infrastructure.csproj --startup-project apps/api/EduLab_API/EduLab_API.csproj

dotnet run --project apps/api/EduLab_API/EduLab_API.csproj
dotnet run --project apps/web/EduLab_MVC/EduLab_MVC.csproj
```

### 4. Run Tests & Builds

```powershell
# .NET full test suite (includes LocalDB concurrency & API HTTP integration tests)
dotnet test "EduLab Project.sln" --no-build

# Flutter static analysis, tests, and Android APK build
cd apps/mobile
flutter pub get
flutter analyze --no-pub
flutter test --no-pub -j 2
flutter build apk --debug
```

---

## Documentation

- [Setup & Configuration Guide](Documentation/Guides/SETUP_AND_CONFIGURATION.md)
- [Security, Payments & Database Operations](Documentation/Guides/SECURITY_AND_PAYMENTS.md)
- [CI/CD & MonsterASP Deployment Guide](Documentation/Guides/CICD_AND_DEPLOYMENT.md)
- [Module Documentation Index](Documentation/Modules/README.md)
- [Historical Engineering Archive](Documentation/Archive/)
