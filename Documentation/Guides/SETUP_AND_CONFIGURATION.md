# Setup and Configuration Guide

## 1. Prerequisites

| Tool | Required Version | Notes |
|---|---|---|
| **.NET SDK** | `10.0.404` (`.NET 10 LTS`) | Pinned in [global.json](../../global.json) (`rollForward: latestFeature`) |
| **EF Core Tools** | `10.0.15` | `dotnet tool install --global dotnet-ef --version 10.0.15` |
| **SQL Server / LocalDB** | SQL Server 2019+ or `(localdb)\mssqllocaldb` | Used for local API runtime and SQL integration tests |
| **Flutter SDK** | Stable (`3.x` / Dart `3.x`) | Tested with `flutter analyze --no-pub` and `flutter test --no-pub` |
| **Android SDK & JDK** | Android SDK (`android-36.1`, Build-Tools `36.1.0`), OpenJDK 21 | Required for Android APK/AAB builds (`ANDROID_HOME`, `JAVA_HOME`) |
| **Node.js** | `18+` | Used for MVC JavaScript syntax validation (`node --check`) |

## 2. Configuration Keys & Secret Management

Never commit real credentials. Use [`.env.example`](../../.env.example), [`apps/api/EduLab_API/appsettings.Example.json`](../../apps/api/EduLab_API/appsettings.Example.json), and [`apps/web/EduLab_MVC/appsettings.Example.json`](../../apps/web/EduLab_MVC/appsettings.Example.json) as templates.

| Key | Component | Description |
|---|---|---|
| `ConnectionStrings:DefaultConnectionString` | API | SQL Server / LocalDB connection string |
| `Jwt:Key`, `Jwt:Issuer`, `Jwt:Audience` | API & MVC | Shared HMAC-SHA256 signing key (>= 32 bytes) and token issuer/audience |
| `Otp:HmacKey` | API | Dedicated >= 32-byte key for HMAC-SHA256 OTP hashing |
| `GoogleSMTP:*` | API | SMTP host, port, credentials, and SSL flag (`Host`, `Port`, `Username`, `Password`, `EnableSsl`) |
| `Authentication:Google:*`, `Facebook:*`, `Microsoft:*` | API | Optional OAuth 2.0 client IDs and secrets |
| `Stripe:SecretKey`, `PublishKey`, `WebhookSecret` | API | **Stripe Test Mode** keys (`sk_test_...`, `pk_test_...`, `whsec_...`) |
| `Firebase:CredentialPath`, `Firebase:CredentialJson` | API | Filesystem path or JSON payload for Firebase Admin SDK (kept outside Git and publish outputs) |
| `ApiBaseUrl` | MVC | API base URL **including trailing `/api/`** (e.g. `https://localhost:7001/api/`) |
| `AllowedOrigins` | API | CORS origins allowed for browser/MVC clients |
| `TrustedProxies` | API | Reverse-proxy IP allowlist for forwarded headers / geolocation |
| `DataProtection:KeysPath` | MVC | Persistent key ring path (`App_Data/DataProtectionKeys`, excluded from Git & publish) |
| `Storage:RootPath` | API | Uploaded media root (`wwwroot`, ignored in Git) |
| `ApiConstants.baseUrl` | Flutter | Configured in `apps/mobile/lib/core/constants/api_constants.dart` |
| `Database:ApplyMigrationsOnStartup`, `Database:SeedDemoData` | API | Auto-enabled in `Development`; **must stay `false` in Production** |

### Configuration Precedence & Environment Setup

ASP.NET Core loads configuration in standard precedence order (later sources override earlier ones):

1. `appsettings.json` (Git-tracked, **placeholders only** in `EduLab_API`, `EduLab_MVC`, and `EduLab_Seeder`).
2. `appsettings.{Environment}.json` (`appsettings.Development.json` locally; Git-ignored `appsettings.Production.json` on the host/local production overrides).
3. `.NET User Secrets` (automatically loaded when `ASPNETCORE_ENVIRONMENT=Development`).
4. Environment variables (e.g. `ConnectionStrings__DefaultConnectionString`, `Jwt__Key`, `ApiBaseUrl`, `Stripe__SecretKey`).
5. Command-line arguments.

- **Local Development:** Set real values via `dotnet user-secrets` or environment variables; never replace placeholders in tracked `appsettings.json` files.
- **Production (MonsterASP) & Manual Visual Studio Publishing:** Keep server-side `appsettings.Production.json` and `firebase-key.json` outside Git (ignored via `.gitignore`). Existing `.pubxml` / `.pubxml.user` profiles are also Git-ignored and use `SkipExtraFilesOnServer=true` so manual Web Deploy publishing from Visual Studio preserves server-side `appsettings.Production.json`, uploaded media, and `App_Data` Data Protection keys.

### Using .NET User Secrets (Recommended Locally)

```powershell
dotnet user-secrets init --project apps/api/EduLab_API/EduLab_API.csproj
dotnet user-secrets set "Jwt:Key" "YOUR_32_BYTE_SECRET" --project apps/api/EduLab_API/EduLab_API.csproj
dotnet user-secrets set "Otp:HmacKey" "YOUR_32_BYTE_HMAC_KEY" --project apps/api/EduLab_API/EduLab_API.csproj
dotnet user-secrets set "Stripe:SecretKey" "sk_test_..." --project apps/api/EduLab_API/EduLab_API.csproj
```

## 3. Local Run Commands

### Backend API & MVC Portal

```powershell
# Restore & build full solution
dotnet restore "EduLab Project.sln"
dotnet build "EduLab Project.sln" --no-incremental --no-restore

# Apply EF Core migrations to local database
dotnet ef database update --project apps/api/EduLab_Infrastructure/EduLab_Infrastructure.csproj --startup-project apps/api/EduLab_API/EduLab_API.csproj

# Run API and MVC
dotnet run --project apps/api/EduLab_API/EduLab_API.csproj
dotnet run --project apps/web/EduLab_MVC/EduLab_MVC.csproj
```

### Flutter Mobile Application

```powershell
cd apps/mobile
flutter pub get
flutter analyze --no-pub
flutter test --no-pub -j 2
flutter build apk --debug
```

> **Windows Cross-Drive Note:** `apps/mobile/android/gradle.properties` sets `kotlin.incremental=false` to avoid Kotlin incremental-compile cross-drive cache errors when `Pub` cache is on `C:` and the repo is on `D:`. Release builds without `android/key.properties` produce an **unsigned** APK and never fall back to debug signing.
