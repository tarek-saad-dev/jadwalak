# Jadwalak B5 Runbook — Excel والتقارير والتنبيهات

> **Scope:** Local development & verification runbook for **B1 + B2 + B3 + B4 + B5** (81 OpenAPI operations under `/v1`, PostgreSQL 19.0, ASP.NET Core `.NET 10 LTS`, `DocumentFormat.OpenXml 3.5.1` MIT, Flutter 3.50.4 Web).  
> **Non-goals:** No production deployment, no real external SMS/Push delivery, no Android APK build, no external Git push.

---

## 1. Local Architecture & Services

| Service | Port / URL | Purpose |
| :--- | :--- | :--- |
| PostgreSQL 19.0 | `127.0.0.1:5432` | Isolated `jadwalak_dev` (persistent) & `jadwalak_test` (ephemeral integration tests) |
| ASP.NET Core API (`.NET 10 LTS`) | `http://127.0.0.1:5055` | 81 `/v1` operations + `/openapi/v1.json` (Development mode) |
| Flutter Web (`build/web`) | `http://127.0.0.1:8095` | Arabic RTL Web app (`Cache-Control: no-store`) |
| Dev OTP Mailbox Viewer | `http://127.0.0.1:5056` | Local-only dev OTP viewer (disabled outside Development/Testing) |

---

## 2. Library & Resource Decisions

- **XLSX Library (.NET 10):** `DocumentFormat.OpenXml 3.5.1` (MIT license, official Microsoft SDK). Chosen because it has zero native/GDI dependencies, parses strict XML only (never executes macros, external links, or formulas), supports 1900 & 1904 date systems, `<mergeCells>`, RTL `SheetView`, and explicit `InlineString` cells preventing formula injection.
- **Flutter Web File Picker / Download:** Uses `package:web` (`1.1.2`, official Dart team package already in `pubspec.lock`) via conditional import (`xlsx_web_helper.dart`) — zero heavy third-party plugins.
- **Import Safety Limits:** Max compressed upload `5 MB`, max uncompressed ZIP `25 MB` (ZIP-bomb guard), max `500` rows, max `15,000` cells; rejects `.bin`/`vbaProject`/`externalLinks`/cell formulas with HTTP `422`.
- **Temporary Retention:** Preview batches & exported XLSX blobs carry a 24-hour `expires_at` timestamp (metadata, audit, and reconciliation records are retained).

---

## 3. Migration `0005_b5_excel_reports_delivery_schema`

Strictly additive migration preserving all B1–B4 tables and data:
- `import_batch`, `import_row`, `employee_name_mapping` (B5A)
- `export_job` (B5B)
- Additive B5C columns on `outbox_event` (`recipient_account_id`, `channel`, `logical_slot`, `lease_owner`, `leased_until`, `max_attempts`, `provider_status`, `last_error`, `delivered_at`, unique dedup index `uq_outbox_dedup`) + `delivery_attempt_log`

```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet run --project src\Jadwalak.Api -- --migrate
```

---

## 4. Start / Stop & Test Commands

### Start PostgreSQL 19.0
```powershell
$pgBin = Join-Path $env:USERPROFILE 'scoop\apps\postgresql\current\bin'
$pgData = Join-Path $env:USERPROFILE 'scoop\apps\postgresql\current\data'
& (Join-Path $pgBin 'postgres.exe') -D $pgData
```

### Start `.NET 10 LTS` API (Development)
```powershell
$env:ASPNETCORE_ENVIRONMENT='Development'
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet run --project src\Jadwalak.Api --no-build --urls http://127.0.0.1:5055
```

### Start Flutter Web (`8095`) + Dev OTP Viewer (`5056`)
```powershell
node 'C:\Users\saadf\.gemini\antigravity\brain\cac1f73e-7917-4380-b868-3286fc79de54\scratch\serve_b1_web.js'
```

### Full Regression Test Commands (B1–B5)
```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln

$env:PATH = "C:\dev\flutter\bin;$env:PATH"
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web
```

---

## 5. Enabling Real External Notification Channels (Post-B5 Readiness)

External channels are currently hard-disabled (`DeliveryEngineService.ExternalChannelsEnabled = false`, adapter returns `EXTERNAL_CHANNEL_DISABLED`). To test on a real device after product approval (Decision `د٦`):
1. Implement `INotificationDeliveryAdapter` for the approved provider (FCM / WhatsApp Business / SMS).
2. Store provider credentials in environment secrets (never in Git or appsettings).
3. Flip the feature flag in staging and verify end-to-end delivery receipts independently.
