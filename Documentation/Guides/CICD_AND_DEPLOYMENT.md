# CI/CD and MonsterASP Deployment Guide

## 1. GitHub Actions Workflows

| Workflow File | Name | Triggers | Jobs |
|---|---|---|---|
| `.github/workflows/dotnet-ci.yml` | `.NET CI` | `push` / `pull_request` on `development`, `main` (paths: `apps/api/**`, `apps/web/**`, `apps/shared/**`, `global.json`, `EduLab Project.sln`) | `build-and-test` (Windows runner with LocalDB: restore, Release build, NuGet vulnerability audit, full `.NET` tests + test results artifact, EF pending model check, sanitized API & MVC Release publish + secret scan) |
| `.github/workflows/flutter-ci.yml` | `Flutter CI` | `push` / `pull_request` on `development`, `main` (paths: `apps/mobile/**`) | `analyze-test-build` (Ubuntu runner: `flutter pub get`, `flutter analyze --no-pub`, `flutter test --no-pub`, `flutter build apk --debug`, unsigned `flutter build apk --release --no-codesign` verification) |
| `.github/workflows/deploy-monsterasp.yml` | `Deploy to MonsterASP` | `workflow_dispatch` (manual trigger with explicit target & migration confirmation input) | `package-release`, `verify-migrations` (explicit gate), `deploy-api`, `deploy-mvc` |

> **Local vs Remote Status:** Workflow YAML syntax and underlying build/test/publish/secret-scan commands have been validated locally; workflows have not yet executed on GitHub-hosted runners.

## 2. Required GitHub Secrets & Environments

Configure a GitHub **`production`** environment with **Required Reviewers** enabled for manual deployment approval.

| Secret Name | Scope | Purpose | Expected Format / Source |
|---|---|---|---|
| `MONSTERASP_API_PUBLISH_URL` | `production` env | MonsterASP Web Deploy endpoint for API (`site84118`) | `https://site84118.siteasp.net:8172/msdeploy.axd?site=site84118` (MonsterASP panel) |
| `MONSTERASP_API_USERNAME` | `production` env | Web Deploy username for API site | MonsterASP hosting panel |
| `MONSTERASP_API_PASSWORD` | `production` env | Web Deploy password for API site | MonsterASP hosting panel |
| `MONSTERASP_MVC_PUBLISH_URL` | `production` env | MonsterASP Web Deploy endpoint for MVC (`site81019`) | `https://site81019.siteasp.net:8172/msdeploy.axd?site=site81019` (MonsterASP panel) |
| `MONSTERASP_MVC_USERNAME` | `production` env | Web Deploy username for MVC site | MonsterASP hosting panel |
| `MONSTERASP_MVC_PASSWORD` | `production` env | Web Deploy password for MVC site | MonsterASP hosting panel |
| `PRODUCTION_SQL_CONNECTION_STRING` | `production` env | Optional, only needed if running an explicit migration step | `Server=...;Database=...;User Id=...;Password=...;` |

## 3. Recommended Branch Protection / Ruleset Configuration

On branches `development` and `main`:
- Require pull requests before merging.
- Require status checks to pass before merging:
  - `build-and-test` (from `.NET CI`)
  - `analyze-test-build` (from `Flutter CI`)
- Restrict who can push directly and block force-pushes.

## 4. MonsterASP Deployment Safety & Rollback

- **Preserved Server Content:** Web Deploy uses `-skip:objectName=dirPath,absolutePath=".*\\\\wwwroot\\\\(Images|Videos|Resources).*|.*\\\\App_Data.*"` (or `SkipExtraFilesOnServer=true`) so uploaded media, Data Protection keys, and server-side `appsettings.Production.json` are preserved.
- **Migration Gate:** `deploy-monsterasp.yml` requires `confirm_migrations: "APPLY_MIGRATIONS"` (or generates a SQL script artifact for manual DBA review by default) and never silently runs unreviewed migrations.
- **Rollback Procedure:** Re-run `Deploy to MonsterASP` from the previous known-good Git tag/commit, or restore the MonsterASP backup snapshot and run the down-migration script if schema changes were applied.
