# Jadwalak B4 Runbook — الحضور والتغطية الفعلية والتعليمات

> **Scope:** Local development & verification runbook for **B1 + B2 + B3 + B4** (70 OpenAPI operations under `/v1`, PostgreSQL 19.0, ASP.NET Core `.NET 10 LTS`, Flutter Web).  
> **Non-goals:** No B5 features (Excel import/export, external push/SMS), no production deployment, no external Git push.

---

## 1. Local Architecture & Ports

| Service | Port / URL | Purpose |
| :--- | :--- | :--- |
| PostgreSQL 19.0 | `127.0.0.1:5432` | Isolated `jadwalak_dev` (persistent) & `jadwalak_test` (ephemeral tests only) |
| ASP.NET Core API (`.NET 10 LTS`) | `http://127.0.0.1:5055` | 70 `/v1` operations + `/openapi/v1.json` (Development mode) |
| Flutter Web Build (`build/web`) | `http://127.0.0.1:8095` | Served via local Node static server (`Cache-Control: no-store`) |
| Dev OTP Mailbox Viewer | `http://127.0.0.1:5056` | Local-only development OTP inspection (never exposed in Production) |

---

## 2. Database Migrations (Additive & Non-Destructive)

Migration `0004_b4_attendance_announcements_schema` is strictly additive and preserves all B1/B2/B3 tables and data:

- `attendance_record` (current status per `employee_interval`: `unrecorded`, `present`, `absent`, `sick`, with `effective_at`, `private_note`, optimistic `version`)
- `attendance_event` (immutable append-only history & linked corrections via `is_correction`, `corrects_event_id`, `reason`)
- `deficit_incident` (operational coverage gaps with partial unique index `uq_deficit_incident_active_source` on active `open`/`awaiting_replacement` incidents)
- `incident_event` (audit trail of incident opening, replacement assignment, arrival confirmation, and escalation)
- `announcement` (immutable posts with `audience_type`, `audience_filter_json`, SHA-256 `audience_hash`, `parent_announcement_id` for linked corrections, `is_pinned`, `archived_at`)
- `announcement_recipient` (frozen recipient snapshot at publish time with composite PK `(announcement_id, recipient_account_id)` and unique `first_read_at`)
- `notification` extended with nullable `incident_id` and `announcement_id`

### Apply Migration to `jadwalak_dev`
```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet run --project src\Jadwalak.Api -- --migrate
```
> **Rule:** Never run `--seed` repeatedly on `jadwalak_dev` after initial setup, and never reset `jadwalak_dev`.

---

## 3. Start / Stop Commands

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

### Stop Local Services
- Press `Ctrl+C` in the running terminal windows, or stop the specific `dotnet`, `node`, and `postgres` processes cleanly.

---

## 4. Build & Test Commands

### Backend Build & Full PostgreSQL Test Suite (B1 + B2 + B3 + B4)
```powershell
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak\backend
dotnet build Jadwalak.sln
dotnet test Jadwalak.sln
```

### Flutter Static Analysis, Widget/Unit Tests & Standard Web Build
```powershell
$env:PATH = "C:\dev\flutter\bin;$env:PATH"
cd C:\Users\saadf\.gemini\antigravity\scratch\jadwalak
flutter analyze
flutter test
flutter build web
```

---

## 5. Development Test Accounts (`jadwalak_dev`)

| Role | Display Name | Phone (`E.164`) |
| :--- | :--- | :--- |
| Admin | مدير النظام | `+201012013059` |
| Supervisor | تامر سامي النجار | `+201012012425` |
| Employee A | أحمد محمود الشناوي | `+201012004500` |
| Employee B | محمد صلاح الدين علي | `+201012006085` |
| Employee C | كريم حسن عبد الرحمن | `+201012004817` |

> OTP codes are delivered only to the local dev mailbox (`http://127.0.0.1:5056`) in `Development` mode and are never logged or returned in API responses.
