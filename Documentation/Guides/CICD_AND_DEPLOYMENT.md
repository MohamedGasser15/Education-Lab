# CI/CD and MonsterASP Deployment Guide

## 1. Development-to-Production Workflow

1. All feature and fix work is integrated into `development`.
2. Merging `development` -> `main` happens via Pull Request with required CI checks (`Build, Test & Package (.NET 10)` and `Analyze, Test & Build APK (Flutter)`).
3. Direct pushes to `main`, force pushes, and branch deletion are blocked by branch protection.
4. Once both `.NET CI` and `Flutter CI` pass on the exact `main` HEAD commit, `Deploy to MonsterASP` (`.github/workflows/deploy-monsterasp.yml`) evaluates the dual-CI gate, packages sanitized Release artifacts, and waits at the single `production` environment approval gate (when configured/supported).

---

## 2. GitHub Actions Workflows

| Workflow File | Name | Triggers | Required Check Name(s) |
|---|---|---|---|
| `.github/workflows/dotnet-ci.yml` | `.NET CI` | `push` / `pull_request` on `development`, `main` | `Build, Test & Package (.NET 10)` |
| `.github/workflows/flutter-ci.yml` | `Flutter CI` | `push` / `pull_request` on `development`, `main` | `Analyze, Test & Build APK (Flutter)` |
| `.github/workflows/deploy-monsterasp.yml` | `Deploy to MonsterASP` | `workflow_run` (`.NET CI` & `Flutter CI` on `main`), guarded `workflow_dispatch` (`main` only) | — |

> **Path Filters:** Workflow-level `paths:` filters are intentionally omitted so both required checks always report on `main` pull requests and never hang in `Pending` state.

---

## 3. GitHub `production` Environment Secrets & Variables

Configure a GitHub **`production`** environment restricted to the `main` branch (`deployment_branch_policy`) with **Required Reviewers** enabled where supported by the repository plan.

### Secrets (`production` environment — names only)
- `MONSTERASP_API_PUBLISH_URL` — `https://site84118.siteasp.net:8172/msdeploy.axd?site=site84118`
- `MONSTERASP_API_USERNAME` — `site84118`
- `MONSTERASP_API_PASSWORD` — MonsterASP Web Deploy password for `site84118`
- `MONSTERASP_MVC_PUBLISH_URL` — `https://site81019.siteasp.net:8172/msdeploy.axd?site=site81019`
- `MONSTERASP_MVC_USERNAME` — `site81019`
- `MONSTERASP_MVC_PASSWORD` — MonsterASP Web Deploy password for `site81019`

### Variables (`production` environment)
- `PRODUCTION_APPLIED_MIGRATION` — Exact EF Core migration ID (`20261202222720_Phase5_PerformanceIndexes`, configured based on operator confirmation of manual `Update-Database`; `__EFMigrationsHistory` was not independently re-queried from local/CI).

---

## 4. Manual Database Migration Gate

- `deploy-monsterasp.yml` **never** runs `dotnet ef database update` automatically against production.
- `verify-and-package` generates an idempotent SQL script (`artifacts/edulab-migrations.sql`) and determines the latest local migration ID.
- `deploy-production` compares `vars.PRODUCTION_APPLIED_MIGRATION` against the expected latest migration ID and **blocks deployment** on mismatch.
- **Operator procedure when new migrations exist:**
  1. Take a full MonsterASP SQL Server backup.
  2. Query `SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId` (read-only) to verify current state.
  3. Download and review `edulab-migrations.sql` from the `edulab-release-bundle` artifact.
  4. Apply the SQL script manually to production and verify `SELECT COUNT(*) FROM __EFMigrationsHistory`.
  5. Update `PRODUCTION_APPLIED_MIGRATION` in the GitHub `production` environment variables, then re-run deployment.

---

## 5. Sequential API -> MVC Deployment & Server File Preservation

1. **API deploys first** to `site84118` (`https://edulabapi.runasp.net`) with `-enableRule:AppOffline`.
2. **API Health & Compatibility Check** verifies `GET https://edulabapi.runasp.net/health` (`200 OK`, `"status":"Healthy"`) and `GET https://edulabapi.runasp.net/api/Category` (`200 OK`) with bounded retries (6 attempts, 10s interval, 15s timeout).
   - If API health fails, **MVC deployment is blocked**.
3. **MVC deploys second** to `site81019` (`https://edulab.runasp.net/`) with `-enableRule:AppOffline`.
4. **MVC Smoke Check** verifies `GET https://edulab.runasp.net/` (`200 OK`).

### Preserved Server Files (MSDeploy `-skip` Rules)
- **API (`site84118`):** `.*\\wwwroot\\(Images|Videos|Resources|cvs|uploads).*`, `.*\\App_Data.*`, `.*\\appsettings.*\.json$`, `.*\\firebase.*\.json$`
- **MVC (`site81019`):** `.*\\App_Data.*` (including `DataProtectionKeys`), `.*\\wwwroot\\uploads.*`, `.*\\appsettings.*\.json$`

---

## 6. Backup, Rollback & Troubleshooting

### Pre-Deployment Backup & MSDeploy Dry-Run (`-whatif`)
- Create a MonsterASP site + SQL Server backup in the MonsterASP control panel for both `site84118` (API) and `site81019` (MVC) before deploying breaking or schema-changing releases.
- Retain the previous verified `edulab-release-bundle` artifact from GitHub Actions.
- Run a read-only MSDeploy dry-run (`-whatif`) before the first live deployment to verify `-skip` rules preserve server files without unintended deletions:
  - API (`site84118`): `msdeploy.exe -verb:sync -source:dirPath="publish/api" -dest:dirPath="site84118",ComputerName="<MONSTERASP_API_PUBLISH_URL>",UserName="<MONSTERASP_API_USERNAME>",Password="<MONSTERASP_API_PASSWORD>",AuthType="Basic" -whatif -skip:objectName=dirPath,absolutePath=".*\\wwwroot\\(Images|Videos|Resources|cvs|uploads).*" -skip:objectName=dirPath,absolutePath=".*\\App_Data.*" -skip:objectName=filePath,absolutePath=".*\\appsettings.*\.json$" -skip:objectName=filePath,absolutePath=".*\\firebase.*\.json$"`
  - MVC (`site81019`): `msdeploy.exe -verb:sync -source:dirPath="publish/mvc" -dest:dirPath="site81019",ComputerName="<MONSTERASP_MVC_PUBLISH_URL>",UserName="<MONSTERASP_MVC_USERNAME>",Password="<MONSTERASP_MVC_PASSWORD>",AuthType="Basic" -whatif -skip:objectName=dirPath,absolutePath=".*\\App_Data.*" -skip:objectName=dirPath,absolutePath=".*\\wwwroot\\uploads.*" -skip:objectName=filePath,absolutePath=".*\\appsettings.*\.json$"`

### Rollback & Partial Failure Recovery
- **API fails:** MVC deployment is skipped automatically; restore `site84118` from MonsterASP backup or re-deploy the previous `edulab-release-bundle` API output.
- **API succeeds, MVC fails (partial deployment):** Re-deploy the previous verified MVC artifact to `site81019`, or roll back `site81019` and `site84118` together if API introduced a breaking contract change.
- **Database rollback:** Restore the pre-deployment MonsterASP SQL Server backup or execute a manually reviewed down-migration script.

### Common Troubleshooting
- **Pending required check on `main`:** Confirm neither `.NET CI` nor `Flutter CI` has `paths:` filters blocking execution.
- **Migration gate blocked:** Verify `__EFMigrationsHistory` in production and update `PRODUCTION_APPLIED_MIGRATION` only after confirming all migrations are applied.
- **Duplicate `workflow_run` skipped:** Expected behavior when `.NET CI` and `Flutter CI` finish at different times — the first completion waits cleanly, and the second triggers deployment (while any already-deployed SHA is skipped).
