using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B5B — Scoped Operational Reports, Real RTL XLSX Export (DocumentFormat.OpenXml),
/// and Automatic Post-Export Reconciliation.
/// </summary>
public sealed class ReportsAndExportService(JadwalakDbContext db, IClock clock)
{
    private async Task<HashSet<Guid>> GetAllowedLocationsAsync(Account actor, CancellationToken ct)
    {
        if (actor.Role == "employee")
            throw new ApiProblemException(403, "FORBIDDEN", "التقارير والتصدير متاحة للمشرف أو المدير فقط.");

        if (actor.Role == "admin")
        {
            var all = await db.Locations
                .Where(l => l.FacilityId == actor.FacilityId)
                .Select(l => l.Id)
                .ToListAsync(ct);
            return all.ToHashSet();
        }

        var scoped = await db.AccountScopes
            .Where(s => s.AccountId == actor.Id)
            .Select(s => s.LocationId)
            .ToListAsync(ct);
        return scoped.ToHashSet();
    }

    public async Task<ReportSummaryDto> GetSummaryAsync(
        Account actor,
        DateOnly from,
        DateOnly to,
        Guid? locationId,
        Guid? employeeId,
        Guid? periodId,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        if (locationId.HasValue && !allowedLocs.Contains(locationId.Value))
            throw new ApiProblemException(403, "FORBIDDEN", "النقطة المطلوبة خارج نطاق صلاحيتك.");

        var filterLocs = locationId.HasValue ? new HashSet<Guid> { locationId.Value } : allowedLocs;
        var now = clock.UtcNow;

        var totalAccounts = await db.Accounts
            .CountAsync(a => a.FacilityId == actor.FacilityId && a.IsActive, ct);
        var activeLifeguards = await db.Employees
            .CountAsync(e => e.FacilityId == actor.FacilityId && e.IsActive, ct);

        var asgQuery = db.Assignments
            .Where(a => a.FacilityId == actor.FacilityId
                     && a.CancelledAt == null
                     && a.WorkDate >= from && a.WorkDate <= to
                     && filterLocs.Contains(a.LocationId));
        if (periodId.HasValue)
            asgQuery = asgQuery.Where(a => a.PeriodId == periodId.Value);

        var assignments = await asgQuery.ToListAsync(ct);
        var asgIds = assignments.Select(a => a.Id).ToHashSet();

        var workIntervals = await db.EmployeeIntervals
            .Where(i => i.FacilityId == actor.FacilityId
                     && i.Kind == "work"
                     && i.SupersededAt == null
                     && i.AssignmentId != null
                     && asgIds.Contains(i.AssignmentId.Value))
            .ToListAsync(ct);

        if (employeeId.HasValue)
            workIntervals = workIntervals.Where(i => i.EmployeeId == employeeId.Value).ToList();

        var intervalIds = workIntervals.Select(i => i.Id).ToHashSet();
        var attendanceMap = await db.AttendanceRecords
            .Where(a => a.FacilityId == actor.FacilityId && intervalIds.Contains(a.IntervalId))
            .ToDictionaryAsync(a => a.IntervalId, ct);

        var uniqueScheduledEmps = workIntervals.Select(i => i.EmployeeId).Distinct().Count();
        var plannedMinutes = workIntervals.Sum(i => (int)Math.Max(0, (i.EndAt - i.StartAt).TotalMinutes));

        int presentCount = 0, absentCount = 0, sickCount = 0, unrecordedCount = 0;
        int actualWorkedMins = 0;
        var presentUniqueEmps = new HashSet<Guid>();

        foreach (var wi in workIntervals)
        {
            if (attendanceMap.TryGetValue(wi.Id, out var att))
            {
                if (att.Status == "present")
                {
                    presentCount++;
                    presentUniqueEmps.Add(wi.EmployeeId);
                    var effectiveEnd = wi.EndAt < now ? wi.EndAt : now;
                    if (effectiveEnd > wi.StartAt)
                        actualWorkedMins += (int)(effectiveEnd - wi.StartAt).TotalMinutes;
                }
                else if (att.Status == "absent") absentCount++;
                else if (att.Status == "sick")
                {
                    sickCount++;
                    if (att.EffectiveAt.HasValue && att.EffectiveAt.Value > wi.StartAt)
                    {
                        var capped = att.EffectiveAt.Value < now ? att.EffectiveAt.Value : now;
                        if (capped > wi.StartAt)
                            actualWorkedMins += (int)(capped - wi.StartAt).TotalMinutes;
                    }
                }
                else unrecordedCount++;
            }
            else
            {
                unrecordedCount++;
            }
        }

        // Incidents: separate past actual deficit vs future expected deficit (never double-count 210 + 15!)
        var incidents = await db.DeficitIncidents
            .Where(inc => inc.FacilityId == actor.FacilityId
                       && inc.WorkDate >= from && inc.WorkDate <= to
                       && filterLocs.Contains(inc.LocationId))
            .ToListAsync(ct);

        int pastDeficit = 0;
        int futureExpectedDeficit = 0;
        foreach (var inc in incidents)
        {
            if (inc.Status is "covered" or "ended_with_deficit")
            {
                pastDeficit += inc.ActualDeficitMinutes;
            }
            else
            {
                var elapsedEnd = now < inc.GapEndAt ? now : inc.GapEndAt;
                if (elapsedEnd > inc.GapStartAt)
                    pastDeficit += (int)(elapsedEnd - inc.GapStartAt).TotalMinutes;
                if (inc.GapEndAt > now)
                {
                    var remStart = now > inc.GapStartAt ? now : inc.GapStartAt;
                    futureExpectedDeficit += (int)(inc.GapEndAt - remStart).TotalMinutes;
                }
            }
        }

        // Quotas & Leaves
        var quotas = await db.LeaveQuotas
            .Where(q => q.FacilityId == actor.FacilityId && q.WorkDate >= from && q.WorkDate <= to)
            .ToListAsync(ct);
        var leaves = await db.LeaveRequests
            .Where(l => l.FacilityId == actor.FacilityId && l.WorkDate >= from && l.WorkDate <= to)
            .ToListAsync(ct);
        if (employeeId.HasValue)
            leaves = leaves.Where(l => l.EmployeeId == employeeId.Value).ToList();

        var fromUtc = CoverageEngine.CairoLocalToUtc(from, new TimeOnly(0, 0));
        var toUtc = CoverageEngine.CairoLocalToUtc(to.AddDays(1), new TimeOnly(0, 0));
        var restDays = await db.EmployeeIntervals
            .CountAsync(i => i.FacilityId == actor.FacilityId
                          && i.Kind == "rest"
                          && i.SupersededAt == null
                          && i.StartAt >= fromUtc && i.StartAt < toUtc
                          && (!employeeId.HasValue || i.EmployeeId == employeeId.Value), ct);

        // Approved swaps count = 1 event per approved swap
        var approvedSwaps = await db.SwapRequests
            .CountAsync(s => s.FacilityId == actor.FacilityId
                          && s.Status == "approved"
                          && asgIds.Contains(s.SourceAssignmentId), ct);

        var replacementCount = workIntervals.Count(i =>
            i.Source.Contains("replacement", StringComparison.OrdinalIgnoreCase) ||
            i.Source.StartsWith("incident:", StringComparison.OrdinalIgnoreCase) ||
            i.Source.StartsWith("leave_rep:", StringComparison.OrdinalIgnoreCase));

        var sourceVersion = assignments.Count > 0 ? assignments.Max(a => a.Version) : 1;

        return new ReportSummaryDto(
            GeneratedAt: now,
            TimeZone: "Africa/Cairo",
            SourceVersion: sourceVersion,
            FromDate: from.ToString("yyyy-MM-dd"),
            ToDate: to.ToString("yyyy-MM-dd"),
            TotalAccountsCount: totalAccounts,
            ActiveLifeguardsCount: activeLifeguards,
            UniqueScheduledEmployeesCount: uniqueScheduledEmps,
            TotalWorkAssignmentsCount: workIntervals.Count,
            PlannedMinutes: plannedMinutes,
            RecordedPresentAssignmentsCount: presentCount,
            RecordedPresentUniqueEmployeesCount: presentUniqueEmps.Count,
            RecordedAbsentCount: absentCount,
            RecordedSickCount: sickCount,
            UnrecordedCount: unrecordedCount,
            ActualWorkedMinutesUpToNow: actualWorkedMins,
            PastDeficitMinutes: pastDeficit,
            FutureExpectedDeficitMinutes: futureExpectedDeficit,
            QuotaSeatsTotal: quotas.Sum(q => q.MaxCount),
            LeavePendingCount: leaves.Count(l => l.Status == "pending"),
            LeaveApprovedCount: leaves.Count(l => l.Status == "approved"),
            LeaveEmergencyCount: leaves.Count(l => l.LeaveType == "emergency"),
            RestDaysCount: restDays,
            ApprovedSwapsCount: approvedSwaps,
            ReplacementAssignmentsCount: replacementCount,
            ComplianceNumeratorLabelAr: "التكليفات المسجّل حضورها فعليًا",
            ComplianceNumerator: presentCount,
            ComplianceDenominatorLabelAr: "إجمالي التكليفات المجدولة ضمن النطاق",
            ComplianceDenominator: workIntervals.Count);
    }

    public async Task<ReportDetailsPageDto> GetDetailsAsync(
        Account actor,
        DateOnly from,
        DateOnly to,
        string? category,
        Guid? locationId,
        Guid? employeeId,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        if (locationId.HasValue && !allowedLocs.Contains(locationId.Value))
            throw new ApiProblemException(403, "FORBIDDEN", "النقطة المطلوبة خارج نطاق صلاحيتك.");

        var filterLocs = locationId.HasValue ? new HashSet<Guid> { locationId.Value } : allowedLocs;
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var empNames = await db.Employees
            .Where(e => e.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);
        var locNames = await db.Locations
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct);

        var rows = new List<ReportDetailRowDto>();

        if (string.IsNullOrWhiteSpace(category) || category is "assignment" or "attendance")
        {
            var asgs = await db.Assignments
                .Where(a => a.FacilityId == actor.FacilityId
                         && a.CancelledAt == null
                         && a.WorkDate >= from && a.WorkDate <= to
                         && filterLocs.Contains(a.LocationId))
                .OrderBy(a => a.WorkDate).ThenBy(a => a.StartAt)
                .ToListAsync(ct);
            var asgMap = asgs.ToDictionary(a => a.Id);
            var ints = await db.EmployeeIntervals
                .Where(i => i.FacilityId == actor.FacilityId
                         && i.Kind == "work"
                         && i.SupersededAt == null
                         && i.AssignmentId != null
                         && asgMap.Keys.Contains(i.AssignmentId.Value))
                .ToListAsync(ct);
            var attMap = await db.AttendanceRecords
                .Where(a => a.FacilityId == actor.FacilityId && ints.Select(i => i.Id).Contains(a.IntervalId))
                .ToDictionaryAsync(a => a.IntervalId, ct);

            foreach (var wi in ints)
            {
                if (employeeId.HasValue && wi.EmployeeId != employeeId.Value) continue;
                var asg = asgMap[wi.AssignmentId!.Value];
                var st = attMap.TryGetValue(wi.Id, out var att) ? att.Status : "unrecorded";
                rows.Add(new ReportDetailRowDto(
                    Category: category == "attendance" ? "attendance" : "assignment",
                    WorkDate: asg.WorkDate.ToString("yyyy-MM-dd"),
                    LocationName: locNames.TryGetValue(asg.LocationId, out var ln) ? ln : (asg.LocationNameSnapshot ?? ""),
                    EmployeeName: empNames.GetValueOrDefault(wi.EmployeeId, ""),
                    Status: st,
                    StartAt: wi.StartAt,
                    EndAt: wi.EndAt,
                    Minutes: (int)(wi.EndAt - wi.StartAt).TotalMinutes,
                    NoteAr: wi.Source.StartsWith("incident:") ? "تغطية بديل لحادث عجز" : "تكليف مجدول"));
            }
        }

        if (string.IsNullOrWhiteSpace(category) || category == "incident")
        {
            var incs = await db.DeficitIncidents
                .Where(inc => inc.FacilityId == actor.FacilityId
                           && inc.WorkDate >= from && inc.WorkDate <= to
                           && filterLocs.Contains(inc.LocationId))
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync(ct);
            foreach (var inc in incs)
            {
                rows.Add(new ReportDetailRowDto(
                    Category: "incident",
                    WorkDate: inc.WorkDate.ToString("yyyy-MM-dd"),
                    LocationName: locNames.GetValueOrDefault(inc.LocationId, ""),
                    EmployeeName: inc.ReplacementEmployeeId.HasValue ? empNames.GetValueOrDefault(inc.ReplacementEmployeeId.Value, "") : "بدون بديل",
                    Status: inc.Status,
                    StartAt: inc.GapStartAt,
                    EndAt: inc.GapEndAt,
                    Minutes: inc.ActualDeficitMinutes,
                    NoteAr: $"حادث عجز ({inc.Status})"));
            }
        }

        var total = rows.Count;
        var paged = rows.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return new ReportDetailsPageDto(page, pageSize, total, paged);
    }

    public async Task<ExportJobDto> CreateExportAsync(
        Account actor,
        CreateExportRequestDto req,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        DateOnly from, to;
        long sourceVersion = 1;

        if (req.PeriodId.HasValue)
        {
            var period = await db.SchedulePeriods
                .FirstOrDefaultAsync(p => p.Id == req.PeriodId.Value && p.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "PERIOD_NOT_FOUND", "الفترة غير موجودة.");
            from = period.StartDate;
            to = period.EndDate;
            sourceVersion = period.Version;
        }
        else
        {
            var todayCairo = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, CoverageEngine.CairoTimeZone).DateTime);
            from = !string.IsNullOrWhiteSpace(req.FromDate) && DateOnly.TryParse(req.FromDate, out var f) ? f : todayCairo.AddDays(-7);
            to = !string.IsNullOrWhiteSpace(req.ToDate) && DateOnly.TryParse(req.ToDate, out var t) ? t : todayCairo.AddDays(15);
        }

        var dbRows = await LoadScopedExportRowsAsync(actor.FacilityId, allowedLocs, req.PeriodId, from, to, ct);
        var exportId = Guid.NewGuid();
        var fileName = $"jadwalak-export-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx";

        // Generate real RTL XLSX workbook using DocumentFormat.OpenXml
        var xlsxBytes = BuildXlsxWorkbook(dbRows, from, to, sourceVersion);
        var sha256 = Convert.ToHexString(SHA256.HashData(xlsxBytes)).ToLowerInvariant();

        // Immediately re-read generated XLSX and reconcile against DB truth!
        var reconciliation = ReconcileXlsxBytes(exportId, sourceVersion, fileName, sha256, xlsxBytes, dbRows);

        var now = clock.UtcNow;
        var job = new ExportJob
        {
            Id = exportId,
            FacilityId = actor.FacilityId,
            PeriodId = req.PeriodId,
            FromDate = from,
            ToDate = to,
            SourceVersion = sourceVersion,
            FileName = fileName,
            FileSha256 = sha256,
            FileBytes = xlsxBytes,
            ReconciliationJson = JsonSerializer.Serialize(reconciliation),
            Status = "ready",
            CreatedByAccountId = actor.Id,
            CreatedAt = now,
            ExpiresAt = now.AddHours(24),
        };

        db.ExportJobs.Add(job);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "export_job",
            SubjectId = job.Id,
            Action = "export_generated",
            AfterJson = JsonSerializer.Serialize(new { job.FileName, job.FileSha256, dbRows = dbRows.Count, reconciliation.UnexplainedDiffsCount }),
            CorrelationId = exportId.ToString("N"),
            At = now,
        });
        await db.SaveChangesAsync(ct);

        return new ExportJobDto(
            job.Id, job.PeriodId, job.FromDate.ToString("yyyy-MM-dd"), job.ToDate.ToString("yyyy-MM-dd"),
            job.SourceVersion, job.FileName, job.FileSha256, job.Status, job.CreatedAt, job.ExpiresAt, reconciliation);
    }

    public async Task<(byte[] Bytes, string FileName)> DownloadExportFileAsync(
        Account actor,
        Guid exportId,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        var job = await db.ExportJobs
            .FirstOrDefaultAsync(j => j.Id == exportId && j.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "EXPORT_NOT_FOUND", "ملف التصدير غير موجود.");

        // Non-admin can only download exports they created (strict scope isolation!)
        if (actor.Role != "admin" && job.CreatedByAccountId != actor.Id)
            throw new ApiProblemException(403, "FORBIDDEN", "غير مصرح لك بتنزيل ملف تصدير خارج نطاقك.");

        if (job.FileBytes == null || job.Status == "expired")
            throw new ApiProblemException(410, "EXPORT_EXPIRED", "انتهت صلاحية الملف المؤقت. يرجى إعادة التصدير.");

        _ = allowedLocs;
        return (job.FileBytes, job.FileName);
    }

    public async Task<ExportReconciliationDto> GetReconciliationAsync(
        Account actor,
        Guid exportId,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        var job = await db.ExportJobs
            .FirstOrDefaultAsync(j => j.Id == exportId && j.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "EXPORT_NOT_FOUND", "ملف التصدير غير موجود.");

        if (actor.Role != "admin" && job.CreatedByAccountId != actor.Id)
            throw new ApiProblemException(403, "FORBIDDEN", "غير مصرح لك بمراجعة مطابقة خارج نطاقك.");

        // Re-reconcile live against current DB if file bytes still present (catches post-export swaps!)
        if (job.FileBytes != null)
        {
            var currentDbRows = await LoadScopedExportRowsAsync(
                actor.FacilityId, allowedLocs, job.PeriodId, job.FromDate, job.ToDate, ct);
            return ReconcileXlsxBytes(job.Id, job.SourceVersion, job.FileName, job.FileSha256, job.FileBytes, currentDbRows);
        }

        return JsonSerializer.Deserialize<ExportReconciliationDto>(job.ReconciliationJson)!;
    }

    /// <summary>
    /// Public static reconciliation helper so tests (e.g. Scenario 13: swap two names with same total)
    /// can also verify tampered or post-change XLSX bytes directly.
    /// </summary>
    public static ExportReconciliationDto ReconcileXlsxBytes(
        Guid exportId,
        long sourceVersion,
        string fileName,
        string fileSha256,
        byte[] xlsxBytes,
        List<ScopedExportRow> dbRows)
    {
        var exportRows = ReadDetailsSheetFromXlsx(xlsxBytes);
        var diffs = new List<ReconciliationDiffItemDto>();

        var dbByAsg = dbRows.ToDictionary(r => r.AssignmentId.ToString());
        var expByAsg = exportRows.ToDictionary(r => r.AssignmentId);

        foreach (var (asgId, dbRow) in dbByAsg)
        {
            if (!expByAsg.TryGetValue(asgId, out var exp))
            {
                diffs.Add(new ReconciliationDiffItemDto(
                    "missing_in_export", dbRow.WorkDate.ToString("yyyy-MM-dd"), dbRow.LocationName,
                    asgId, dbRow.EmployeeName, "(مفقود)", "التكليف موجود في قاعدة البيانات ومفقود من الملف المصدّر."));
                continue;
            }

            if (exp.EmployeeCode != dbRow.EmployeeCode || exp.EmployeeName != dbRow.EmployeeName)
            {
                var isPostChange = dbRow.Version > sourceVersion;
                diffs.Add(new ReconciliationDiffItemDto(
                    isPostChange ? "post_import_approved_change" : "employee_mismatch",
                    dbRow.WorkDate.ToString("yyyy-MM-dd"),
                    dbRow.LocationName,
                    asgId,
                    $"{dbRow.EmployeeCode} {dbRow.EmployeeName}",
                    $"{exp.EmployeeCode} {exp.EmployeeName}",
                    isPostChange
                        ? "فرق مفسَّر بتعديل/تبديل معتمد بعد التصدير."
                        : "اختلاف في اسم/كود الموظف بين قاعدة البيانات والملف."));
            }

            if (exp.StartIso != dbRow.StartAt.ToUniversalTime().ToString("O") ||
                exp.EndIso != dbRow.EndAt.ToUniversalTime().ToString("O"))
            {
                diffs.Add(new ReconciliationDiffItemDto(
                    "time_mismatch", dbRow.WorkDate.ToString("yyyy-MM-dd"), dbRow.LocationName,
                    asgId, $"{dbRow.StartAt:HH:mm}-{dbRow.EndAt:HH:mm}", $"{exp.StartIso}-{exp.EndIso}",
                    "اختلاف في توقيت التكليف."));
            }
        }

        foreach (var (asgId, exp) in expByAsg)
        {
            if (!dbByAsg.ContainsKey(asgId))
            {
                diffs.Add(new ReconciliationDiffItemDto(
                    "extra_in_export", exp.WorkDate, exp.LocationName,
                    asgId, "(غير موجود)", exp.EmployeeName, "صف زائد في الملف غير موجود في القاعدة."));
            }
        }

        var explained = diffs.Count(d => d.DiffType == "post_import_approved_change");
        var unexplained = diffs.Count - explained;

        return new ExportReconciliationDto(
            exportId, sourceVersion, fileName, fileSha256,
            dbRows.Count, exportRows.Count, unexplained, explained, diffs);
    }

    public sealed record ScopedExportRow(
        Guid AssignmentId,
        long Version,
        DateOnly WorkDate,
        string LocationName,
        string EmployeeCode,
        string EmployeeName,
        DateTimeOffset StartAt,
        DateTimeOffset EndAt,
        string Status);

    private sealed record ParsedExportDetailRow(
        string AssignmentId,
        string WorkDate,
        string LocationName,
        string EmployeeCode,
        string EmployeeName,
        string StartIso,
        string EndIso,
        string Status);

    private async Task<List<ScopedExportRow>> LoadScopedExportRowsAsync(
        Guid facilityId,
        HashSet<Guid> allowedLocs,
        Guid? periodId,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        var asgQ = db.Assignments
            .Where(a => a.FacilityId == facilityId
                     && a.CancelledAt == null
                     && a.WorkDate >= from && a.WorkDate <= to
                     && allowedLocs.Contains(a.LocationId));
        if (periodId.HasValue)
            asgQ = asgQ.Where(a => a.PeriodId == periodId.Value);

        var asgs = await asgQ.OrderBy(a => a.WorkDate).ThenBy(a => a.StartAt).ToListAsync(ct);
        var asgIds = asgs.Select(a => a.Id).ToList();
        var ints = await db.EmployeeIntervals
            .Where(i => i.FacilityId == facilityId && i.Kind == "work" && i.SupersededAt == null &&
                        i.AssignmentId != null && asgIds.Contains(i.AssignmentId.Value))
            .ToListAsync(ct);
        var intByAsg = ints.GroupBy(i => i.AssignmentId!.Value).ToDictionary(g => g.Key, g => g.First());
        var attMap = await db.AttendanceRecords
            .Where(a => a.FacilityId == facilityId && ints.Select(i => i.Id).Contains(a.IntervalId))
            .ToDictionaryAsync(a => a.IntervalId, ct);
        var emps = await db.Employees.Where(e => e.FacilityId == facilityId).ToDictionaryAsync(e => e.Id, ct);
        var locs = await db.Locations.Where(l => l.FacilityId == facilityId).ToDictionaryAsync(l => l.Id, ct);

        var result = new List<ScopedExportRow>();
        foreach (var a in asgs)
        {
            if (!intByAsg.TryGetValue(a.Id, out var wi)) continue;
            var emp = emps.GetValueOrDefault(wi.EmployeeId);
            var loc = locs.GetValueOrDefault(a.LocationId);
            var status = attMap.TryGetValue(wi.Id, out var att) ? att.Status : "scheduled";
            result.Add(new ScopedExportRow(
                a.Id, a.Version, a.WorkDate,
                loc?.Name ?? a.LocationNameSnapshot ?? "",
                emp?.Code ?? "",
                emp?.DisplayName ?? "",
                wi.StartAt, wi.EndAt, status));
        }
        return result;
    }

    private static byte[] BuildXlsxWorkbook(List<ScopedExportRow> rows, DateOnly from, DateOnly to, long sourceVersion)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var sheets = wbPart.Workbook.AppendChild(new Sheets());

            // Sheet 1: Arabic RTL Operational Schedule Grid
            var ws1Part = wbPart.AddNewPart<WorksheetPart>();
            var ws1Data = new SheetData();
            var ws1 = new Worksheet(
                new SheetViews(new SheetView { RightToLeft = true, WorkbookViewId = 0 }),
                ws1Data);
            ws1Part.Worksheet = ws1;
            sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(ws1Part), SheetId = 1, Name = "الجدول التشغيلي" });

            var dates = rows.Select(r => r.WorkDate).Distinct().OrderBy(d => d).ToList();
            if (dates.Count == 0) dates.Add(from);

            var hdrRow = new Row { RowIndex = 1 };
            hdrRow.Append(InlineCell("A1", "النقطة"), InlineCell("B1", "الشفت"));
            for (int i = 0; i < dates.Count; i++)
                hdrRow.Append(InlineCell($"{ColLetter(3 + i)}1", dates[i].ToString("yyyy-MM-dd")));
            ws1Data.Append(hdrRow);

            uint rIdx = 2;
            foreach (var grp in rows.GroupBy(r => (r.LocationName, TimeKey: $"{r.StartAt:HH:mm}-{r.EndAt:HH:mm}")))
            {
                var r = new Row { RowIndex = rIdx };
                r.Append(InlineCell($"A{rIdx}", grp.Key.LocationName), InlineCell($"B{rIdx}", grp.Key.TimeKey));
                for (int i = 0; i < dates.Count; i++)
                {
                    var names = string.Join(" / ", grp.Where(x => x.WorkDate == dates[i]).Select(x => $"{x.EmployeeCode} {x.EmployeeName}"));
                    r.Append(InlineCell($"{ColLetter(3 + i)}{rIdx}", string.IsNullOrEmpty(names) ? "-" : names));
                }
                ws1Data.Append(r);
                rIdx++;
            }

            // Totals row
            var totRow = new Row { RowIndex = rIdx };
            totRow.Append(InlineCell($"A{rIdx}", "إجمالي التكليفات"), InlineCell($"B{rIdx}", rows.Count.ToString(CultureInfo.InvariantCulture)));
            ws1Data.Append(totRow);

            // Sheet 2: Stable Details Sheet (used for exact cell-level reconciliation)
            var ws2Part = wbPart.AddNewPart<WorksheetPart>();
            var ws2Data = new SheetData();
            ws2Part.Worksheet = new Worksheet(
                new SheetViews(new SheetView { RightToLeft = true, WorkbookViewId = 0 }),
                ws2Data);
            sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(ws2Part), SheetId = 2, Name = "التفاصيل المعتمدة" });

            var dHdr = new Row { RowIndex = 1 };
            dHdr.Append(
                InlineCell("A1", "AssignmentId"), InlineCell("B1", "WorkDate"), InlineCell("C1", "Location"),
                InlineCell("D1", "EmployeeCode"), InlineCell("E1", "EmployeeName"),
                InlineCell("F1", "StartAtUtc"), InlineCell("G1", "EndAtUtc"), InlineCell("H1", "Status"));
            ws2Data.Append(dHdr);

            uint dIdx = 2;
            foreach (var row in rows)
            {
                var dr = new Row { RowIndex = dIdx };
                dr.Append(
                    InlineCell($"A{dIdx}", row.AssignmentId.ToString()),
                    InlineCell($"B{dIdx}", row.WorkDate.ToString("yyyy-MM-dd")),
                    InlineCell($"C{dIdx}", row.LocationName),
                    InlineCell($"D{dIdx}", row.EmployeeCode),
                    InlineCell($"E{dIdx}", row.EmployeeName),
                    InlineCell($"F{dIdx}", row.StartAt.ToUniversalTime().ToString("O")),
                    InlineCell($"G{dIdx}", row.EndAt.ToUniversalTime().ToString("O")),
                    InlineCell($"H{dIdx}", row.Status));
                ws2Data.Append(dr);
                dIdx++;
            }

            // Sheet 3: Reconciliation Summary
            var ws3Part = wbPart.AddNewPart<WorksheetPart>();
            var ws3Data = new SheetData();
            ws3Part.Worksheet = new Worksheet(
                new SheetViews(new SheetView { RightToLeft = true, WorkbookViewId = 0 }),
                ws3Data);
            sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(ws3Part), SheetId = 3, Name = "ملخص المطابقة" });

            ws3Data.Append(
                new Row(InlineCell("A1", "النطاق الزمني"), InlineCell("B1", $"{from:yyyy-MM-dd} → {to:yyyy-MM-dd}")) { RowIndex = 1 },
                new Row(InlineCell("A2", "نسخة المصدر"), InlineCell("B2", sourceVersion.ToString(CultureInfo.InvariantCulture))) { RowIndex = 2 },
                new Row(InlineCell("A3", "عدد الصفوف المعتمدة"), InlineCell("B3", rows.Count.ToString(CultureInfo.InvariantCulture))) { RowIndex = 3 });

            wbPart.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static List<ParsedExportDetailRow> ReadDetailsSheetFromXlsx(byte[] xlsxBytes)
    {
        var list = new List<ParsedExportDetailRow>();
        using var ms = new MemoryStream(xlsxBytes, writable: false);
        using var doc = SpreadsheetDocument.Open(ms, false);
        var wbPart = doc.WorkbookPart!;
        var sheet = wbPart.Workbook?.Sheets?.Elements<Sheet>()
            .FirstOrDefault(s => s.Name?.Value == "التفاصيل المعتمدة");
        if (sheet == null) return list;

        var wsPart = (WorksheetPart)wbPart.GetPartById(sheet.Id!.Value!);
        var sst = wbPart.SharedStringTablePart?.SharedStringTable;
        var sheetData = wsPart.Worksheet?.GetFirstChild<SheetData>();
        if (sheetData == null) return list;

        foreach (var row in sheetData.Elements<Row>().Skip(1))
        {
            var cells = row.Elements<Cell>().ToList();
            if (cells.Count < 8) continue;
            string Read(int i) => cells[i].DataType?.Value == CellValues.SharedString && sst != null
                ? sst.ChildElements[int.Parse(cells[i].CellValue!.Text)].InnerText
                : cells[i].InlineString?.InnerText ?? cells[i].CellValue?.Text ?? string.Empty;

            list.Add(new ParsedExportDetailRow(Read(0), Read(1), Read(2), Read(3), Read(4), Read(5), Read(6), Read(7)));
        }
        return list;
    }

    /// <summary>
    /// Writes every text value as an explicit InlineString (escaping leading formula characters)
    /// to prevent CSV/Excel formula injection.
    /// </summary>
    private static Cell InlineCell(string cellRef, string text)
    {
        var safe = text ?? string.Empty;
        if (safe.StartsWith('=') || safe.StartsWith('+') || safe.StartsWith('@'))
            safe = "'" + safe;
        return new Cell
        {
            CellReference = cellRef,
            DataType = CellValues.InlineString,
            InlineString = new InlineString(new Text(safe)),
        };
    }

    private static string ColLetter(int colIndex)
    {
        var s = string.Empty;
        while (colIndex > 0)
        {
            colIndex--;
            s = (char)('A' + (colIndex % 26)) + s;
            colIndex /= 26;
        }
        return s;
    }
}
