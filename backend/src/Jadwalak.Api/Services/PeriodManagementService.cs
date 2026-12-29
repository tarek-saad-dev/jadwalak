using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B2 Module B, C & D: Periods, Batch Schedule Editor (Preview + Apply),
/// Coverage & Rest Evaluation, Candidate Ranking, Publish Gate, Published Edits
/// with B1 Swap Invalidation, and Admin Period Locking.
/// </summary>
public sealed class PeriodManagementService(
    JadwalakDbContext db,
    IClock clock,
    IB2FaultInjector faultInjector)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // -------------------------------------------------------------------------
    // Periods List / Create / Detail
    // -------------------------------------------------------------------------
    public async Task<PeriodsListDto> ListPeriodsAsync(
        Account account,
        string? status,
        DateOnly? from,
        DateOnly? to,
        CancellationToken ct)
    {
        IQueryable<SchedulePeriod> q = db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == account.FacilityId);

        // Employees NEVER see drafts (Scenario 02)
        if (account.Role == "employee")
            q = q.Where(p => p.Status != "draft");

        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(p => p.Status == status);
        if (from.HasValue)
            q = q.Where(p => p.EndDate >= from.Value);
        if (to.HasValue)
            q = q.Where(p => p.StartDate <= to.Value);

        var rows = await q.OrderByDescending(p => p.StartDate).ToListAsync(ct);
        return new PeriodsListDto(rows.Select(ToSummary).ToList());
    }

    public async Task<PeriodSummaryDto> CreatePeriodAsync(
        Account actor,
        CreatePeriodDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role != "admin")
            throw new ApiProblemException(403, "FORBIDDEN", "إنشاء الفترات متاح للمدير فقط.");

        if (string.IsNullOrWhiteSpace(input.Name) ||
            !DateOnly.TryParse(input.StartDate, out var startDate) ||
            !DateOnly.TryParse(input.EndDate, out var endDate) ||
            endDate < startDate)
        {
            throw new ApiProblemException(422, "INVALID_INPUT", "بيانات الفترة أو التواريخ غير صالحة.");
        }

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", "/v1/periods", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);

            // Prevent overlapping periods (draft, published, or locked) in same facility
            var overlaps = await db.SchedulePeriods.AsNoTracking()
                .AnyAsync(p => p.FacilityId == actor.FacilityId &&
                               p.StartDate <= endDate && p.EndDate >= startDate, ct);
            if (overlaps)
                throw new ApiProblemException(409, "PERIOD_OVERLAP", "تتداخل الفترة المطلوبة مع فترة أخرى قائمة لنفس المجمع.");

            var latestPolicy = await db.PolicyVersions.AsNoTracking()
                .Where(pv => pv.FacilityId == actor.FacilityId)
                .OrderByDescending(pv => pv.EffectiveFrom)
                .FirstOrDefaultAsync(ct);

            var period = new SchedulePeriod
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                Name = input.Name.Trim(),
                StartDate = startDate,
                EndDate = endDate,
                Status = "draft",
                Version = 1,
                PolicyVersionId = latestPolicy?.Id,
            };
            db.SchedulePeriods.Add(period);
            await db.SaveChangesAsync(ct);

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "schedule_period",
                SubjectId = period.Id,
                Action = "period_created",
                AfterJson = JsonSerializer.Serialize(new { period.Name, startDate, endDate }, JsonOpts),
                CorrelationId = traceId,
                At = clock.UtcNow,
            });
            await db.SaveChangesAsync(ct);

            return ToSummary(period);
        }, ct);
    }

    public async Task<PeriodDetailDto> GetPeriodDetailAsync(Account actor, Guid periodId, CancellationToken ct)
    {
        var period = await db.SchedulePeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

        // Employees cannot access drafts (Scenario 02)
        if (actor.Role == "employee" && period.Status == "draft")
            throw new ApiProblemException(403, "FORBIDDEN", "لا يمكن عرض المسودة للمنقذ.");

        var activeLocs = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId && l.IsActive)
            .OrderBy(l => l.SortOrder)
            .ToListAsync(ct);

        var allLocsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var scopedLocIds = await GetScopedLocationIdsAsync(actor, ct);
        var missingScope = activeLocs.Where(l => !scopedLocIds.Contains(l.Id)).Select(l => l.Id).ToList();
        var canPublishScope = actor.Role == "admin" || (actor.Role == "supervisor" && missingScope.Count == 0);

        var assignmentsQuery = db.Assignments.AsNoTracking()
            .Where(a => a.PeriodId == period.Id && a.CancelledAt == null);

        if (actor.Role == "supervisor")
            assignmentsQuery = assignmentsQuery.Where(a => scopedLocIds.Contains(a.LocationId));

        var assignments = await assignmentsQuery.OrderBy(a => a.WorkDate).ThenBy(a => a.StartAt).ToListAsync(ct);
        var asgIds = assignments.Select(a => a.Id).ToList();

        var workIntervals = asgIds.Count == 0
            ? new Dictionary<Guid, EmployeeInterval>()
            : await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null && i.Kind == "work")
                .ToDictionaryAsync(i => i.AssignmentId!.Value, ct);

        // Employee only sees their own slots in published/locked archive
        if (actor.Role == "employee")
        {
            assignments = assignments
                .Where(a => workIntervals.TryGetValue(a.Id, out var iv) && iv.EmployeeId == actor.EmployeeId)
                .ToList();
        }

        var empsById = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(e => e.Id, ct);

        var asgDtos = new List<PeriodAssignmentDto>();
        foreach (var a in assignments)
        {
            if (!workIntervals.TryGetValue(a.Id, out var iv)) continue;
            var empName = empsById.TryGetValue(iv.EmployeeId, out var emp) ? emp.DisplayName : string.Empty;
            var locName = a.LocationNameSnapshot ?? (allLocsById.TryGetValue(a.LocationId, out var loc) ? loc.Name : string.Empty);
            asgDtos.Add(new PeriodAssignmentDto(
                a.Id, a.Version, a.LocationId, locName, iv.EmployeeId, empName,
                a.WorkDate.ToString("yyyy-MM-dd"), a.StartAt, a.EndAt, a.IsCustom, a.TemplateId));
        }

        var (pStartUtc, _) = CoverageEngine.CairoDayBoundsUtc(period.StartDate);
        var (_, pEndUtc) = CoverageEngine.CairoDayBoundsUtc(period.EndDate);

        var restQuery = db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null && i.Kind == "rest" &&
                        i.StartAt < pEndUtc && i.EndAt > pStartUtc);
        if (actor.Role == "employee" && actor.EmployeeId.HasValue)
            restQuery = restQuery.Where(i => i.EmployeeId == actor.EmployeeId.Value);

        var restRows = await restQuery.OrderBy(i => i.StartAt).ToListAsync(ct);
        var restDtos = restRows.Select(r => new PeriodRestDto(
            r.Id, r.EmployeeId,
            empsById.TryGetValue(r.EmployeeId, out var emp) ? emp.DisplayName : string.Empty,
            CoverageEngine.UtcToCairoDate(r.StartAt).ToString("yyyy-MM-dd"),
            r.StartAt, r.EndAt)).ToList();

        var winQuery = db.CoverageWindows.AsNoTracking()
            .Where(w => w.FacilityId == actor.FacilityId && w.WorkDate >= period.StartDate && w.WorkDate <= period.EndDate);
        if (actor.Role == "supervisor")
            winQuery = winQuery.Where(w => scopedLocIds.Contains(w.LocationId));
        var windows = actor.Role == "employee"
            ? []
            : await winQuery.OrderBy(w => w.WorkDate).ThenBy(w => w.StartAt).ToListAsync(ct);

        var winDtos = windows.Select(w => new CoverageWindowDto(
            w.Id, w.LocationId,
            allLocsById.TryGetValue(w.LocationId, out var loc) ? loc.Name : string.Empty,
            w.WorkDate.ToString("yyyy-MM-dd"), w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen)).ToList();

        var coverage = actor.Role == "employee"
            ? new CoverageSnapshotDto(0, false, [], [], [])
            : await ComputePeriodCoverageAsync(period, scopedLocIds, null, null, null, null, ct);

        return new PeriodDetailDto(ToSummary(period), canPublishScope, missingScope, asgDtos, restDtos, winDtos, coverage);
    }

    // -------------------------------------------------------------------------
    // GET /v1/periods/{id}/candidates
    // -------------------------------------------------------------------------
    public async Task<PeriodCandidatesResponseDto> GetPeriodCandidatesAsync(
        Account actor,
        Guid periodId,
        Guid locationId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        Guid? excludeAssignmentId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "عرض المرشحين متاح للمشرف أو المدير فقط.");

        var scopedLocIds = await GetScopedLocationIdsAsync(actor, ct);
        if (!scopedLocIds.Contains(locationId))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المطلوبة خارج نطاق صلاحياتك.");

        var period = await db.SchedulePeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

        if (endAt <= startAt)
            throw new ApiProblemException(422, "INVALID_INPUT", "وقت النهاية يجب أن يكون بعد وقت البداية.");

        var startUtc = startAt.ToUniversalTime();
        var endUtc = endAt.ToUniversalTime();

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId && e.IsActive)
            .OrderBy(e => e.Code)
            .ToListAsync(ct);

        var quals = await db.EmployeeQualifications.AsNoTracking()
            .Where(q => q.LocationId == locationId)
            .ToListAsync(ct);
        var qualsByEmp = quals.ToDictionary(q => q.EmployeeId);

        var overlappingIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == actor.FacilityId &&
                        i.SupersededAt == null &&
                        i.StartAt < endUtc && i.EndAt > startUtc &&
                        (!excludeAssignmentId.HasValue || i.AssignmentId != excludeAssignmentId.Value))
            .ToListAsync(ct);

        var items = new List<PeriodCandidateItemDto>();
        foreach (var emp in employees)
        {
            string? reason = null;
            if (!qualsByEmp.TryGetValue(emp.Id, out var q) ||
                q.ValidFrom > startUtc ||
                (q.ValidTo.HasValue && q.ValidTo.Value < endUtc))
            {
                reason = "غير مؤهل لهذه النقطة خلال كامل وقت الوردية.";
            }
            else
            {
                var conflict = overlappingIntervals.FirstOrDefault(i => i.EmployeeId == emp.Id);
                if (conflict is not null)
                {
                    reason = conflict.Kind switch
                    {
                        "rest" => "لديه يوم راحة في هذا التوقيت.",
                        "leave" or "sick" => "لديه إجازة أو غياب مسجل في هذا التوقيت.",
                        _ => "لديه وردية متداخلة في هذا التوقيت.",
                    };
                }
            }

            items.Add(new PeriodCandidateItemDto(emp.Id, emp.Code, emp.DisplayName, reason is null, reason));
        }

        // Qualified/eligible candidates first, then ineligible
        items = items.OrderByDescending(x => x.Eligible).ThenBy(x => x.Code).ToList();
        return new PeriodCandidatesResponseDto(period.Id, locationId, startUtc, endUtc, items);
    }

    // -------------------------------------------------------------------------
    // GET /v1/coverage?periodId=&date=&locationId=
    // -------------------------------------------------------------------------
    public async Task<CoverageReportDto> GetCoverageReportAsync(
        Account actor,
        Guid periodId,
        DateOnly? date,
        Guid? locationId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تقرير التغطية متاح للمشرف أو المدير فقط.");

        var period = await db.SchedulePeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

        var scopedLocIds = await GetScopedLocationIdsAsync(actor, ct);
        if (locationId.HasValue && !scopedLocIds.Contains(locationId.Value))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المطلوبة خارج نطاق صلاحياتك.");

        var filterLocs = locationId.HasValue ? new HashSet<Guid> { locationId.Value } : scopedLocIds;
        var snap = await ComputePeriodCoverageAsync(period, filterLocs, date, null, null, null, ct);
        return new CoverageReportDto(period.Id, period.Version, period.Status, snap);
    }

    // -------------------------------------------------------------------------
    // POST /v1/periods/{id}/changes (Preview + Apply Batch)
    // -------------------------------------------------------------------------
    public async Task<PeriodChangeResultDto> ApplyPeriodChangesAsync(
        Account actor,
        Guid periodId,
        PeriodChangesRequestDto input,
        Guid? idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تعديل الجدول متاح للمشرف أو المدير فقط.");

        if (input.Changes is null || input.Changes.Count == 0)
            throw new ApiProblemException(422, "INVALID_INPUT", "قائمة التغييرات لا يمكن أن تكون فارغة.");

        if (input.PreviewOnly)
        {
            return await EvaluateOrApplyChangesInternalAsync(actor, periodId, input, traceId, apply: false, ct);
        }

        if (!idempotencyKey.HasValue)
            throw new ApiProblemException(400, "INVALID_INPUT", "ترويسة Idempotency-Key مطلوبة بصيغة UUID صحيحة عند الحفظ.");

        return await ExecuteIdempotentAsync(
            actor,
            idempotencyKey.Value,
            "POST",
            $"/v1/periods/{periodId}/changes",
            input,
            () => EvaluateOrApplyChangesInternalAsync(actor, periodId, input, traceId, apply: true, ct),
            ct);
    }

    private async Task<PeriodChangeResultDto> EvaluateOrApplyChangesInternalAsync(
        Account actor,
        Guid periodId,
        PeriodChangesRequestDto input,
        string traceId,
        bool apply,
        CancellationToken ct)
    {
        if (apply)
            await LockFacilityAsync(actor.FacilityId, ct);

        var period = await db.SchedulePeriods
            .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

        if (period.Status == "locked")
            throw new ApiProblemException(409, "PERIOD_LOCKED", "الفترة مقفلة ولا يُسمح بأي تعديل عليها.", period.Version);

        if (period.Version != input.ExpectedVersion)
            throw new ApiProblemException(409, "STALE_VERSION", "تم تعديل الفترة من جلسة أخرى؛ يرجى التحديث والمراجعة قبل الحفظ.", period.Version);

        if (period.Status == "published" && string.IsNullOrWhiteSpace(input.Reason))
            throw new ApiProblemException(422, "REASON_REQUIRED", "تعديل جدول منشور يتطلب إدخال سبب التعديل.");

        var now = clock.UtcNow;
        var scopedLocIds = await GetScopedLocationIdsAsync(actor, ct);
        var allLocations = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);
        var allEmployees = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(e => e.Id, ct);
        var allQuals = await db.EmployeeQualifications.AsNoTracking().ToListAsync(ct);
        var allLockedPeriods = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == actor.FacilityId && p.Status == "locked")
            .ToListAsync(ct);

        // Load existing assignments, intervals, coverage windows for simulation
        var existingAssignments = await db.Assignments
            .Where(a => a.PeriodId == period.Id && a.CancelledAt == null)
            .ToListAsync(ct);
        var asgById = existingAssignments.ToDictionary(a => a.Id);

        var existingIntervals = await db.EmployeeIntervals
            .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null)
            .ToListAsync(ct);

        var existingWindows = await db.CoverageWindows
            .Where(w => w.FacilityId == actor.FacilityId && w.WorkDate >= period.StartDate && w.WorkDate <= period.EndDate)
            .ToListAsync(ct);

        var coverageBefore = await ComputePeriodCoverageAsync(period, scopedLocIds, null, null, null, null, ct);

        // Expand copyDayPattern items into concrete addAssignment / upsertCoverageWindow operations
        var expandedOps = ExpandChanges(input.Changes, existingAssignments, existingIntervals, existingWindows, period, scopedLocIds);

        // Simulated state (for full batch validation before writing anything!)
        var simAssignments = existingAssignments.Select(a => new SimAssignment(
            a.Id, a.LocationId, a.WorkDate, a.StartAt, a.EndAt, a.IsCustom, a.TemplateId, a.Version, IsNew: false)).ToDictionary(x => x.Id);

        var simIntervals = existingIntervals.Select(i => new SimInterval(
            i.Id, i.EmployeeId, i.Kind, i.StartAt, i.EndAt, i.AssignmentId, IsRemoved: false, IsNew: false)).ToList();

        var simWindows = existingWindows.Select(w => new SimWindow(
            w.Id, w.LocationId, w.WorkDate, w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen, IsRemoved: false, IsNew: false)).ToList();

        var blockingIssues = new List<string>();
        var warnings = new List<string>();
        var touchedAssignmentIds = new HashSet<Guid>();
        var affectedEmployeeIds = new HashSet<Guid>();
        var modifiedSwapTriggerAssignments = new HashSet<Guid>();

        foreach (var op in expandedOps)
        {
            var opName = op.Op?.Trim() ?? string.Empty;
            switch (opName)
            {
                case "addAssignment":
                {
                    if (!op.LocationId.HasValue || !op.EmployeeId.HasValue || !op.StartAt.HasValue || !op.EndAt.HasValue)
                    {
                        blockingIssues.Add("عملية إضافة وردية ناقصة البيانات (النقطة، الموظف، البداية، النهاية).");
                        continue;
                    }
                    if (!scopedLocIds.Contains(op.LocationId.Value))
                        throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المختارة خارج نطاق صلاحياتك.");

                    var sUtc = op.StartAt.Value.ToUniversalTime();
                    var eUtc = op.EndAt.Value.ToUniversalTime();
                    if (eUtc <= sUtc)
                    {
                        blockingIssues.Add("وقت نهاية الوردية يجب أن يكون بعد وقت البداية.");
                        continue;
                    }
                    var wDate = CoverageEngine.UtcToCairoDate(sUtc);
                    if (wDate < period.StartDate || wDate > period.EndDate)
                    {
                        blockingIssues.Add($"تاريخ الوردية ({wDate:yyyy-MM-dd}) يقع خارج حدود الفترة.");
                        continue;
                    }
                    if (period.Status == "published" && sUtc <= now)
                    {
                        blockingIssues.Add("لا يمكن إضافة وردية في الماضي أو بعد بدايتها في جدول منشور.");
                        continue;
                    }
                    EnsureNotTouchingLockedPeriod(allLockedPeriods, sUtc, eUtc);

                    if (!allEmployees.TryGetValue(op.EmployeeId.Value, out var emp) || !emp.IsActive)
                    {
                        blockingIssues.Add("الموظف غير موجود أو غير نشط.");
                        continue;
                    }
                    if (!IsQualifiedForFullShift(allQuals, emp.Id, op.LocationId.Value, sUtc, eUtc))
                    {
                        blockingIssues.Add($"الموظف {emp.DisplayName} غير مؤهل للنقطة طوال وقت الوردية.");
                        continue;
                    }

                    var newAsgId = Guid.NewGuid();
                    simAssignments[newAsgId] = new SimAssignment(
                        newAsgId, op.LocationId.Value, wDate, sUtc, eUtc, op.IsCustom ?? (op.TemplateId is null), op.TemplateId, 1, IsNew: true);
                    simIntervals.Add(new SimInterval(Guid.NewGuid(), emp.Id, "work", sUtc, eUtc, newAsgId, IsRemoved: false, IsNew: true));
                    affectedEmployeeIds.Add(emp.Id);
                    break;
                }
                case "updateAssignment":
                {
                    if (!op.AssignmentId.HasValue || !simAssignments.TryGetValue(op.AssignmentId.Value, out var curAsg))
                    {
                        blockingIssues.Add("التكليف المطلوب تعديله غير موجود في هذه الفترة.");
                        continue;
                    }
                    if (op.ExpectedAssignmentVersion.HasValue && curAsg.Version != op.ExpectedAssignmentVersion.Value)
                        throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة التكليف في عملية أخرى.", curAsg.Version);

                    if (!scopedLocIds.Contains(curAsg.LocationId))
                        throw new ApiProblemException(403, "OUT_OF_SCOPE", "التكليف الأصلي خارج نطاق صلاحياتك.");

                    var targetLocId = op.LocationId ?? curAsg.LocationId;
                    if (!scopedLocIds.Contains(targetLocId))
                        throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة الوجهة خارج نطاق صلاحياتك.");

                    var sUtc = (op.StartAt ?? curAsg.StartAt).ToUniversalTime();
                    var eUtc = (op.EndAt ?? curAsg.EndAt).ToUniversalTime();
                    if (eUtc <= sUtc)
                    {
                        blockingIssues.Add("وقت نهاية الوردية يجب أن يكون بعد وقت البداية.");
                        continue;
                    }
                    if (period.Status == "published" && (curAsg.StartAt <= now || sUtc <= now))
                    {
                        blockingIssues.Add("لا يمكن تعديل وردية ماضية أو بدأت بالفعل.");
                        continue;
                    }
                    EnsureNotTouchingLockedPeriod(allLockedPeriods, sUtc, eUtc);

                    var curWork = simIntervals.FirstOrDefault(i => !i.IsRemoved && i.AssignmentId == curAsg.Id && i.Kind == "work");
                    var newEmpId = op.EmployeeId ?? curWork?.EmployeeId ?? Guid.Empty;
                    if (!allEmployees.TryGetValue(newEmpId, out var emp) || !emp.IsActive)
                    {
                        blockingIssues.Add("الموظف البديل غير موجود أو غير نشط.");
                        continue;
                    }
                    if (!IsQualifiedForFullShift(allQuals, emp.Id, targetLocId, sUtc, eUtc))
                    {
                        blockingIssues.Add($"الموظف {emp.DisplayName} غير مؤهل للنقطة طوال وقت الوردية.");
                        continue;
                    }

                    if (curWork is not null)
                    {
                        curWork.IsRemoved = true;
                        affectedEmployeeIds.Add(curWork.EmployeeId);
                    }
                    var wDate = CoverageEngine.UtcToCairoDate(sUtc);
                    simAssignments[curAsg.Id] = curAsg with
                    {
                        LocationId = targetLocId,
                        WorkDate = wDate,
                        StartAt = sUtc,
                        EndAt = eUtc,
                        IsCustom = op.IsCustom ?? curAsg.IsCustom,
                        TemplateId = op.TemplateId ?? curAsg.TemplateId,
                    };
                    simIntervals.Add(new SimInterval(Guid.NewGuid(), emp.Id, "work", sUtc, eUtc, curAsg.Id, IsRemoved: false, IsNew: true));
                    touchedAssignmentIds.Add(curAsg.Id);
                    modifiedSwapTriggerAssignments.Add(curAsg.Id);
                    affectedEmployeeIds.Add(emp.Id);
                    break;
                }
                case "cancelAssignment":
                {
                    if (!op.AssignmentId.HasValue || !simAssignments.TryGetValue(op.AssignmentId.Value, out var curAsg))
                    {
                        blockingIssues.Add("التكليف المطلوب إلغاؤه غير موجود في هذه الفترة.");
                        continue;
                    }
                    if (op.ExpectedAssignmentVersion.HasValue && curAsg.Version != op.ExpectedAssignmentVersion.Value)
                        throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة التكليف في عملية أخرى.", curAsg.Version);
                    if (!scopedLocIds.Contains(curAsg.LocationId))
                        throw new ApiProblemException(403, "OUT_OF_SCOPE", "التكليف خارج نطاق صلاحياتك.");
                    if (period.Status == "published" && curAsg.StartAt <= now)
                    {
                        blockingIssues.Add("لا يمكن إلغاء وردية ماضية أو بدأت بالفعل.");
                        continue;
                    }

                    var curWork = simIntervals.FirstOrDefault(i => !i.IsRemoved && i.AssignmentId == curAsg.Id && i.Kind == "work");
                    if (curWork is not null)
                    {
                        curWork.IsRemoved = true;
                        affectedEmployeeIds.Add(curWork.EmployeeId);
                    }
                    simAssignments.Remove(curAsg.Id);
                    touchedAssignmentIds.Add(curAsg.Id);
                    modifiedSwapTriggerAssignments.Add(curAsg.Id);
                    break;
                }
                case "addRest":
                {
                    if (!op.EmployeeId.HasValue || string.IsNullOrWhiteSpace(op.WorkDate) || !DateOnly.TryParse(op.WorkDate, out var rd))
                    {
                        blockingIssues.Add("إضافة راحة تتطلب الموظف وتاريخ اليوم.");
                        continue;
                    }
                    if (rd < period.StartDate || rd > period.EndDate)
                    {
                        blockingIssues.Add($"تاريخ الراحة ({rd:yyyy-MM-dd}) خارج حدود الفترة.");
                        continue;
                    }
                    var (rStart, rEnd) = CoverageEngine.CairoDayBoundsUtc(rd);
                    EnsureNotTouchingLockedPeriod(allLockedPeriods, rStart, rEnd);
                    if (period.Status == "published" && rStart <= now)
                    {
                        blockingIssues.Add("لا يمكن إضافة راحة ليوم ماضٍ أو بدأ بالفعل.");
                        continue;
                    }
                    simIntervals.Add(new SimInterval(Guid.NewGuid(), op.EmployeeId.Value, "rest", rStart, rEnd, null, IsRemoved: false, IsNew: true));
                    affectedEmployeeIds.Add(op.EmployeeId.Value);
                    break;
                }
                case "removeRest":
                {
                    if (!op.EmployeeId.HasValue || string.IsNullOrWhiteSpace(op.WorkDate) || !DateOnly.TryParse(op.WorkDate, out var rd))
                    {
                        blockingIssues.Add("إزالة الراحة تتطلب الموظف وتاريخ اليوم.");
                        continue;
                    }
                    var (rStart, rEnd) = CoverageEngine.CairoDayBoundsUtc(rd);
                    EnsureNotTouchingLockedPeriod(allLockedPeriods, rStart, rEnd);
                    var existingRest = simIntervals.FirstOrDefault(i =>
                        !i.IsRemoved && i.EmployeeId == op.EmployeeId.Value && i.Kind == "rest" &&
                        CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, rStart, rEnd));
                    if (existingRest is not null)
                    {
                        existingRest.IsRemoved = true;
                        affectedEmployeeIds.Add(op.EmployeeId.Value);
                    }
                    break;
                }
                case "upsertCoverageWindow":
                {
                    if (!op.LocationId.HasValue || !op.StartAt.HasValue || !op.EndAt.HasValue)
                    {
                        blockingIssues.Add("نافذة الاحتياج تتطلب النقطة ووقت البداية والنهاية.");
                        continue;
                    }
                    if (!scopedLocIds.Contains(op.LocationId.Value))
                        throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة خارج نطاق صلاحياتك.");

                    var sUtc = op.StartAt.Value.ToUniversalTime();
                    var eUtc = op.EndAt.Value.ToUniversalTime();
                    if (eUtc <= sUtc)
                    {
                        blockingIssues.Add("وقت نهاية نافذة الاحتياج يجب أن يكون بعد وقت البداية.");
                        continue;
                    }
                    var wDate = !string.IsNullOrWhiteSpace(op.WorkDate) && DateOnly.TryParse(op.WorkDate, out var parsedDate)
                        ? parsedDate
                        : CoverageEngine.UtcToCairoDate(sUtc);
                    if (wDate < period.StartDate || wDate > period.EndDate)
                    {
                        blockingIssues.Add($"تاريخ نافذة الاحتياج ({wDate:yyyy-MM-dd}) خارج حدود الفترة.");
                        continue;
                    }
                    var reqCount = op.RequiredCount ?? 1;
                    if (reqCount < 0)
                    {
                        blockingIssues.Add("العدد المطلوب في نافذة الاحتياج لا يمكن أن يكون سالبًا.");
                        continue;
                    }
                    var isOpen = op.IsOpen ?? true;
                    // Replace any exact matching window or check overlap
                    var exact = simWindows.FirstOrDefault(w => !w.IsRemoved && w.LocationId == op.LocationId.Value && w.StartAt == sUtc && w.EndAt == eUtc);
                    if (exact is not null)
                    {
                        exact.IsRemoved = true;
                    }
                    simWindows.Add(new SimWindow(Guid.NewGuid(), op.LocationId.Value, wDate, sUtc, eUtc, isOpen ? reqCount : 0, isOpen, IsRemoved: false, IsNew: true));
                    break;
                }
                case "removeCoverageWindow":
                {
                    if (!op.CoverageWindowId.HasValue)
                    {
                        blockingIssues.Add("معرف نافذة الاحتياج مطلوب للحذف.");
                        continue;
                    }
                    var w = simWindows.FirstOrDefault(x => !x.IsRemoved && x.Id == op.CoverageWindowId.Value);
                    if (w is not null)
                    {
                        if (!scopedLocIds.Contains(w.LocationId))
                            throw new ApiProblemException(403, "OUT_OF_SCOPE", "نافذة الاحتياج خارج نطاق صلاحياتك.");
                        w.IsRemoved = true;
                    }
                    break;
                }
                default:
                    blockingIssues.Add($"عملية غير معروفة: {opName}");
                    break;
            }
        }

        // Validate final simulated intervals for overlaps (each active employee)
        var finalIntervals = simIntervals.Where(i => !i.IsRemoved).ToList();
        foreach (var group in finalIntervals.GroupBy(i => i.EmployeeId))
        {
            var ordered = group.OrderBy(i => i.StartAt).ToList();
            for (var i = 0; i < ordered.Count - 1; i++)
            {
                if (CoverageEngine.IntervalsOverlap(ordered[i].StartAt, ordered[i].EndAt, ordered[i + 1].StartAt, ordered[i + 1].EndAt))
                {
                    var empName = allEmployees.TryGetValue(group.Key, out var emp) ? emp.DisplayName : group.Key.ToString();
                    blockingIssues.Add($"تداخل زمني للموظف {empName} بين ({ordered[i].Kind}) و({ordered[i + 1].Kind}).");
                }
            }
        }

        // Validate final simulated coverage windows for overlaps on same location
        var finalWindows = simWindows.Where(w => !w.IsRemoved).ToList();
        foreach (var group in finalWindows.GroupBy(w => w.LocationId))
        {
            var ordered = group.OrderBy(w => w.StartAt).ToList();
            for (var i = 0; i < ordered.Count - 1; i++)
            {
                if (CoverageEngine.IntervalsOverlap(ordered[i].StartAt, ordered[i].EndAt, ordered[i + 1].StartAt, ordered[i + 1].EndAt))
                {
                    var locName = allLocations.TryGetValue(group.Key, out var l) ? l.Name : group.Key.ToString();
                    blockingIssues.Add($"تداخل بين نافذتي احتياج في نقطة {locName}.");
                }
            }
        }

        // Compute coverageAfter from simulated state
        var simWorkSlices = finalIntervals
            .Where(i => i.Kind == "work" && i.AssignmentId.HasValue && simAssignments.ContainsKey(i.AssignmentId.Value))
            .Select(i => new WorkIntervalSlice(i.EmployeeId, simAssignments[i.AssignmentId!.Value].LocationId, i.StartAt, i.EndAt))
            .ToList();

        var simWindowModels = finalWindows.Select(w => new CoverageWindow
        {
            Id = w.Id,
            FacilityId = actor.FacilityId,
            LocationId = w.LocationId,
            PeriodId = period.Id,
            WorkDate = w.WorkDate,
            StartAt = w.StartAt,
            EndAt = w.EndAt,
            RequiredCount = w.RequiredCount,
            IsOpen = w.IsOpen,
        }).ToList();

        var simAllIntervalTuples = finalIntervals.Select(i => (i.EmployeeId, i.Kind, i.StartAt, i.EndAt)).ToList();

        var coverageAfter = await ComputePeriodCoverageAsync(
            period, scopedLocIds, null, simWindowModels, simWorkSlices, simAllIntervalTuples, ct);

        // For published periods: forbid creating or increasing deficit in any segment!
        if (period.Status == "published")
        {
            var beforeByLocDate = coverageBefore.Segments
                .GroupBy(s => (s.LocationId, s.WorkDate))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.DeficitPersonMinutes));

            foreach (var g in coverageAfter.Segments.GroupBy(s => (s.LocationId, s.WorkDate)))
            {
                var afterDef = g.Sum(x => x.DeficitPersonMinutes);
                var beforeDef = beforeByLocDate.TryGetValue(g.Key, out var b) ? b : 0;
                if (afterDef > beforeDef)
                {
                    blockingIssues.Add($"التعديل يسبب عجزًا جديدًا أو يزيد العجز ({beforeDef} ← {afterDef} دقيقة عجز لمنقذ) في يوم {g.Key.WorkDate}.");
                }
            }
        }

        // Identify affected open B1 swaps (ONLY swaps referencing modified/cancelled assignments!)
        var affectedSwaps = modifiedSwapTriggerAssignments.Count == 0
            ? []
            : await db.SwapRequests
                .Where(s => s.FacilityId == actor.FacilityId &&
                            (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                            (modifiedSwapTriggerAssignments.Contains(s.SourceAssignmentId) ||
                             modifiedSwapTriggerAssignments.Contains(s.TargetAssignmentId)))
                .ToListAsync(ct);

        var affectedSwapIds = affectedSwaps.Select(s => s.Id).ToList();
        if (affectedSwapIds.Count > 0)
            warnings.Add($"سيتم إبطال {affectedSwapIds.Count} طلب تبديل مفتوح مرتبط بالخانات المعدّلة وتحرير الحجوزات.");

        foreach (var rw in coverageAfter.RestWarnings)
            warnings.Add(rw.MessageAr);

        var canApply = blockingIssues.Count == 0;
        var canPublish = canApply && !coverageAfter.HasMissingConfig && coverageAfter.TotalDeficitPersonMinutes == 0;

        if (!apply)
        {
            return new PeriodChangeResultDto(
                period.Id, period.Version, Applied: false, canApply, canPublish,
                blockingIssues, warnings, coverageBefore, coverageAfter, affectedSwapIds);
        }

        if (!canApply)
        {
            throw new ApiProblemException(422, "VALIDATION_FAILED", string.Join(" | ", blockingIssues));
        }

        // --- APPLY ATOMICALLY INSIDE TRANSACTION ---
        var didFirstWrite = false;
        void TriggerFaultHookOnce()
        {
            if (didFirstWrite) return;
            didFirstWrite = true;
            faultInjector.AfterFirstPeriodBatchChange(period.Id);
        }

        // 1. Supersede removed intervals FIRST (required for PostgreSQL GiST exclusion constraints!)
        var removedIds = simIntervals.Where(i => i.IsRemoved && !i.IsNew).Select(i => i.Id).ToHashSet();
        if (removedIds.Count > 0)
        {
            foreach (var iv in existingIntervals.Where(i => removedIds.Contains(i.Id)))
                iv.SupersededAt = now;
            await db.SaveChangesAsync(ct);
            TriggerFaultHookOnce();
        }

        // 2. Soft-cancel removed assignments & update modified assignments & insert new assignments
        foreach (var existing in existingAssignments)
        {
            if (!simAssignments.TryGetValue(existing.Id, out var updated))
            {
                existing.CancelledAt = now;
                existing.Version += 1;
            }
            else if (touchedAssignmentIds.Contains(existing.Id))
            {
                existing.LocationId = updated.LocationId;
                existing.WorkDate = updated.WorkDate;
                existing.StartAt = updated.StartAt;
                existing.EndAt = updated.EndAt;
                existing.IsCustom = updated.IsCustom;
                existing.TemplateId = updated.TemplateId;
                existing.LocationNameSnapshot = allLocations[updated.LocationId].Name;
                existing.Version += 1;
            }
        }

        foreach (var sa in simAssignments.Values.Where(x => x.IsNew))
        {
            db.Assignments.Add(new Assignment
            {
                Id = sa.Id,
                FacilityId = actor.FacilityId,
                PeriodId = period.Id,
                LocationId = sa.LocationId,
                TemplateId = sa.TemplateId,
                WorkDate = sa.WorkDate,
                StartAt = sa.StartAt,
                EndAt = sa.EndAt,
                IsCustom = sa.IsCustom,
                Version = 1,
                Origin = "b2_editor",
                LocationNameSnapshot = allLocations[sa.LocationId].Name,
            });
        }
        await db.SaveChangesAsync(ct);
        TriggerFaultHookOnce();

        // 3. Insert new intervals
        foreach (var ni in simIntervals.Where(i => i.IsNew && !i.IsRemoved))
        {
            db.EmployeeIntervals.Add(new EmployeeInterval
            {
                Id = ni.Id,
                FacilityId = actor.FacilityId,
                EmployeeId = ni.EmployeeId,
                Kind = ni.Kind,
                StartAt = ni.StartAt,
                EndAt = ni.EndAt,
                AssignmentId = ni.AssignmentId,
                Source = "b2_editor",
            });
        }

        // 4. Coverage windows remove & insert
        var removedWinIds = simWindows.Where(w => w.IsRemoved && !w.IsNew).Select(w => w.Id).ToHashSet();
        if (removedWinIds.Count > 0)
        {
            db.CoverageWindows.RemoveRange(existingWindows.Where(w => removedWinIds.Contains(w.Id)));
            await db.SaveChangesAsync(ct);
            TriggerFaultHookOnce();
        }
        foreach (var nw in simWindows.Where(w => w.IsNew && !w.IsRemoved))
        {
            db.CoverageWindows.Add(new CoverageWindow
            {
                Id = nw.Id,
                FacilityId = actor.FacilityId,
                LocationId = nw.LocationId,
                PeriodId = period.Id,
                WorkDate = nw.WorkDate,
                StartAt = nw.StartAt,
                EndAt = nw.EndAt,
                RequiredCount = nw.RequiredCount,
                IsOpen = nw.IsOpen,
            });
        }

        // 5. Invalidate affected B1 swaps & release their SwapHolds
        var bumpAccountIds = new HashSet<Guid> { actor.Id };
        if (affectedSwaps.Count > 0)
        {
            var swapIds = affectedSwaps.Select(s => s.Id).ToList();
            var holds = await db.SwapHolds.Where(h => swapIds.Contains(h.SwapRequestId)).ToListAsync(ct);
            db.SwapHolds.RemoveRange(holds);

            var partyEmpIds = affectedSwaps.SelectMany(s => new[] { s.RequesterEmployeeId, s.CounterpartEmployeeId }).Distinct().ToList();
            var partyAccounts = await db.Accounts.AsNoTracking()
                .Where(a => a.EmployeeId != null && partyEmpIds.Contains(a.EmployeeId.Value))
                .ToDictionaryAsync(a => a.EmployeeId!.Value, ct);

            foreach (var sw in affectedSwaps)
            {
                sw.Status = "invalidated";
                sw.Version += 1;
                sw.Reason = "تم تعديل إحدى الورديات المرتبطة بالطلب من جدول المشرف.";
                db.RequestEvents.Add(new RequestEvent
                {
                    Id = Guid.NewGuid(),
                    SwapRequestId = sw.Id,
                    Transition = "invalidated",
                    ActorAccountId = actor.Id,
                    Version = sw.Version,
                    Reason = sw.Reason,
                    At = now,
                });

                foreach (var partyEmpId in new[] { sw.RequesterEmployeeId, sw.CounterpartEmployeeId }.Distinct())
                {
                    if (!partyAccounts.TryGetValue(partyEmpId, out var pAcc)) continue;
                    bumpAccountIds.Add(pAcc.Id);
                    AddNotificationAndOutbox(
                        actor.FacilityId, pAcc.Id, "swap_invalidated", sw.Id, null, sw.Version,
                        "تم إبطال طلب التبديل", sw.Reason, now);
                }
            }
        }

        // 5b. B3 consistency: invalidate any pending leave requests referencing modified/cancelled assignments (Scenario 10 & 16)
        if (modifiedSwapTriggerAssignments.Count > 0)
        {
            await LeaveAndQuotaService.InvalidateAffectedPendingLeavesUnderLockAsync(
                db, actor.FacilityId, modifiedSwapTriggerAssignments, actor.Id, now, traceId, ct);
        }

        // 6. Increment period version & audit event
        period.Version += 1;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "schedule_period",
            SubjectId = period.Id,
            Action = period.Status == "published" ? "published_period_edited" : "draft_period_edited",
            BeforeJson = JsonSerializer.Serialize(new { version = input.ExpectedVersion, deficit = coverageBefore.TotalDeficitPersonMinutes }, JsonOpts),
            AfterJson = JsonSerializer.Serialize(new { version = period.Version, deficit = coverageAfter.TotalDeficitPersonMinutes, reason = input.Reason, invalidatedSwaps = affectedSwapIds }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });

        // 7. If published: notify ONLY affected employees & bump viewer revisions
        if (period.Status == "published" && affectedEmployeeIds.Count > 0)
        {
            var affectedAccs = await db.Accounts.AsNoTracking()
                .Where(a => a.EmployeeId != null && affectedEmployeeIds.Contains(a.EmployeeId.Value) && a.IsActive)
                .ToListAsync(ct);

            foreach (var acc in affectedAccs)
            {
                bumpAccountIds.Add(acc.Id);
                AddNotificationAndOutbox(
                    actor.FacilityId, acc.Id, "schedule_updated", null, period.Id, period.Version,
                    "تحديث على جدولك المنشور",
                    $"تم تعديل جدول فترة ({period.Name}): {input.Reason}",
                    now);
            }
        }

        // Bump supervisors/admins watching this facility
        var managerAccIds = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == actor.FacilityId && (a.Role == "admin" || a.Role == "supervisor") && a.IsActive)
            .Select(a => a.Id)
            .ToListAsync(ct);
        foreach (var mid in managerAccIds) bumpAccountIds.Add(mid);

        await BumpViewerRevisionsAsync(bumpAccountIds, now, ct);
        await db.SaveChangesAsync(ct);

        return new PeriodChangeResultDto(
            period.Id, period.Version, Applied: true, CanApply: true, canPublish,
            [], warnings, coverageBefore, coverageAfter, affectedSwapIds);
    }

    // -------------------------------------------------------------------------
    // POST /v1/periods/{id}/publish
    // -------------------------------------------------------------------------
    public async Task<PeriodSummaryDto> PublishPeriodAsync(
        Account actor,
        Guid periodId,
        PublishPeriodRequestDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "نشر الفترة متاح للمشرف المصرح أو المدير فقط.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/periods/{periodId}/publish", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);

            var period = await db.SchedulePeriods
                .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

            if (period.Status != "draft")
                throw new ApiProblemException(409, "STALE_STATE", "يمكن نشر المسودات فقط.", period.Version);

            if (period.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الفترة؛ يرجى التحديث قبل النشر.", period.Version);

            // Require full scope over ALL active locations (no implicit partial publish!)
            var activeLocs = await db.Locations.AsNoTracking()
                .Where(l => l.FacilityId == actor.FacilityId && l.IsActive)
                .ToListAsync(ct);
            var scopedLocIds = await GetScopedLocationIdsAsync(actor, ct);
            var missingScope = activeLocs.Where(l => !scopedLocIds.Contains(l.Id)).ToList();
            if (missingScope.Count > 0)
            {
                throw new ApiProblemException(
                    403,
                    "INCOMPLETE_SCOPE",
                    $"لا تملك صلاحية النشر الكامل؛ النقاط خارج نطاقك: {string.Join("، ", missingScope.Select(x => x.Name))}.");
            }

            var allActiveLocIds = activeLocs.Select(l => l.Id).ToHashSet();
            var coverage = await ComputePeriodCoverageAsync(period, allActiveLocIds, null, null, null, null, ct);

            if (coverage.HasMissingConfig)
            {
                throw new ApiProblemException(
                    422,
                    "INCOMPLETE_COVERAGE_CONFIG",
                    $"إعدادات الاحتياج ناقصة في الأيام: {string.Join("، ", coverage.MissingConfigDays.Take(5))}.");
            }

            if (coverage.TotalDeficitPersonMinutes > 0)
            {
                var firstGap = coverage.Segments.First(s => s.DeficitPersonMinutes > 0);
                var sLocal = TimeZoneInfo.ConvertTime(firstGap.StartAt, CoverageEngine.CairoTimeZone);
                var eLocal = TimeZoneInfo.ConvertTime(firstGap.EndAt, CoverageEngine.CairoTimeZone);
                throw new ApiProblemException(
                    422,
                    "COVERAGE_DEFICIT",
                    $"يتعذر النشر لوجود عجز مخطط قدره {coverage.TotalDeficitPersonMinutes} دقيقة عجز لمنقذ (أول فجوة: {firstGap.LocationName} يوم {firstGap.WorkDate} من {sLocal:HH:mm} إلى {eLocal:HH:mm}).");
            }

            if (!input.AcknowledgeRestWarnings && coverage.RestWarnings.Any(w => w.Status is "no_rest" or "multiple_rest"))
            {
                throw new ApiProblemException(
                    422,
                    "REST_WARNINGS_UNACKNOWLEDGED",
                    "توجد تنبيهات راحة أسبوعية يجب مراجعتها وتأكيدها قبل النشر.");
            }

            var now = clock.UtcNow;
            period.Status = "published";
            period.PublishedAt = now;
            period.Version += 1;
            period.SnapshotJson = JsonSerializer.Serialize(new
            {
                publishedAt = now,
                locations = activeLocs.Select(l => new { l.Id, l.Name }),
                policyVersionId = period.PolicyVersionId,
            }, JsonOpts);

            // Snapshot location names on all assignments in this period
            var locNameMap = activeLocs.ToDictionary(l => l.Id, l => l.Name);
            var periodAssignments = await db.Assignments
                .Where(a => a.PeriodId == period.Id && a.CancelledAt == null)
                .ToListAsync(ct);
            foreach (var a in periodAssignments)
            {
                if (string.IsNullOrEmpty(a.LocationNameSnapshot) && locNameMap.TryGetValue(a.LocationId, out var ln))
                    a.LocationNameSnapshot = ln;
            }

            // Create ONE logical notification per distinct affected employee in this period
            var asgIds = periodAssignments.Select(a => a.Id).ToList();
            var scheduledEmpIds = asgIds.Count == 0
                ? new List<Guid>()
                : await db.EmployeeIntervals.AsNoTracking()
                    .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null)
                    .Select(i => i.EmployeeId)
                    .Distinct()
                    .ToListAsync(ct);

            var empAccounts = scheduledEmpIds.Count == 0
                ? new List<Account>()
                : await db.Accounts.AsNoTracking()
                    .Where(a => a.EmployeeId != null && scheduledEmpIds.Contains(a.EmployeeId.Value) && a.IsActive)
                    .ToListAsync(ct);

            var bumpIds = new HashSet<Guid> { actor.Id };
            foreach (var acc in empAccounts)
            {
                bumpIds.Add(acc.Id);
                AddNotificationAndOutbox(
                    actor.FacilityId, acc.Id, "period_published", null, period.Id, period.Version,
                    "تم نشر جدول جديد",
                    $"تم نشر جدول فترة ({period.Name}) من {period.StartDate:yyyy-MM-dd} إلى {period.EndDate:yyyy-MM-dd}.",
                    now);
            }

            // Also bump all active accounts in facility so everyone's schedule refreshes cleanly
            var allFacilityAccs = await db.Accounts.AsNoTracking()
                .Where(a => a.FacilityId == actor.FacilityId && a.IsActive)
                .Select(a => a.Id)
                .ToListAsync(ct);
            foreach (var id in allFacilityAccs) bumpIds.Add(id);

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "schedule_period",
                SubjectId = period.Id,
                Action = "period_published",
                AfterJson = JsonSerializer.Serialize(new { period.Version, notifiedEmployees = empAccounts.Count }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpViewerRevisionsAsync(bumpIds, now, ct);
            await db.SaveChangesAsync(ct);

            return ToSummary(period);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // POST /v1/periods/{id}/lock (Admin Only, Post-End, Zero Open Requests)
    // -------------------------------------------------------------------------
    public async Task<PeriodSummaryDto> LockPeriodAsync(
        Account actor,
        Guid periodId,
        LockPeriodRequestDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role != "admin")
            throw new ApiProblemException(403, "FORBIDDEN", "إقفال الفترات متاح للمدير فقط.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/periods/{periodId}/lock", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);

            var period = await db.SchedulePeriods
                .FirstOrDefaultAsync(p => p.Id == periodId && p.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "الفترة غير موجودة.");

            if (period.Status != "published")
                throw new ApiProblemException(409, "STALE_STATE", "لا يمكن إقفال إلا فترة منشورة.", period.Version);

            if (period.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الفترة.", period.Version);

            var now = clock.UtcNow;
            var (_, periodEndUtc) = CoverageEngine.CairoDayBoundsUtc(period.EndDate);
            var activeAsgs = await db.Assignments.AsNoTracking()
                .Where(a => a.PeriodId == period.Id && a.CancelledAt == null)
                .ToListAsync(ct);

            var latestEndUtc = activeAsgs.Count == 0
                ? periodEndUtc
                : activeAsgs.Max(a => a.EndAt) > periodEndUtc
                    ? activeAsgs.Max(a => a.EndAt)
                    : periodEndUtc;

            if (now < latestEndUtc)
            {
                throw new ApiProblemException(
                    422,
                    "PERIOD_NOT_ENDED",
                    "لا يمكن إقفال الفترة قبل انتهاء آخر يوم وآخر وردية ممتدة منها.");
            }

            var asgIds = activeAsgs.Select(a => a.Id).ToList();
            if (asgIds.Count > 0)
            {
                await LeaveAndQuotaService.ExpireOverdueLeavesUnderLockAsync(db, actor.FacilityId, now, traceId, ct);

                var openSwaps = await db.SwapRequests.AsNoTracking()
                    .AnyAsync(s => (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                                   (asgIds.Contains(s.SourceAssignmentId) || asgIds.Contains(s.TargetAssignmentId)), ct);
                if (openSwaps)
                    throw new ApiProblemException(409, "OPEN_REQUESTS_EXIST", "توجد طلبات تبديل مفتوحة يجب تسويتها قبل إقفال الفترة.");

                var openLeaves = await db.LeaveRequests.AsNoTracking()
                    .AnyAsync(l => l.FacilityId == actor.FacilityId && l.Status == "pending" &&
                                   l.WorkDate >= period.StartDate && l.WorkDate <= period.EndDate, ct);
                if (openLeaves)
                    throw new ApiProblemException(409, "OPEN_REQUESTS_EXIST", "توجد طلبات إجازة معلّقة يجب تسويتها قبل إقفال الفترة.");

                var activeIncidents = await db.DeficitIncidents.AsNoTracking()
                    .AnyAsync(i => i.FacilityId == actor.FacilityId &&
                                   (i.Status == "open" || i.Status == "awaiting_replacement") &&
                                   i.WorkDate >= period.StartDate && i.WorkDate <= period.EndDate &&
                                   i.GapEndAt > now, ct);
                if (activeIncidents)
                    throw new ApiProblemException(409, "ACTIVE_INCIDENTS_EXIST", "توجد حوادث عجز جارية تحتاج متابعة قبل إقفال الفترة.");
            }

            period.Status = "locked";
            period.LockedAt = now;
            period.LockedByAccountId = actor.Id;
            period.Version += 1;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "schedule_period",
                SubjectId = period.Id,
                Action = "period_locked",
                AfterJson = JsonSerializer.Serialize(new { period.Version, lockedAt = now }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            var allAccIds = await db.Accounts.AsNoTracking()
                .Where(a => a.FacilityId == actor.FacilityId && a.IsActive)
                .Select(a => a.Id)
                .ToListAsync(ct);
            await BumpViewerRevisionsAsync(allAccIds, now, ct);
            await db.SaveChangesAsync(ct);

            return ToSummary(period);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Coverage & Rest Computation Helper
    // -------------------------------------------------------------------------
    private async Task<CoverageSnapshotDto> ComputePeriodCoverageAsync(
        SchedulePeriod period,
        HashSet<Guid> locationIds,
        DateOnly? singleDate,
        IReadOnlyList<CoverageWindow>? overrideWindows,
        IReadOnlyList<WorkIntervalSlice>? overrideWorkSlices,
        IReadOnlyList<(Guid EmployeeId, string Kind, DateTimeOffset StartAt, DateTimeOffset EndAt)>? overrideIntervals,
        CancellationToken ct)
    {
        var locsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == period.FacilityId && locationIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, ct);

        var startDate = singleDate ?? period.StartDate;
        var endDate = singleDate ?? period.EndDate;

        var windows = overrideWindows is not null
            ? overrideWindows.Where(w => locationIds.Contains(w.LocationId) && w.WorkDate >= startDate && w.WorkDate <= endDate).ToList()
            : await db.CoverageWindows.AsNoTracking()
                .Where(w => w.FacilityId == period.FacilityId && locationIds.Contains(w.LocationId) &&
                            w.WorkDate >= startDate && w.WorkDate <= endDate)
                .ToListAsync(ct);

        IReadOnlyList<WorkIntervalSlice> workSlices;
        if (overrideWorkSlices is not null)
        {
            workSlices = overrideWorkSlices;
        }
        else
        {
            var (rangeStartUtc, _) = CoverageEngine.CairoDayBoundsUtc(startDate.AddDays(-1));
            var (_, rangeEndUtc) = CoverageEngine.CairoDayBoundsUtc(endDate.AddDays(1));
            var activeAsgs = await db.Assignments.AsNoTracking()
                .Where(a => a.FacilityId == period.FacilityId && a.CancelledAt == null &&
                            a.StartAt < rangeEndUtc && a.EndAt > rangeStartUtc)
                .ToDictionaryAsync(a => a.Id, ct);
            var asgIds = activeAsgs.Keys.ToList();
            var ivs = asgIds.Count == 0
                ? []
                : await db.EmployeeIntervals.AsNoTracking()
                    .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null && i.Kind == "work")
                    .ToListAsync(ct);
            workSlices = ivs.Select(i => new WorkIntervalSlice(
                i.EmployeeId, activeAsgs[i.AssignmentId!.Value].LocationId, i.StartAt, i.EndAt)).ToList();
        }

        // Qualifications per employee (valid for the shift)
        var quals = await db.EmployeeQualifications.AsNoTracking().ToListAsync(ct);
        var qualsByEmp = quals.GroupBy(q => q.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());

        var missingConfigDays = new List<string>();
        var segments = new List<CoverageSegmentDto>();
        var totalDeficit = 0;

        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            foreach (var loc in locsById.Values.OrderBy(l => l.SortOrder))
            {
                var dayWindows = windows.Where(w => w.LocationId == loc.Id && w.WorkDate == d).ToList();
                if (dayWindows.Count == 0)
                {
                    missingConfigDays.Add($"{d:yyyy-MM-dd} ({loc.Name})");
                    continue;
                }

                var slices = dayWindows.Select(w => new CoverageWindowSlice(w.LocationId, w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen)).ToList();
                var (locSegs, locDeficit) = CoverageEngine.ComputeLocationCoverage(loc.Id, slices, workSlices, qualsByEmp);
                totalDeficit += locDeficit;
                foreach (var s in locSegs)
                {
                    segments.Add(new CoverageSegmentDto(
                        s.LocationId, loc.Name, d.ToString("yyyy-MM-dd"),
                        s.StartAt, s.EndAt, s.RequiredCount, s.AvailableCount, s.Deficit, s.DeficitPersonMinutes));
                }
            }
        }

        // Weekly rest warnings across period boundaries
        var allPeriodRanges = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == period.FacilityId)
            .Select(p => new ValueTuple<DateOnly, DateOnly>(p.StartDate, p.EndDate))
            .ToListAsync(ct);

        var activeEmps = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == period.FacilityId && e.IsActive)
            .Select(e => new ValueTuple<Guid, string>(e.Id, e.DisplayName))
            .ToListAsync(ct);

        IReadOnlyList<(Guid EmployeeId, string Kind, DateTimeOffset StartAt, DateTimeOffset EndAt)> allIntervals;
        if (overrideIntervals is not null)
        {
            allIntervals = overrideIntervals;
        }
        else
        {
            var firstSat = CoverageEngine.SaturdayWeekStart(period.StartDate);
            var lastFri = CoverageEngine.SaturdayWeekStart(period.EndDate).AddDays(6);
            var (wsUtc, _) = CoverageEngine.CairoDayBoundsUtc(firstSat);
            var (_, weUtc) = CoverageEngine.CairoDayBoundsUtc(lastFri);
            allIntervals = await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.FacilityId == period.FacilityId && i.SupersededAt == null && i.StartAt < weUtc && i.EndAt > wsUtc)
                .Select(i => new ValueTuple<Guid, string, DateTimeOffset, DateTimeOffset>(i.EmployeeId, i.Kind, i.StartAt, i.EndAt))
                .ToListAsync(ct);
        }

        var restWarnings = CoverageEngine.ComputeWeeklyRestWarnings(
            startDate, endDate, allPeriodRanges, activeEmps, allIntervals);

        return new CoverageSnapshotDto(totalDeficit, missingConfigDays.Count > 0, missingConfigDays, segments, restWarnings);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private static List<PeriodChangeItemDto> ExpandChanges(
        IReadOnlyList<PeriodChangeItemDto> rawChanges,
        IReadOnlyList<Assignment> existingAssignments,
        IReadOnlyList<EmployeeInterval> existingIntervals,
        IReadOnlyList<CoverageWindow> existingWindows,
        SchedulePeriod period,
        HashSet<Guid> scopedLocIds)
    {
        var result = new List<PeriodChangeItemDto>();
        foreach (var item in rawChanges)
        {
            if (!string.Equals(item.Op, "copyDayPattern", StringComparison.Ordinal))
            {
                result.Add(item);
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.SourceDate) ||
                !DateOnly.TryParse(item.SourceDate, out var srcDate) ||
                item.TargetDates is null || item.TargetDates.Count == 0)
            {
                continue;
            }

            var filterLocs = item.LocationIds is { Count: > 0 }
                ? item.LocationIds.ToHashSet()
                : scopedLocIds;

            var srcWindows = existingWindows.Where(w => w.WorkDate == srcDate && filterLocs.Contains(w.LocationId)).ToList();
            var srcAsgs = existingAssignments.Where(a => a.WorkDate == srcDate && filterLocs.Contains(a.LocationId)).ToList();
            var workByAsg = existingIntervals
                .Where(i => i.AssignmentId.HasValue && i.Kind == "work")
                .ToDictionary(i => i.AssignmentId!.Value);

            foreach (var tdStr in item.TargetDates)
            {
                if (!DateOnly.TryParse(tdStr, out var td) || td == srcDate) continue;
                var dayDelta = td.DayNumber - srcDate.DayNumber;

                if (item.IncludeCoverage != false)
                {
                    foreach (var w in srcWindows)
                    {
                        var sLocal = TimeZoneInfo.ConvertTime(w.StartAt, CoverageEngine.CairoTimeZone);
                        var eLocal = TimeZoneInfo.ConvertTime(w.EndAt, CoverageEngine.CairoTimeZone);
                        var endOffset = DateOnly.FromDateTime(eLocal.DateTime).DayNumber - DateOnly.FromDateTime(sLocal.DateTime).DayNumber;
                        var newStart = CoverageEngine.CairoLocalToUtc(td, TimeOnly.FromDateTime(sLocal.DateTime), 0);
                        var newEnd = CoverageEngine.CairoLocalToUtc(td, TimeOnly.FromDateTime(eLocal.DateTime), endOffset);
                        result.Add(new PeriodChangeItemDto(
                            "upsertCoverageWindow",
                            LocationId: w.LocationId,
                            WorkDate: td.ToString("yyyy-MM-dd"),
                            StartAt: newStart,
                            EndAt: newEnd,
                            RequiredCount: w.RequiredCount,
                            IsOpen: w.IsOpen));
                    }
                }

                if (item.IncludeAssignments == true)
                {
                    foreach (var a in srcAsgs)
                    {
                        if (!workByAsg.TryGetValue(a.Id, out var iv)) continue;
                        var sLocal = TimeZoneInfo.ConvertTime(a.StartAt, CoverageEngine.CairoTimeZone);
                        var eLocal = TimeZoneInfo.ConvertTime(a.EndAt, CoverageEngine.CairoTimeZone);
                        var endOffset = DateOnly.FromDateTime(eLocal.DateTime).DayNumber - DateOnly.FromDateTime(sLocal.DateTime).DayNumber;
                        var newStart = CoverageEngine.CairoLocalToUtc(td, TimeOnly.FromDateTime(sLocal.DateTime), 0);
                        var newEnd = CoverageEngine.CairoLocalToUtc(td, TimeOnly.FromDateTime(eLocal.DateTime), endOffset);
                        result.Add(new PeriodChangeItemDto(
                            "addAssignment",
                            LocationId: a.LocationId,
                            EmployeeId: iv.EmployeeId,
                            StartAt: newStart,
                            EndAt: newEnd,
                            TemplateId: a.TemplateId,
                            IsCustom: a.IsCustom));
                    }
                }
            }
        }
        return result;
    }

    private static bool IsQualifiedForFullShift(
        IReadOnlyList<EmployeeQualification> quals,
        Guid employeeId,
        Guid locationId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        return quals.Any(q =>
            q.EmployeeId == employeeId &&
            q.LocationId == locationId &&
            q.ValidFrom <= startUtc &&
            (q.ValidTo == null || q.ValidTo.Value >= endUtc));
    }

    private static void EnsureNotTouchingLockedPeriod(
        IReadOnlyList<SchedulePeriod> lockedPeriods,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc)
    {
        foreach (var lp in lockedPeriods)
        {
            var (lpStart, _) = CoverageEngine.CairoDayBoundsUtc(lp.StartDate);
            var (_, lpEnd) = CoverageEngine.CairoDayBoundsUtc(lp.EndDate);
            if (CoverageEngine.IntervalsOverlap(startUtc, endUtc, lpStart, lpEnd))
            {
                throw new ApiProblemException(
                    409,
                    "PERIOD_LOCKED",
                    $"لا يمكن تنفيذ تعديل يمتد إلى فترة مقفلة ({lp.Name}).");
            }
        }
    }

    private async Task<HashSet<Guid>> GetScopedLocationIdsAsync(Account account, CancellationToken ct)
    {
        if (account.Role == "admin")
        {
            return (await db.Locations.AsNoTracking()
                .Where(l => l.FacilityId == account.FacilityId)
                .Select(l => l.Id)
                .ToListAsync(ct)).ToHashSet();
        }
        return (await db.AccountScopes.AsNoTracking()
            .Where(s => s.AccountId == account.Id)
            .Select(s => s.LocationId)
            .ToListAsync(ct)).ToHashSet();
    }

    private async Task LockFacilityAsync(Guid facilityId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM facility WHERE id = {facilityId} FOR UPDATE", ct);
    }

    private void AddNotificationAndOutbox(
        Guid facilityId,
        Guid recipientAccountId,
        string kind,
        Guid? swapId,
        Guid? periodId,
        long entityVersion,
        string titleAr,
        string bodyAr,
        DateTimeOffset now)
    {
        var notifId = Guid.NewGuid();
        db.Notifications.Add(new Notification
        {
            Id = notifId,
            FacilityId = facilityId,
            RecipientAccountId = recipientAccountId,
            Kind = kind,
            SwapId = swapId,
            PeriodId = periodId,
            TitleAr = titleAr,
            BodyAr = bodyAr,
            CreatedAt = now,
        });

        var entityId = swapId ?? periodId ?? notifId;
        db.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            EventKey = $"{kind}:{entityId}:v{entityVersion}:{recipientAccountId}:{notifId}",
            EventType = kind,
            EntityId = entityId,
            EntityVersion = entityVersion,
            PayloadJson = JsonSerializer.Serialize(new { notifId, recipientAccountId, kind, swapId, periodId, titleAr }, JsonOpts),
            State = "pending",
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now,
        });
    }

    private async Task BumpViewerRevisionsAsync(IEnumerable<Guid> accountIds, DateTimeOffset now, CancellationToken ct)
    {
        var distinct = accountIds.Distinct().ToList();
        if (distinct.Count == 0) return;

        var existing = await db.ViewerRevisions.Where(v => distinct.Contains(v.AccountId)).ToListAsync(ct);
        var existingMap = existing.ToDictionary(v => v.AccountId);

        foreach (var id in distinct)
        {
            if (existingMap.TryGetValue(id, out var rev))
            {
                rev.Revision += 1;
                rev.UpdatedAt = now;
            }
            else
            {
                db.ViewerRevisions.Add(new ViewerRevision { AccountId = id, Revision = 2, UpdatedAt = now });
            }
        }
    }

    private async Task<T> ExecuteIdempotentAsync<T>(
        Account account,
        Guid key,
        string method,
        string path,
        object payload,
        Func<Task<T>> action,
        CancellationToken ct)
    {
        var payloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts))));
        var now = clock.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var existing = await db.IdempotencyRecords
            .FirstOrDefaultAsync(r => r.AccountId == account.Id && r.Key == key, ct);
        if (existing is not null)
        {
            if (existing.Method != method || existing.Path != path || existing.PayloadHash != payloadHash)
                throw new ApiProblemException(409, "KEY_REUSED", "مفتاح منع التكرار مستخدم مسبقًا لطلب مختلف.");

            await tx.CommitAsync(ct);
            return JsonSerializer.Deserialize<T>(existing.ResponseJson, JsonOpts)!;
        }

        var result = await action();
        var json = JsonSerializer.Serialize(result, JsonOpts);
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            AccountId = account.Id,
            Key = key,
            Method = method,
            Path = path,
            PayloadHash = payloadHash,
            StatusCode = 200,
            ResponseJson = json,
            ExpiresAt = now.AddHours(48),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static PeriodSummaryDto ToSummary(SchedulePeriod p) =>
        new(p.Id, p.Name, p.StartDate.ToString("yyyy-MM-dd"), p.EndDate.ToString("yyyy-MM-dd"), p.Status, p.Version, p.PublishedAt, p.LockedAt);

    private sealed record SimAssignment(
        Guid Id, Guid LocationId, DateOnly WorkDate, DateTimeOffset StartAt, DateTimeOffset EndAt,
        bool IsCustom, Guid? TemplateId, long Version, bool IsNew);

    private sealed class SimInterval(
        Guid id, Guid employeeId, string kind, DateTimeOffset startAt, DateTimeOffset endAt,
        Guid? assignmentId, bool IsRemoved, bool IsNew)
    {
        public Guid Id { get; } = id;
        public Guid EmployeeId { get; } = employeeId;
        public string Kind { get; } = kind;
        public DateTimeOffset StartAt { get; } = startAt;
        public DateTimeOffset EndAt { get; } = endAt;
        public Guid? AssignmentId { get; } = assignmentId;
        public bool IsRemoved { get; set; } = IsRemoved;
        public bool IsNew { get; } = IsNew;
    }

    private sealed class SimWindow(
        Guid id, Guid locationId, DateOnly workDate, DateTimeOffset startAt, DateTimeOffset endAt,
        int requiredCount, bool isOpen, bool IsRemoved, bool IsNew)
    {
        public Guid Id { get; } = id;
        public Guid LocationId { get; } = locationId;
        public DateOnly WorkDate { get; } = workDate;
        public DateTimeOffset StartAt { get; } = startAt;
        public DateTimeOffset EndAt { get; } = endAt;
        public int RequiredCount { get; } = requiredCount;
        public bool IsOpen { get; } = isOpen;
        public bool IsRemoved { get; set; } = IsRemoved;
        public bool IsNew { get; } = IsNew;
    }
}
