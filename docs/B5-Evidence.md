# Jadwalak B5 Implementation Evidence (B5A + B5B + B5C)

**Branch:** `feat/b5-excel-reports-delivery` (branched from B4 commit `c6fe4ea`)  
**Stack:** ASP.NET Core `.NET 10 LTS` + EF Core 10 + Npgsql + `DocumentFormat.OpenXml 3.5.1` (MIT) + PostgreSQL 19.0 + Flutter 3.50.4 (Web)  
**OpenAPI Contract (81 / 81 Exact Match):** [Jadwalak-B5.openapi.yaml](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/contracts/Jadwalak-B5.openapi.yaml)  
**Runbook:** [B5-Runbook.md](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/B5-Runbook.md)

---

## 1. OpenAPI & Full B1–B5 Regression Verification

| Check | Result |
| :--- | :--- |
| **Live OpenAPI vs YAML (`http://127.0.0.1:5055/openapi/v1.json`)** | **81 / 81 Exact Match** (`Missing: []`, `Extra: []` — preserves all 70 B1–B4 operations + 11 B5 operations) |
| **`dotnet build Jadwalak.sln` (`net10.0`)** | **0 Warning(s), 0 Error(s)** |
| **`dotnet test Jadwalak.sln` (real PostgreSQL 19.0 `jadwalak_test`)** | **26 / 26 Passed** (`Failed: 0, Skipped: 0, Duration: 44s` — 7 B1 + 8 B2 + 6 B3 + 2 B4 + 3 B5 suites) |
| **`flutter analyze`** | **No issues found! (3.2s)** |
| **`flutter test`** | **17 / 17 Passed** (11 scheduling/domain tests + 6 widget tests including new B5 Reports/Export/Outbox test) |
| **Standard `flutter build web` (no `--no-tree-shake-icons`)** | **Succeeded** (`build\web`, 98.7% MaterialIcons tree-shaking, Wasm dry run passed) |

---

## 2. Synthetic XLSX Sample Artifacts (`docs/evidence/b5-samples/`)

Since the user's real production workbook is not yet provided, deterministic synthetic 16-day (`2026-08-16` serial `46250` → `2026-08-31`), 29-employee, 5-location, 4-template `.xlsx` files were generated and verified:
- [jadwalak-synthetic-aug2026-clean.xlsx](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-samples/jadwalak-synthetic-aug2026-clean.xlsx) (`3,794` bytes)
- [jadwalak-synthetic-aug2026-defects.xlsx](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-samples/jadwalak-synthetic-aug2026-defects.xlsx) (`3,813` bytes — deliberate ambiguous name, `٥-١١` short time, and `بدل` review cell)
- [jadwalak-sample-export.xlsx](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-samples/jadwalak-sample-export.xlsx) (`3,503` bytes — real 3-sheet RTL export verified with 0 unexplained reconciliation diffs)

---

## 3. B5 24-Scenario Acceptance Matrix

| # | Scenario | Status | Verification Evidence |
| :--- | :--- | :--- | :--- |
| **01** | 16-day workbook (`2026-08-16` serial `46250` → `2026-08-31`, repeated Sundays) | **Passed** | `B5A_RealXlsxImport_Scenarios01To11_AndGenerateSampleWorkbooks` (`ExcelSerialToDate(46250, false) == 2026-08-16`) |
| **02** | Merged location cells, dashes (`-`), and summary rows (`إجمالي`) | **Passed** | `B5A_RealXlsxImport_...` (`SummaryRowsSkipped == 1`, zero fake workers) |
| **03** | Duplicate/ambiguous name, ambiguous time (`٥-١١`), and `بدل` block commit until resolved | **Passed** | `B5A_RealXlsxImport_...` (`422` blocked -> `PATCH /resolutions` -> `status=resolved`) |
| **04** | Custom time `(10:00-16:00)` and midnight-crossing `(22:00-04:00+1)` | **Passed** | `B5A_RealXlsxImport_...` (`IsCustom == true`, exact Cairo->UTC duration) |
| **05** | Unsupported file (`.csv`), formula workbook, or size/ZIP-bomb limit rejected | **Passed** | `B5A_RealXlsxImport_...` (`422 UNSUPPORTED_FILE_TYPE` / `UNSAFE_WORKBOOK`, zero writes) |
| **06** | Preview then Cancel (`POST /imports/{id}/cancel`) leaves DB unchanged | **Passed** | `B5A_RealXlsxImport_...` (`Assignments.Count == 0`) |
| **07** | Re-upload + concurrent commit race -> 1 committed batch, zero duplicates | **Passed** | `B5A_RealXlsxImport_...` (`1x 200 OK`, `1x 409 Conflict`) |
| **08** | Draft modified after preview -> `409 STALE_PERIOD_VERSION` | **Passed** | `B5A_RealXlsxImport_...` |
| **09** | Import over published/locked period (`409`) or out-of-scope location (`403`) rejected | **Passed** | `B5A_RealXlsxImport_...` |
| **10** | Forced mid-commit failure (`IB5FaultInjector`) rolls back completely, then retry succeeds | **Passed** | `B5A_RealXlsxImport_...` (`500` -> 0 partial rows -> retry succeeds) |
| **11** | Publishing imported draft with planned deficit blocked (`422`) until gap fixed | **Passed** | `B5A_RealXlsxImport_...` (`PublishDeficitMinutes > 0`, `POST /publish` -> `422`) |
| **12** | Download, open, and re-read real RTL XLSX -> 0 unexplained diffs | **Passed** | `B5B_Reports_RealXlsxExport_...` + Live browser download (`3,518` bytes, `0` diffs) |
| **13** | Swapping 2 names with identical total -> reconciliation detects BOTH mismatched cells | **Passed** | `B5B_Reports_RealXlsxExport_...` (`2` `employee_mismatch` diffs caught) |
| **14** | B4 mid-shift sick + replacement arrival after 15m -> `15m` past deficit (never `210+15`) | **Passed** | `B5B_Reports_RealXlsxExport_...` (`PastDeficitMinutes == 15`, `FutureExpectedDeficitMinutes == 0`) |
| **15** | Employee with 2 shifts + admin account -> exact separation of accounts/lifeguards/assignments | **Passed** | `B5B_Reports_RealXlsxExport_...` |
| **16** | Leave + swap + replacement counted without double-counting quota or headcount | **Passed** | `B5B_Reports_RealXlsxExport_...` |
| **17** | Out-of-scope user blocked (`403`) from reports and export file download link | **Passed** | `B5B_Reports_RealXlsxExport_...` |
| **18** | `20:00` & `07:00` Cairo DST reminders -> 1 local delivery per employee, no false "راحة" | **Passed** | `B5C_DeliveryEngine_...` |
| **19** | Late change / cancellation / deactivated account suppresses stale notification | **Passed** | `B5C_DeliveryEngine_...` (`State == "suppressed"`, `suppressed_inactive`) |
| **20** | Crashed worker lease recovery + 2 concurrent workers (`FOR UPDATE SKIP LOCKED`) -> no duplicates | **Passed** | `B5C_DeliveryEngine_...` |
| **21** | Retryable channel failure logs attempt & recovers; permanent failure visible without claiming read | **Passed** | `B5C_DeliveryEngine_...` (`Attempts == 2`, `delivered` after backoff) |
| **22** | API restart without re-seeding preserves batches, exports, reports, and delivery status | **Passed** | `B5C_DeliveryEngine_...` (fresh `B1TestFactory` verifies persisted delivery status) |
| **23** | Flutter Web UI end-to-end (Desktop `1440×900` + Mobile `390×844` RTL) | **Passed** | Live browser E2E (`01–06` screenshots below) |
| **24** | Validation against user's original production Excel workbook | **Pending User Workbook** | Synthetic 29-employee 16-day workbook verified; awaiting real customer `.xlsx` file to validate exact column/formatting conventions |

---

## 4. Live Browser E2E Screenshots (`docs/evidence/b5-screenshots/`)

1. [01_b5_reports_reconciliation_desktop.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/01_b5_reports_reconciliation_desktop.png) — Desktop B5B Operational Reports + Export Reconciliation (`مطابق 100% (0 فروق غير مفسّرة)`) + B5C Outbox Status.
2. [02_b5_xlsx_download_confirmed_desktop.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/02_b5_xlsx_download_confirmed_desktop.png) — Real browser `.xlsx` download confirmation (`jadwalak-export-20261222-20270113.xlsx`, `3518` bytes).
3. [03_b5_report_drilldown_desktop.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/03_b5_report_drilldown_desktop.png) — Drill-down details modal (`تفاصيل التقرير (7 صف)`).
4. [04_b5_excel_import_tab_desktop.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/04_b5_excel_import_tab_desktop.png) — B5A Real Excel Import tab (`استيراد ملف Excel حقيقي (.xlsx — B5A)`).
5. [05_b5_reports_mobile_rtl.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/05_b5_reports_mobile_rtl.png) — Mobile `390×844` Arabic RTL Reports KPI cards & explicit adherence definition.
6. [06_b5_outbox_delivery_mobile_rtl.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b5-screenshots/06_b5_outbox_delivery_mobile_rtl.png) — Mobile `390×844` B5C Local Outbox Delivery Status (`القنوات الخارجية معطّلة (محلي فقط)`).

> **Minor Mobile UI Observation (logged honestly):** On `390×844`, `SectionHeader.trailing` containing the 2 action buttons creates vertical whitespace above the KPI grid at scroll=0; the cards and content below render cleanly without horizontal overflow.

---

## 5. Local Resource & Performance Measurements (DRVO TECH Policy)

*(All measurements are local Windows 11 development measurements, not production benchmarks.)*

- **Disk Free Before B5:** `43.961 GB`
- **Disk Free After B5:** `43.517 GB` (local delta: `~444 MB`, primarily NuGet `DocumentFormat.OpenXml` + build artifacts)
- **Process RAM (Local Live Idle/Active):**
  - `Jadwalak.Api` (`.NET 10 LTS`, 81 endpoints + background outbox worker): `185.1 MB`
  - `postgres` (PostgreSQL 19.0 total across workers): `~193 MB`
  - `node` (Flutter Web static server + Dev OTP viewer): `~40 MB`
- **PostgreSQL `jadwalak_dev` Size:** `11 MB` (`5` schema migrations applied, `1` export job, `10` outbox events)
- **26-Suite Full PostgreSQL Integration Regression (`B1–B5`):** `44 seconds` total wall time.

---

## 6. Final Consolidated 26-Scenario Original Product Matrix (`Jadwalak.md` Sections 13–14)

| # | Original Product Scenario | Final Status | Proven By |
| :--- | :--- | :--- | :--- |
| **01** | Adjacent shifts `09–15` & `15–21` allowed | **Passed** | B1/B2 PostgreSQL + Dart unit tests |
| **02** | Overlapping `13–19` & `15–21` rejected (incl. DB GiST constraint) | **Passed** | B1 PostgreSQL `employee_no_overlap` |
| **03** | `18–00` vs next-day rest & `22–04` overlap + Cairo DST | **Passed** | B1/B2 PostgreSQL + Dart tests |
| **04** | Olympic Pool `60m` deficit & `30m` partial coverage | **Passed** | B1/B2 PostgreSQL + Dart tests |
| **05** | Unfilled open window blocks publish (`د٨`); closed window OK | **Passed** | B2 & B5 Scenario 11 PostgreSQL tests |
| **06** | Cross-period week rest check + incomplete week indicator | **Passed** | B2 PostgreSQL tests |
| **07** | Real XLSX import, 1900 serial `46250 = 2026-08-16`, merges, ambiguous resolution | **Passed (Synthetic)** / **Pending Real Workbook** | B5A Scenarios 01–11 (awaiting customer `.xlsx` for Scenario 24) |
| **08** | Rest/empty/draft/duplicate leave rejected without quota change | **Passed** | B3 PostgreSQL tests |
| **09** | Exact 48h = normal; 48h−1s = emergency with mandatory reason | **Passed** | B3 PostgreSQL tests |
| **10** | 2 concurrent applicants for last quota seat (1 wins, 1 `409`) | **Passed** | B3 PostgreSQL 20× race test |
| **11** | Concurrent same-key / diff-key decisions -> 1 approval | **Passed** | B1 & B3 PostgreSQL tests |
| **12** | Concurrent reject + cancel frees 1 seat; lowering cap below booked blocked | **Passed** | B3 PostgreSQL tests |
| **13** | 2-shift leave requires 2 replacements atomically (no partial approval) | **Passed** | B3 PostgreSQL tests |
| **14** | Mid-shift sick preserves worked segment & opens deficit without touching quota | **Passed** | B4 & B5 Scenario 14 PostgreSQL tests |
| **15** | 2-step swap (peer accept keeps schedule unchanged; supervisor commits atomically) | **Passed** | B1 PostgreSQL + 3-session browser E2E |
| **16** | Swap creating overlap with 3rd shift rejected | **Passed** | B1 PostgreSQL tests |
| **17** | Forced mid-transaction rollback leaves zero partial mutations | **Passed** | B1, B2, B3, B4, B5 fault-injector PostgreSQL tests |
| **18** | Competing swaps on same slot -> 1 open swap, 2 holds only | **Passed** | B1 PostgreSQL 20× race test |
| **19** | Swap rejected at expiry/shift-start/stale-version | **Passed** | B1/B2 PostgreSQL tests |
| **20** | Unrecorded distinct from absent; original plan preserved | **Passed** | B4 & B5B PostgreSQL tests |
| **21** | Self-approval & peer-record access blocked (`403`) at API level | **Passed** | B1/B3/B4/B5 PostgreSQL tests |
| **22** | Announcement double-open = 1 read; frozen audience + linked correction | **Passed** | B4 PostgreSQL 20× race + Live browser E2E |
| **23** | Offline write block + automatic resync on reconnect | **Passed** | Flutter widget tests + B1–B4 live poller |
| **24** | Outbox delayed/crashed worker recovery & stale event suppression | **Passed (Local Adapter)** / **Pending External Provider** | B5C Scenarios 18–21 (external SMS/Push disabled by policy) |
| **25** | Concurrent decisions on same version (1 winner) + locked period blocks edits | **Passed** | B1/B2 PostgreSQL tests |
| **26** | Real XLSX export, re-read, and cell-level reconciliation | **Passed (Synthetic)** / **Pending Real Workbook** | B5B Scenarios 12–13 + Live browser download |
