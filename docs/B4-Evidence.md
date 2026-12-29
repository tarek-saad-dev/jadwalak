# Jadwalak B4 Implementation Evidence

**Branch:** `feat/b4-attendance-announcements` (branched from B3 commit `ff759e5`)  
**Stack:** ASP.NET Core `.NET 10 LTS` + EF Core 10 + Npgsql + PostgreSQL 19.0 + Flutter 3.50.4 (Web)  
**Contract:** [Jadwalak-B4.openapi.yaml](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/contracts/Jadwalak-B4.openapi.yaml)  
**Runbook:** [B4-Runbook.md](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/B4-Runbook.md)

---

## 1. B3 / B2 Verification Gaps Closed Before B4

1. **Approved Leave Card (`إجازة معتمدة`) Persistence & Visual Proof:**
   - Verified in live Chrome (`http://127.0.0.1:8095`) as Employee Ahmed (`+201012004500`): `2027-01-15 إجازة معتمدة` (`إجازة معتمدة في هذا اليوم — لا توجد ورديات عمل مطلوبة منك.`) renders cleanly and persists across API restarts.
   - Evidence screenshot: [01_ahmed_approved_leave_2027_01_15.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/01_ahmed_approved_leave_2027_01_15.png).
   - Added Flutter widget regression test: `B3/B4 Live EmployeeScheduleScreen renders approved leave card (إجازة معتمدة) once without disappearance`.
2. **Live B3 Leave Reversal Review (`GET /v1/leave-reversals` + `POST /v1/leave-reversals/{id}/decision`):**
   - Added `GET /v1/leave-reversals` backend endpoint and wired live pending reversal review (`اعتماد العدول` / `رفض`) into the original `SupervisorApprovalsScreen`.

---

## 2. OpenAPI Contract Verification (70 / 70 Exact Match)

Verified programmatically against live `http://127.0.0.1:5055/openapi/v1.json`:
- **Live operations:** `70`
- **YAML contract operations (`docs/contracts/Jadwalak-B4.openapi.yaml`):** `70`
- **Missing in live:** `[]`
- **Extra in live:** `[]`

Breakdown: 16 B1 + 21 B2 + 16 B3 (including `GET /v1/leave-reversals`) + 17 B4 operations.

---

## 3. Automated Verification Results

### Backend (`dotnet build` + `dotnet test` against real PostgreSQL 19.0 `jadwalak_test`)
- **`dotnet build Jadwalak.sln` (`net10.0`):** `0 Warning(s), 0 Error(s)`
- **`dotnet test Jadwalak.sln`:** **23 / 23 Passed (`Failed: 0, Passed: 23, Skipped: 0, Duration: 48s`)**
  - B1 Suite: 7 / 7 passed
  - B2 Suite: 8 / 8 passed
  - B3 Suite: 6 / 6 passed
  - B4 Suite (`B4AcceptanceTests.cs`):
    - `B4_ReferenceTimeline_Attendance_MidShiftSick_Incident_ReplacementArrival_Announcements_AndRestart`
    - `B4_Concurrency_20xIncidentAssign_20xAnnouncementRead_Rollback_Scope_Privacy_AndEdgeCases`

### Flutter (`flutter analyze` + `flutter test` + standard `flutter build web`)
- **`flutter analyze`:** `No issues found! (ran in 2.0s)`
- **`flutter test`:** **16 / 16 Passed** (11 domain/scheduling unit tests + 5 widget tests, including the 3 new B3/B4 live widget tests):
  - `B3/B4 Live EmployeeScheduleScreen renders approved leave card (إجازة معتمدة) once without disappearance`
  - `B4 Live SupervisorDashboardScreen renders awaiting_replacement incident (بانتظار حضور البديل) with arrival button`
  - `B4 Live EmployeeAnnouncementsScreen opens details, marks read once, and renders linked correction`
- **Standard `flutter build web` (no `--no-tree-shake-icons`):** `√ Built build\web` (Wasm dry run succeeded; MaterialIcons tree-shaken 98.8%).

---

## 4. B4 24-Scenario Acceptance Matrix

| Scenario | Description | Status | Verification Evidence |
| :--- | :--- | :--- | :--- |
| **01** | Record `present` on active shift (`PUT /v1/attendance/{intervalId}`) | **Passed** | `B4_ReferenceTimeline_...` (`150m` worked before sick) |
| **02** | Record `absent` opens deficit incident when below required | **Passed** | `B4_Concurrency_...` & `AttendanceAndIncidentService` |
| **03** | Mid-shift `sick` at `11:30` preserves `150m` worked & splits remaining `210m` | **Passed** | `B4_ReferenceTimeline_...` (`PreservedWorkedMinutes == 150`, `ExpectedRemainingDeficitMinutes == 210`) |
| **04** | Mid-shift `sick` does NOT consume leave quota | **Passed** | `B4_ReferenceTimeline_...` (quota untouched) |
| **05** | Surplus absence does NOT open deficit incident | **Passed** | `B4_Concurrency_...` (2 present / 1 required → `Incident == null`) |
| **06** | Reject future attendance recording (`422`) | **Passed** | Live browser E2E (`PUT /v1/attendance/...` on `2027-01-01` returned `422 "لا يمكن تسجيل وقت حضور في المستقبل."`) |
| **07** | Reject late post-shift attendance mutation (`422`) | **Passed** | `B4_Concurrency_...` |
| **08** | Operational coverage separates `presentUniqueEmployees`, `unrecordedCount`, `absentOrSickCount`, `confirmedDeficitCount` | **Passed** | `B4_ReferenceTimeline_...` + `GET /v1/attendance` |
| **09** | Incident replacement candidates filter by qualification & no overlap | **Passed** | `B4_ReferenceTimeline_...` (`GET /v1/incidents/{id}/candidates`) |
| **10** | Preview replacement shows unrecoverable past vs covered remaining minutes | **Passed** | `B4_ReferenceTimeline_...` (`POST /v1/incidents/{id}/preview`) |
| **11** | Assign replacement moves incident to `awaiting_replacement` (`بانتظار حضور البديل`) — deficit stays visible | **Passed** | `B4_ReferenceTimeline_...` + Flutter widget test |
| **12** | Confirm replacement arrival at `11:45` closes incident as `covered` with `15m` actual deficit | **Passed** | `B4_ReferenceTimeline_...` (`Status == "covered"`, `ActualDeficitMinutes == 15`) |
| **13** | Escalate open/awaiting incident (`POST /v1/incidents/{id}/escalate`) | **Passed** | `B4_Concurrency_...` |
| **14** | Immutable attendance correction (`POST /v1/attendance/{intervalId}/corrections`) requires reason & appends history | **Passed** | `B4_ReferenceTimeline_...` |
| **15** | Period lock blocked when active deficit incidents exist (`409 ACTIVE_INCIDENTS_EXIST`) | **Passed** | `PeriodManagementService.LockPeriodAsync` + `B4_Concurrency_...` |
| **16** | Forced DB rollback during replacement assignment leaves sick record & incident intact | **Passed** | `B4_Concurrency_...` (`IB4FaultInjector`) |
| **17** | 20× concurrent incident replacement assignment race (PostgreSQL advisory/row lock) | **Passed** | `B4_Concurrency_...` (20/20 iterations: exactly 1 winner, 19 `409`) |
| **18** | Audience preview (`present_now`, `all_in_scope`, etc.) returns deterministic SHA-256 `audienceHash` | **Passed** | `B4_ReferenceTimeline_...` + Live browser E2E (`5 مستلم`) |
| **19** | Audience drift rejected with `409 AUDIENCE_CHANGED` when hash mismatches | **Passed** | `B4_Concurrency_...` |
| **20** | Announcement recipient list frozen at publish time; linked correction targets original recipients only | **Passed** | `B4_ReferenceTimeline_...` (`12:00` `present_now` + `12:10` linked correction) |
| **21** | Unique first-read receipt (`POST /v1/announcements/{id}/read`) + 20× concurrent read race | **Passed** | `B4_Concurrency_...` (20/20 iterations: `readCount == 1`, immutable `firstReadAt`) + Live browser E2E |
| **22** | Pin & archive announcements (`POST /pin`, `POST /archive`) | **Passed** | `B4_ReferenceTimeline_...` + `SupervisorAnnouncementsScreen` |
| **23** | Privacy & scope enforcement (`403` for employee reading attendance/incidents or out-of-scope supervisor; `privateNote` never leaked) | **Passed** | `B4_Concurrency_...` |
| **24** | Persistence across API restart without re-seeding (PostgreSQL) | **Passed** | `B4_ReferenceTimeline_...` + Live `jadwalak_dev` restart verification |

---

## 5. Live Browser E2E & Persistence Proof (`http://127.0.0.1:8095`)

Executed against real `.NET 10 LTS` API (`http://127.0.0.1:5055`) + PostgreSQL 19.0 (`jadwalak_dev`):
1. [01_ahmed_approved_leave_2027_01_15.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/01_ahmed_approved_leave_2027_01_15.png) — Ahmed's live schedule showing `2027-01-15 إجازة معتمدة`.
2. [02_supervisor_b4_dashboard.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/02_supervisor_b4_dashboard.png) — Supervisor B4 Operational Dashboard & Deficit Incidents panel.
3. [03_supervisor_b4_attendance.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/03_supervisor_b4_attendance.png) — Supervisor `حضور اليوم (B4)` register (6 shifts for `2027-01-01`; verified `422` guard on future attendance).
4. [04_supervisor_b4_announcement_sent.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/04_supervisor_b4_announcement_sent.png) — Supervisor previewed (`5 مستلم`) and published `"تنبيه B4 تجريبي"` (`فتح 0 من 5`).
5. [05_employee_b4_announcement_read_dialog.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/05_employee_b4_announcement_read_dialog.png) — Ahmed opened `"تنبيه B4 تجريبي"` (`تم تثبيت القراءة الأولى`).
6. [06_employee_b4_announcement_marked_read.png](file:///C:/Users/saadf/.gemini/antigravity/scratch/jadwalak/docs/evidence/b4-screenshots/06_employee_b4_announcement_marked_read.png) — Card badge updated to `"تم الفتح"`.

### Restart Persistence Proof (`jadwalak_dev` after killing and restarting `.NET 10 LTS` API)
- `announcement`: `97a881f5-2753-412e-b79b-82ca086b7163 | تنبيه B4 تجريبي | important | all_in_scope | version=1`
- `announcement_recipient`: `total_recipients = 5 | read_count = 1`
- `leave_request`: `2027-01-15 | approved`
- `schema_migrations`: `0001`, `0002`, `0003`, `0004` present and intact.

---

## 6. Disk Usage Delta & Remaining Limitations

- **Disk Free Before B4:** `43.951 GB`
- **Disk Free After B4:** `43.969 GB` (net change within normal OS temp variance; ~0 MB overhead)
- **Remaining Limitations (Deferred to B5):**
  - Detailed analytics reports & XLSX import/export reconciliation (`B5`).
  - External SMS/Push delivery worker (local in-app notifications & outbox persistence are live; external providers deferred to `B5`).
  - Production hosting, TLS, and Android APK packaging deferred per scope constraints.
