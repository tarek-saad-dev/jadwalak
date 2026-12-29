using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B4 Module A & B: Attendance Recording, Mid-Shift Sickness & Absence,
/// Immutable Attendance Corrections, Real-Time Operational Coverage,
/// Deficit Incident Lifecycle, Replacement Assignment & Arrival Confirmation.
/// </summary>
public sealed class AttendanceAndIncidentService(
    JadwalakDbContext db,
    IClock clock,
    IB4FaultInjector faultInjector)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // -------------------------------------------------------------------------
    // 1. GET /v1/attendance?date=YYYY-MM-DD&locationId=
    // -------------------------------------------------------------------------
    public async Task<AttendanceDayReportDto> GetAttendanceDayAsync(
        Account actor,
        DateOnly date,
        Guid? locationId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "سجل الحضور متاح للمشرف أو المدير فقط.");

        var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
        if (locationId.HasValue && !scopedLocs.Contains(locationId.Value))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المطلوبة خارج نطاق صلاحياتك.");

        var filterLocs = locationId.HasValue ? new HashSet<Guid> { locationId.Value } : scopedLocs;
        var now = clock.UtcNow;
        var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(date);

        var locsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId && filterLocs.Contains(l.Id))
            .OrderBy(l => l.SortOrder)
            .ToDictionaryAsync(l => l.Id, ct);

        var empsById = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(e => e.Id, ct);

        // Published/locked assignments intersecting this Cairo day (handles overnight shifts from yesterday!)
        var pubPeriodIds = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == actor.FacilityId && p.Status != "draft")
            .Select(p => p.Id)
            .ToListAsync(ct);

        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => a.FacilityId == actor.FacilityId &&
                        pubPeriodIds.Contains(a.PeriodId) &&
                        a.CancelledAt == null &&
                        filterLocs.Contains(a.LocationId) &&
                        a.StartAt < dayEndUtc && a.EndAt > dayStartUtc)
            .ToDictionaryAsync(a => a.Id, ct);

        var asgIds = assignments.Keys.ToList();
        var activeWorkIntervals = asgIds.Count == 0
            ? []
            : await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) &&
                            i.SupersededAt == null && i.Kind == "work")
                .OrderBy(i => i.StartAt)
                .ToListAsync(ct);

        var intervalIds = activeWorkIntervals.Select(i => i.Id).ToList();
        var recordsByInterval = intervalIds.Count == 0
            ? new Dictionary<Guid, AttendanceRecord>()
            : await db.AttendanceRecords.AsNoTracking()
                .Where(r => intervalIds.Contains(r.IntervalId))
                .ToDictionaryAsync(r => r.IntervalId, ct);

        var windows = await db.CoverageWindows.AsNoTracking()
            .Where(w => w.FacilityId == actor.FacilityId && filterLocs.Contains(w.LocationId) &&
                        w.IsOpen && w.StartAt < dayEndUtc && w.EndAt > dayStartUtc)
            .ToListAsync(ct);

        var items = new List<AttendanceItemDto>();
        foreach (var iv in activeWorkIntervals)
        {
            var asg = assignments[iv.AssignmentId!.Value];
            recordsByInterval.TryGetValue(iv.Id, out var rec);
            var status = rec?.Status ?? "unrecorded";

            // NEVER extrapolate future minutes before shift end (Section 2)!
            var workedMins = 0;
            if (status == "present")
            {
                var effStart = rec?.EffectiveAt ?? iv.StartAt;
                var effEnd = now < iv.EndAt ? now : iv.EndAt;
                if (effEnd > effStart)
                    workedMins = (int)Math.Round((effEnd - effStart).TotalMinutes);
            }
            else if (status == "sick" && rec?.EffectiveAt is not null && rec.EffectiveAt.Value > iv.StartAt)
            {
                workedMins = (int)Math.Round((rec.EffectiveAt.Value - iv.StartAt).TotalMinutes);
            }

            items.Add(new AttendanceItemDto(
                iv.Id,
                asg.Id,
                iv.EmployeeId,
                empsById.TryGetValue(iv.EmployeeId, out var emp) ? emp.DisplayName : string.Empty,
                asg.LocationId,
                asg.LocationNameSnapshot ?? (locsById.TryGetValue(asg.LocationId, out var loc) ? loc.Name : string.Empty),
                asg.WorkDate.ToString("yyyy-MM-dd"),
                iv.StartAt,
                iv.EndAt,
                status,
                rec?.Version ?? 0,
                workedMins,
                iv.Source.StartsWith("incident_replacement:", StringComparison.Ordinal),
                rec?.EffectiveAt,
                rec?.RecordedAt));
        }

        // Per-location real-time operational coverage summaries (strictly separating present vs unrecorded vs absent!)
        var locSummaries = new List<OperationalLocationSummaryDto>();
        foreach (var loc in locsById.Values.OrderBy(l => l.SortOrder))
        {
            var locItems = items.Where(x => x.LocationId == loc.Id).ToList();
            var reqCount = windows.Where(w => w.LocationId == loc.Id).Select(w => w.RequiredCount).DefaultIfEmpty(0).Max();
            var presentUnique = locItems.Where(x => x.Status == "present").Select(x => x.EmployeeId).Distinct().Count();
            var unrecorded = locItems.Count(x => x.Status == "unrecorded");
            var absentOrSick = locItems.Count(x => x.Status is "absent" or "sick");
            // Confirmed minimum deficit = max(0, required - present - potentially-present unrecorded)
            var confirmedDeficit = Math.Max(0, reqCount - presentUnique - unrecorded);
            var undecided = Math.Max(0, reqCount - presentUnique) - confirmedDeficit;

            var summaryAr = confirmedDeficit > 0
                ? $"عجز مؤكد ({confirmedDeficit}) • حضور مؤكد {presentUnique} من {reqCount}"
                : undecided > 0
                    ? $"حضور {presentUnique} مؤكد، {undecided} حالة غير محسومة"
                    : $"تغطية مؤكدة ({presentUnique} من {reqCount})";

            locSummaries.Add(new OperationalLocationSummaryDto(
                loc.Id, loc.Name, reqCount, locItems.Count, presentUnique,
                unrecorded, absentOrSick, confirmedDeficit, undecided, summaryAr));
        }

        var totalPresentUnique = items.Where(x => x.Status == "present").Select(x => x.EmployeeId).Distinct().Count();
        return new AttendanceDayReportDto(
            date.ToString("yyyy-MM-dd"), now, items.Count, totalPresentUnique, locSummaries, items);
    }

    // -------------------------------------------------------------------------
    // 2. PUT /v1/attendance/{intervalId} (Record Present / Absent / Sick)
    // -------------------------------------------------------------------------
    public async Task<AttendanceMutationResultDto> RecordAttendanceAsync(
        Account actor,
        Guid intervalId,
        RecordAttendanceDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تسجيل الحضور متاح للمشرف أو المدير فقط.");

        if (input.Status is not ("present" or "absent" or "sick"))
            throw new ApiProblemException(422, "INVALID_INPUT", "حالة الحضور يجب أن تكون present أو absent أو sick.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "PUT", $"/v1/attendance/{intervalId}", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var interval = await db.EmployeeIntervals
                .FirstOrDefaultAsync(i => i.Id == intervalId && i.FacilityId == actor.FacilityId && i.Kind == "work", ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "مقطع التكليف غير موجود.");

            if (interval.SupersededAt is not null)
                throw new ApiProblemException(409, "STALE_INTERVAL", "تم استبدال أو تقسيم مقطع التكليف بالفعل.");

            var asg = await db.Assignments
                .FirstOrDefaultAsync(a => a.Id == interval.AssignmentId && a.CancelledAt == null, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "التكليف غير موجود.");

            var period = await db.SchedulePeriods.AsNoTracking()
                .FirstAsync(p => p.Id == asg.PeriodId, ct);
            if (period.Status == "locked")
                throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن تعديل الحضور في فترة مقفلة.");
            if (period.Status == "draft")
                throw new ApiProblemException(422, "PERIOD_NOT_PUBLISHED", "لا يمكن تسجيل حضور لمسودة غير منشورة.");

            var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
            if (!scopedLocs.Contains(asg.LocationId))
                throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة خارج نطاق صلاحياتك.");

            var existingRec = await db.AttendanceRecords.FirstOrDefaultAsync(r => r.IntervalId == interval.Id, ct);
            if (input.ExpectedVersion.HasValue && existingRec is not null && existingRec.Version != input.ExpectedVersion.Value)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة سجل الحضور؛ يرجى التحديث.", existingRec.Version);

            var effAt = (input.EffectiveAt ?? (input.Status == "present" ? (now < interval.StartAt ? interval.StartAt : now) : now)).ToUniversalTime();

            if (input.Status == "present" && effAt > now)
                throw new ApiProblemException(422, "FUTURE_EFFECTIVE_TIME", "لا يمكن تسجيل وقت حضور في المستقبل.");
            if (effAt < interval.StartAt || effAt > interval.EndAt)
                throw new ApiProblemException(422, "EFFECTIVE_OUT_OF_RANGE", "وقت الأثر يجب أن يقع ضمن حدود مقطع الوردية.");

            // Upsert AttendanceRecord + append AttendanceEvent
            if (existingRec is null)
            {
                existingRec = new AttendanceRecord
                {
                    IntervalId = interval.Id,
                    FacilityId = actor.FacilityId,
                    AssignmentId = asg.Id,
                    EmployeeId = interval.EmployeeId,
                    LocationId = asg.LocationId,
                    WorkDate = asg.WorkDate,
                    Status = input.Status,
                    EffectiveAt = effAt,
                    RecordedAt = now,
                    RecordedByAccountId = actor.Id,
                    PrivateNote = string.IsNullOrWhiteSpace(input.PrivateNote) ? null : input.PrivateNote.Trim(),
                    Version = 1,
                };
                db.AttendanceRecords.Add(existingRec);
            }
            else
            {
                existingRec.Status = input.Status;
                existingRec.EffectiveAt = effAt;
                existingRec.RecordedAt = now;
                existingRec.RecordedByAccountId = actor.Id;
                if (input.PrivateNote is not null) existingRec.PrivateNote = input.PrivateNote.Trim();
                existingRec.Version += 1;
            }

            var ev = new AttendanceEvent
            {
                Id = Guid.NewGuid(),
                IntervalId = interval.Id,
                FacilityId = actor.FacilityId,
                Status = input.Status,
                EffectiveAt = effAt,
                RecordedAt = now,
                ActorAccountId = actor.Id,
                Version = existingRec.Version,
                IsCorrection = false,
            };
            db.AttendanceEvents.Add(ev);

            var preservedMinutes = 0;
            var expectedRemMinutes = 0;
            DeficitIncident? openedOrUpdatedIncident = null;

            // --- CASE A: PRESENT (including Replacement Arrival Confirmation!) ---
            if (input.Status == "present")
            {
                var linkedIncident = await db.DeficitIncidents
                    .FirstOrDefaultAsync(i => i.ReplacementIntervalId == interval.Id && i.Status == "awaiting_replacement", ct);

                if (linkedIncident is not null)
                {
                    if (effAt >= linkedIncident.GapEndAt)
                        throw new ApiProblemException(422, "SHIFT_ENDED", "لا يمكن تأكيد وصول البديل بعد نهاية الوردية.");

                    linkedIncident.ReplacementArrivedAt = effAt;
                    linkedIncident.ActualDeficitMinutes = Math.Max(0, (int)Math.Round((effAt - linkedIncident.GapStartAt).TotalMinutes));
                    linkedIncident.Status = "covered";
                    linkedIncident.Version += 1;
                    linkedIncident.UpdatedAt = now;
                    openedOrUpdatedIncident = linkedIncident;

                    db.IncidentEvents.Add(new IncidentEvent
                    {
                        Id = Guid.NewGuid(),
                        IncidentId = linkedIncident.Id,
                        EventType = "replacement_arrived",
                        ActorAccountId = actor.Id,
                        Version = linkedIncident.Version,
                        DetailsJson = JsonSerializer.Serialize(new { arrivedAt = effAt, actualDeficitMinutes = linkedIncident.ActualDeficitMinutes }, JsonOpts),
                        At = now,
                    });
                }
            }
            // --- CASE B: SICK / ABSENT (Immediate report, mid-shift split, deficit check, ZERO quota deduction!) ---
            else
            {
                var gapStart = effAt > interval.StartAt ? effAt : interval.StartAt;
                var gapEnd = interval.EndAt;
                preservedMinutes = Math.Max(0, (int)Math.Round((gapStart - interval.StartAt).TotalMinutes));
                expectedRemMinutes = Math.Max(0, (int)Math.Round((gapEnd - gapStart).TotalMinutes));

                // If mid-shift sick/absent (gapStart > StartAt && gapStart < EndAt): split interval cleanly!
                if (gapStart > interval.StartAt && gapStart < gapEnd)
                {
                    interval.EndAt = gapStart; // preserve prior worked prefix on original interval_id!
                    await db.SaveChangesAsync(ct);

                    // Block employee from being offered as replacement during [gapStart, gapEnd)
                    db.EmployeeIntervals.Add(new EmployeeInterval
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = actor.FacilityId,
                        EmployeeId = interval.EmployeeId,
                        Kind = input.Status == "sick" ? "sick" : "leave",
                        StartAt = gapStart,
                        EndAt = gapEnd,
                        AssignmentId = null,
                        Source = $"attendance_{input.Status}:{interval.Id}",
                    });
                    await db.SaveChangesAsync(ct);
                }

                // If this interval was a replacement for an awaiting_replacement incident -> REOPEN incident!
                var repIncident = await db.DeficitIncidents
                    .FirstOrDefaultAsync(i => i.ReplacementIntervalId == interval.Id && i.Status == "awaiting_replacement", ct);
                if (repIncident is not null)
                {
                    repIncident.Status = "open";
                    repIncident.ReplacementEmployeeId = null;
                    repIncident.ReplacementIntervalId = null;
                    repIncident.ReplacementAssignedAt = null;
                    repIncident.Version += 1;
                    repIncident.UpdatedAt = now;
                    openedOrUpdatedIncident = repIncident;
                    db.IncidentEvents.Add(new IncidentEvent
                    {
                        Id = Guid.NewGuid(),
                        IncidentId = repIncident.Id,
                        EventType = "reopened_replacement_absent",
                        ActorAccountId = actor.Id,
                        Version = repIncident.Version,
                        At = now,
                    });
                }
                else if (gapEnd > gapStart)
                {
                    // Check real-time coverage on [gapStart, gapEnd) -> only open incident if deficit actually occurs (Scenario 06!)
                    var locWindows = await db.CoverageWindows.AsNoTracking()
                        .Where(w => w.FacilityId == actor.FacilityId && w.LocationId == asg.LocationId &&
                                    w.IsOpen && w.StartAt < gapEnd && w.EndAt > gapStart)
                        .ToListAsync(ct);

                    if (locWindows.Count > 0)
                    {
                        var otherAsgs = await db.Assignments.AsNoTracking()
                            .Where(a => a.FacilityId == actor.FacilityId && a.LocationId == asg.LocationId &&
                                        a.CancelledAt == null && a.StartAt < gapEnd && a.EndAt > gapStart)
                            .Select(a => a.Id)
                            .ToListAsync(ct);

                        var otherWork = await db.EmployeeIntervals.AsNoTracking()
                            .Where(i => i.AssignmentId.HasValue && otherAsgs.Contains(i.AssignmentId.Value) &&
                                        i.SupersededAt == null && i.Kind == "work" &&
                                        i.Id != interval.Id &&
                                        i.StartAt < gapEnd && i.EndAt > gapStart)
                            .ToListAsync(ct);

                        var otherIds = otherWork.Select(i => i.Id).ToList();
                        var otherRecs = otherIds.Count == 0
                            ? new Dictionary<Guid, string>()
                            : await db.AttendanceRecords.AsNoTracking()
                                .Where(r => otherIds.Contains(r.IntervalId))
                                .ToDictionaryAsync(r => r.IntervalId, r => r.Status, ct);

                        // Available = active workers on [gapStart, gapEnd) who are NOT absent/sick
                        var availableCount = otherWork
                            .Where(i => !otherRecs.TryGetValue(i.Id, out var st) || (st != "absent" && st != "sick"))
                            .Select(i => i.EmployeeId)
                            .Distinct()
                            .Count();

                        var reqMax = locWindows.Max(w => w.RequiredCount);
                        if (availableCount < reqMax)
                        {
                            var existingInc = await db.DeficitIncidents
                                .FirstOrDefaultAsync(x => x.SourceIntervalId == interval.Id &&
                                                          (x.Status == "open" || x.Status == "awaiting_replacement"), ct);
                            if (existingInc is null)
                            {
                                existingInc = new DeficitIncident
                                {
                                    Id = Guid.NewGuid(),
                                    FacilityId = actor.FacilityId,
                                    LocationId = asg.LocationId,
                                    WorkDate = asg.WorkDate,
                                    SourceIntervalId = interval.Id,
                                    SourceAssignmentId = asg.Id,
                                    GapStartAt = gapStart,
                                    GapEndAt = gapEnd,
                                    RequiredCount = reqMax,
                                    Status = now >= gapEnd ? "ended_with_deficit" : "open",
                                    ActualDeficitMinutes = now >= gapEnd ? expectedRemMinutes : 0,
                                    Version = 1,
                                    CreatedAt = now,
                                    UpdatedAt = now,
                                };
                                db.DeficitIncidents.Add(existingInc);
                                await db.SaveChangesAsync(ct);

                                db.IncidentEvents.Add(new IncidentEvent
                                {
                                    Id = Guid.NewGuid(),
                                    IncidentId = existingInc.Id,
                                    EventType = "opened",
                                    ActorAccountId = actor.Id,
                                    Version = 1,
                                    DetailsJson = JsonSerializer.Serialize(new { gapStart, gapEnd, expectedRemMinutes }, JsonOpts),
                                    At = now,
                                });
                            }
                            openedOrUpdatedIncident = existingInc;
                        }
                    }
                }

                // B1/B3 consistency: invalidate future open swaps/leaves touching this assignment (Scenario 16)
                if (asg.StartAt > now)
                {
                    await LeaveAndQuotaService.InvalidateAffectedPendingLeavesUnderLockAsync(
                        db, actor.FacilityId, [asg.Id], actor.Id, now, traceId, ct);
                }
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "attendance_record",
                SubjectId = interval.Id,
                Action = $"attendance_{input.Status}",
                // NEVER write privateNote into public audit!
                AfterJson = JsonSerializer.Serialize(new { existingRec.Status, existingRec.EffectiveAt, existingRec.Version }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpFacilityManagersAndEmployeeAsync(actor.FacilityId, [interval.EmployeeId], now, ct);
            await db.SaveChangesAsync(ct);

            var otherSameDay = await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.EmployeeId == interval.EmployeeId && i.SupersededAt == null && i.Kind == "work" &&
                            i.Id != interval.Id && i.StartAt < CoverageEngine.CairoDayBoundsUtc(asg.WorkDate).EndUtc &&
                            i.EndAt > CoverageEngine.CairoDayBoundsUtc(asg.WorkDate).StartUtc)
                .Select(i => i.Id)
                .ToListAsync(ct);

            return await BuildMutationResultAsync(existingRec, interval, asg, preservedMinutes, expectedRemMinutes, openedOrUpdatedIncident, otherSameDay, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 3. POST /v1/attendance/{intervalId}/corrections (Immutable Correction)
    // -------------------------------------------------------------------------
    public async Task<AttendanceMutationResultDto> CorrectAttendanceAsync(
        Account actor,
        Guid intervalId,
        CorrectAttendanceDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تصحيح الحضور متاح للمشرف أو المدير فقط.");

        if (string.IsNullOrWhiteSpace(input.Reason))
            throw new ApiProblemException(422, "REASON_REQUIRED", "تصحيح سجل الحضور يتطلب ذكر السبب.");
        if (input.NewStatus is not ("present" or "absent" or "sick"))
            throw new ApiProblemException(422, "INVALID_INPUT", "الحالة الجديدة غير صالحة.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/attendance/{intervalId}/corrections", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var rec = await db.AttendanceRecords
                .FirstOrDefaultAsync(r => r.IntervalId == intervalId && r.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "لا يوجد سجل حضور سابق لتصحيحه.");

            if (rec.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة سجل الحضور؛ يرجى التحديث.", rec.Version);

            var interval = await db.EmployeeIntervals.FirstAsync(i => i.Id == intervalId, ct);
            var asg = await db.Assignments.FirstAsync(a => a.Id == rec.AssignmentId, ct);
            var period = await db.SchedulePeriods.AsNoTracking().FirstAsync(p => p.Id == asg.PeriodId, ct);
            if (period.Status == "locked")
                throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن تصحيح الحضور في فترة مقفلة.");

            var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
            if (!scopedLocs.Contains(rec.LocationId))
                throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة خارج نطاق صلاحياتك.");

            var lastEvent = await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.IntervalId == intervalId)
                .OrderByDescending(e => e.Version)
                .FirstOrDefaultAsync(ct);

            var prevStatus = rec.Status;
            rec.Status = input.NewStatus;
            if (input.EffectiveAt.HasValue) rec.EffectiveAt = input.EffectiveAt.Value.ToUniversalTime();
            rec.RecordedAt = now;
            rec.RecordedByAccountId = actor.Id;
            rec.Version += 1;

            db.AttendanceEvents.Add(new AttendanceEvent
            {
                Id = Guid.NewGuid(),
                IntervalId = intervalId,
                FacilityId = actor.FacilityId,
                Status = rec.Status,
                EffectiveAt = rec.EffectiveAt,
                RecordedAt = now,
                ActorAccountId = actor.Id,
                Version = rec.Version,
                IsCorrection = true,
                CorrectsEventId = lastEvent?.Id,
                Reason = input.Reason.Trim(),
            });

            // NOTE: NEVER auto-delete any assigned replacement during correction (Scenario 13)!
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "attendance_record",
                SubjectId = intervalId,
                Action = "attendance_corrected",
                BeforeJson = JsonSerializer.Serialize(new { status = prevStatus, version = input.ExpectedVersion }, JsonOpts),
                AfterJson = JsonSerializer.Serialize(new { status = rec.Status, version = rec.Version, reason = input.Reason.Trim() }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpFacilityManagersAndEmployeeAsync(actor.FacilityId, [rec.EmployeeId], now, ct);
            await db.SaveChangesAsync(ct);

            var inc = await db.DeficitIncidents.AsNoTracking()
                .FirstOrDefaultAsync(x => x.SourceIntervalId == intervalId, ct);
            return await BuildMutationResultAsync(rec, interval, asg, 0, 0, inc, [], ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 4. Incidents: GET /v1/incidents, /candidates, /preview, /assign, /escalate
    // -------------------------------------------------------------------------
    public async Task<IncidentsListDto> ListIncidentsAsync(Account actor, DateOnly? date, string? status, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "عرض حوادث العجز متاح للمشرف أو المدير فقط.");

        var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
        var now = clock.UtcNow;

        IQueryable<DeficitIncident> q = db.DeficitIncidents
            .Where(i => i.FacilityId == actor.FacilityId && scopedLocs.Contains(i.LocationId));
        if (date.HasValue) q = q.Where(i => i.WorkDate == date.Value);
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(i => i.Status == status);

        var rows = await q.OrderByDescending(i => i.CreatedAt).Take(50).ToListAsync(ct);

        // Auto-finalize ended incidents so no incident stays open forever after shift end!
        var dirty = false;
        foreach (var inc in rows)
        {
            if (inc.Status is ("open" or "awaiting_replacement") && now >= inc.GapEndAt)
            {
                inc.Status = "ended_with_deficit";
                inc.ActualDeficitMinutes = Math.Max(0, (int)Math.Round((inc.GapEndAt - inc.GapStartAt).TotalMinutes));
                inc.UpdatedAt = now;
                inc.Version += 1;
                dirty = true;
            }
        }
        if (dirty) await db.SaveChangesAsync(ct);

        var locs = await db.Locations.AsNoTracking().Where(l => l.FacilityId == actor.FacilityId).ToDictionaryAsync(l => l.Id, ct);
        var emps = await db.Employees.AsNoTracking().Where(e => e.FacilityId == actor.FacilityId).ToDictionaryAsync(e => e.Id, ct);

        return new IncidentsListDto(rows.Select(inc => ToIncidentDto(inc, locs, emps, now)).ToList());
    }

    public async Task<IncidentCandidatesResponseDto> GetIncidentCandidatesAsync(Account actor, Guid incidentId, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "عرض المرشحين متاح للمشرف أو المدير فقط.");

        var inc = await db.DeficitIncidents.AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == incidentId && i.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "حادث العجز غير موجود.");

        var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
        if (!scopedLocs.Contains(inc.LocationId))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "الحادث خارج نطاق صلاحياتك.");

        var now = clock.UtcNow;
        var remStart = now > inc.GapStartAt ? now : inc.GapStartAt;
        var remEnd = inc.GapEndAt;

        var emps = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId && e.IsActive)
            .OrderBy(e => e.Code)
            .ToListAsync(ct);

        var quals = await db.EmployeeQualifications.AsNoTracking()
            .Where(q => q.LocationId == inc.LocationId)
            .ToListAsync(ct);

        var busy = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null &&
                        i.StartAt < remEnd && i.EndAt > remStart)
            .ToListAsync(ct);

        var items = new List<IncidentCandidateDto>();
        foreach (var e in emps)
        {
            string? reason = null;
            if (!quals.Any(q => q.EmployeeId == e.Id && q.ValidFrom <= remStart && (q.ValidTo == null || q.ValidTo.Value >= remEnd)))
                reason = "غير مؤهل لهذه النقطة خلال المقطع المتبقي.";
            else
            {
                var conflict = busy.FirstOrDefault(i => i.EmployeeId == e.Id);
                if (conflict is not null)
                {
                    reason = conflict.Kind switch
                    {
                        "rest" => "لديه يوم راحة في هذا التوقيت.",
                        "leave" => "لديه إجازة معتمدة في هذا التوقيت.",
                        "sick" => "في حالة مرضي خلال هذا التوقيت.",
                        _ => "لديه وردية متداخلة في هذا التوقيت.",
                    };
                }
            }
            items.Add(new IncidentCandidateDto(e.Id, e.Code, e.DisplayName, reason is null, reason));
        }

        items = items.OrderByDescending(x => x.Eligible).ThenBy(x => x.Code).ToList();
        return new IncidentCandidatesResponseDto(inc.Id, items);
    }

    public async Task<IncidentAssignPreviewDto> PreviewIncidentAssignmentAsync(
        Account actor,
        Guid incidentId,
        IncidentAssignRequestDto input,
        CancellationToken ct)
    {
        var cands = await GetIncidentCandidatesAsync(actor, incidentId, ct);
        var inc = await db.DeficitIncidents.AsNoTracking().FirstAsync(i => i.Id == incidentId, ct);
        var now = clock.UtcNow;
        var issues = new List<string>();
        if (now >= inc.GapEndAt) issues.Add("انتهت الوردية ولا يُسمح بالإسناد الرجعي.");
        var chosen = cands.Items.FirstOrDefault(c => c.EmployeeId == input.ReplacementEmployeeId);
        if (chosen is null || !chosen.Eligible)
            issues.Add(chosen?.IneligibleReasonAr ?? "المرشح غير مؤهل أو غير متاح.");

        var assignStart = input.StartAt.HasValue && input.StartAt.Value.ToUniversalTime() > inc.GapStartAt
            ? input.StartAt.Value.ToUniversalTime()
            : (now > inc.GapStartAt ? now : inc.GapStartAt);

        var pastMins = Math.Max(0, (int)Math.Round((assignStart - inc.GapStartAt).TotalMinutes));
        var remMins = Math.Max(0, (int)Math.Round((inc.GapEndAt - assignStart).TotalMinutes));
        return new IncidentAssignPreviewDto(inc.Id, issues.Count == 0, pastMins, remMins, issues);
    }

    public async Task<IncidentDetailDto> AssignIncidentReplacementAsync(
        Account actor,
        Guid incidentId,
        IncidentAssignRequestDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "إسناد البديل متاح للمشرف أو المدير فقط.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/incidents/{incidentId}/assign", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var inc = await db.DeficitIncidents
                .FirstOrDefaultAsync(i => i.Id == incidentId && i.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "حادث العجز غير موجود.");

            var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
            if (!scopedLocs.Contains(inc.LocationId))
                throw new ApiProblemException(403, "OUT_OF_SCOPE", "الحادث خارج نطاق صلاحياتك.");

            if (inc.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تم تحديث حادث العجز من جلسة أخرى.", inc.Version);

            if (inc.Status != "open")
                throw new ApiProblemException(409, "STALE_STATE", "تم إسناد بديل أو إغلاق هذا الحادث بالفعل.", inc.Version);

            if (now >= inc.GapEndAt)
                throw new ApiProblemException(422, "SHIFT_ENDED", "انتهت الوردية ولا يُسمح بالإسناد الرجعي.");

            var assignStart = input.StartAt.HasValue && input.StartAt.Value.ToUniversalTime() > inc.GapStartAt
                ? input.StartAt.Value.ToUniversalTime()
                : (now > inc.GapStartAt ? now : inc.GapStartAt);

            if (assignStart >= inc.GapEndAt)
                throw new ApiProblemException(422, "SHIFT_ENDED", "وقت بداية البديل بعد نهاية الوردية.");

            var repEmp = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == input.ReplacementEmployeeId && e.FacilityId == actor.FacilityId && e.IsActive, ct)
                ?? throw new ApiProblemException(422, "INELIGIBLE_REPLACEMENT", "البديل غير موجود أو غير نشط.");

            var isQualified = await db.EmployeeQualifications.AsNoTracking().AnyAsync(q =>
                q.EmployeeId == repEmp.Id && q.LocationId == inc.LocationId &&
                q.ValidFrom <= assignStart && (q.ValidTo == null || q.ValidTo.Value >= inc.GapEndAt), ct);
            if (!isQualified)
                throw new ApiProblemException(422, "INELIGIBLE_REPLACEMENT", "البديل غير مؤهل لهذه النقطة خلال المقطع المتبقي.");

            var hasConflict = await db.EmployeeIntervals.AsNoTracking().AnyAsync(i =>
                i.EmployeeId == repEmp.Id && i.SupersededAt == null &&
                i.StartAt < inc.GapEndAt && i.EndAt > assignStart, ct);
            if (hasConflict)
                throw new ApiProblemException(422, "REPLACEMENT_CONFLICT", "البديل لديه تعارض (وردية أو راحة أو إجازة أو مرضي) في هذا التوقيت.");

            var origAsg = await db.Assignments.FirstAsync(a => a.Id == inc.SourceAssignmentId, ct);
            var period = await db.SchedulePeriods.FirstAsync(p => p.Id == origAsg.PeriodId, ct);
            if (period.Status == "locked")
                throw new ApiProblemException(409, "PERIOD_LOCKED", "الفترة مقفلة.");

            var loc = await db.Locations.AsNoTracking().FirstAsync(l => l.Id == inc.LocationId, ct);

            // Create replacement Assignment + EmployeeInterval for [assignStart, gapEnd) — past minutes untouched!
            var repAsg = new Assignment
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                PeriodId = origAsg.PeriodId,
                LocationId = inc.LocationId,
                WorkDate = inc.WorkDate,
                StartAt = assignStart,
                EndAt = inc.GapEndAt,
                IsCustom = true,
                Version = 1,
                Origin = $"incident_replacement:{inc.Id}",
                LocationNameSnapshot = loc.Name,
            };
            db.Assignments.Add(repAsg);
            await db.SaveChangesAsync(ct);

            var repInterval = new EmployeeInterval
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                EmployeeId = repEmp.Id,
                Kind = "work",
                StartAt = assignStart,
                EndAt = inc.GapEndAt,
                AssignmentId = repAsg.Id,
                Source = $"incident_replacement:{inc.Id}",
            };
            db.EmployeeIntervals.Add(repInterval);
            await db.SaveChangesAsync(ct);

            // Scenario 12 Fault Injection Hook — if this throws, ONLY the replacement assignment rolls back,
            // while the original sick report & open incident (saved in its own prior transaction) remain 100% intact!
            faultInjector.AfterIncidentReplacementInsert(inc.Id);

            inc.Status = "awaiting_replacement";
            inc.ReplacementEmployeeId = repEmp.Id;
            inc.ReplacementIntervalId = repInterval.Id;
            inc.ReplacementAssignedAt = now;
            inc.Version += 1;
            inc.UpdatedAt = now;
            period.Version += 1;

            db.IncidentEvents.Add(new IncidentEvent
            {
                Id = Guid.NewGuid(),
                IncidentId = inc.Id,
                EventType = "replacement_assigned",
                ActorAccountId = actor.Id,
                Version = inc.Version,
                DetailsJson = JsonSerializer.Serialize(new { repEmpId = repEmp.Id, assignStart, gapEnd = inc.GapEndAt }, JsonOpts),
                At = now,
            });

            // Notify replacement WITHOUT leaking original employee's sick reason (Scenario 24!)
            var repAcc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.EmployeeId == repEmp.Id && a.IsActive, ct);
            if (repAcc is not null)
            {
                var notifId = Guid.NewGuid();
                db.Notifications.Add(new Notification
                {
                    Id = notifId,
                    FacilityId = actor.FacilityId,
                    RecipientAccountId = repAcc.Id,
                    Kind = "incident_replacement_assigned",
                    IncidentId = inc.Id,
                    TitleAr = "تكليف تغطية تشغيلية عاجلة",
                    BodyAr = $"تم إسناد تغطية لك في {loc.Name} يوم {inc.WorkDate:yyyy-MM-dd}. بانتظار تأكيد وصولك.",
                    CreatedAt = now,
                });
                db.OutboxEvents.Add(new OutboxEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    EventKey = $"incident_rep:{inc.Id}:v{inc.Version}:{repAcc.Id}",
                    EventType = "incident_replacement_assigned",
                    EntityId = inc.Id,
                    EntityVersion = inc.Version,
                    PayloadJson = JsonSerializer.Serialize(new { notifId, inc.Id, locName = loc.Name }, JsonOpts),
                    State = "pending",
                    Attempts = 0,
                    NextAttemptAt = now,
                    CreatedAt = now,
                });
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "deficit_incident",
                SubjectId = inc.Id,
                Action = "incident_replacement_assigned",
                AfterJson = JsonSerializer.Serialize(new { repEmp.Id, inc.Status, inc.Version }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpFacilityManagersAndEmployeeAsync(actor.FacilityId, [repEmp.Id], now, ct);
            await db.SaveChangesAsync(ct);

            var locs = await db.Locations.AsNoTracking().Where(l => l.FacilityId == actor.FacilityId).ToDictionaryAsync(l => l.Id, ct);
            var emps = await db.Employees.AsNoTracking().Where(e => e.FacilityId == actor.FacilityId).ToDictionaryAsync(e => e.Id, ct);
            return ToIncidentDto(inc, locs, emps, now);
        }, ct);
    }

    public async Task<IncidentDetailDto> EscalateIncidentAsync(
        Account actor,
        Guid incidentId,
        IncidentEscalateDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "إحالة الحادث متاحة للمشرف أو المدير فقط.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/incidents/{incidentId}/escalate", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var inc = await db.DeficitIncidents
                .FirstOrDefaultAsync(i => i.Id == incidentId && i.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "حادث العجز غير موجود.");

            if (inc.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الحادث.", inc.Version);

            inc.EscalatedAt = now;
            inc.EscalatedByAccountId = actor.Id;
            inc.EscalationNote = string.IsNullOrWhiteSpace(input.Note) ? "تعذّر إيجاد بديل." : input.Note.Trim();
            inc.Version += 1;
            inc.UpdatedAt = now;

            db.IncidentEvents.Add(new IncidentEvent
            {
                Id = Guid.NewGuid(),
                IncidentId = inc.Id,
                EventType = "escalated",
                ActorAccountId = actor.Id,
                Version = inc.Version,
                DetailsJson = JsonSerializer.Serialize(new { note = inc.EscalationNote }, JsonOpts),
                At = now,
            });

            var admins = await db.Accounts.AsNoTracking()
                .Where(a => a.FacilityId == actor.FacilityId && a.Role == "admin" && a.IsActive)
                .ToListAsync(ct);
            foreach (var adm in admins)
            {
                db.Notifications.Add(new Notification
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    RecipientAccountId = adm.Id,
                    Kind = "incident_escalated",
                    IncidentId = inc.Id,
                    TitleAr = "إحالة حادث عجز تشغيلي",
                    BodyAr = $"أحال {actor.DisplayName} حادث عجز ليوم {inc.WorkDate:yyyy-MM-dd}: {inc.EscalationNote}",
                    CreatedAt = now,
                });
            }

            await BumpFacilityManagersAndEmployeeAsync(actor.FacilityId, [], now, ct);
            await db.SaveChangesAsync(ct);

            var locs = await db.Locations.AsNoTracking().Where(l => l.FacilityId == actor.FacilityId).ToDictionaryAsync(l => l.Id, ct);
            var emps = await db.Employees.AsNoTracking().Where(e => e.FacilityId == actor.FacilityId).ToDictionaryAsync(e => e.Id, ct);
            return ToIncidentDto(inc, locs, emps, now);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private async Task<AttendanceMutationResultDto> BuildMutationResultAsync(
        AttendanceRecord rec,
        EmployeeInterval interval,
        Assignment asg,
        int preservedMins,
        int expectedRemMins,
        DeficitIncident? inc,
        IReadOnlyList<Guid> otherSameDay,
        CancellationToken ct)
    {
        var locs = await db.Locations.AsNoTracking().Where(l => l.FacilityId == rec.FacilityId).ToDictionaryAsync(l => l.Id, ct);
        var emps = await db.Employees.AsNoTracking().Where(e => e.FacilityId == rec.FacilityId).ToDictionaryAsync(e => e.Id, ct);
        var history = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.IntervalId == rec.IntervalId)
            .OrderBy(e => e.Version)
            .ToListAsync(ct);

        var item = new AttendanceItemDto(
            rec.IntervalId, rec.AssignmentId, rec.EmployeeId,
            emps.TryGetValue(rec.EmployeeId, out var emp) ? emp.DisplayName : string.Empty,
            rec.LocationId, asg.LocationNameSnapshot ?? (locs.TryGetValue(rec.LocationId, out var l) ? l.Name : string.Empty),
            rec.WorkDate.ToString("yyyy-MM-dd"),
            interval.StartAt, interval.EndAt, rec.Status, rec.Version,
            preservedMins,
            interval.Source.StartsWith("incident_replacement:", StringComparison.Ordinal),
            rec.EffectiveAt, rec.RecordedAt);

        return new AttendanceMutationResultDto(
            item, preservedMins, expectedRemMins,
            inc is null ? null : ToIncidentDto(inc, locs, emps, clock.UtcNow),
            otherSameDay,
            history.Select(h => new AttendanceEventDto(h.Id, h.Status, h.EffectiveAt, h.RecordedAt, h.Version, h.IsCorrection, h.CorrectsEventId, h.Reason)).ToList());
    }

    private static IncidentDetailDto ToIncidentDto(
        DeficitIncident inc,
        IReadOnlyDictionary<Guid, Location> locs,
        IReadOnlyDictionary<Guid, Employee> emps,
        DateTimeOffset now)
    {
        var phase = now >= inc.GapEndAt
            ? "ended"
            : now >= inc.GapStartAt
                ? "ongoing"
                : "upcoming";
        var remExpected = inc.Status is ("covered" or "ended_with_deficit")
            ? 0
            : Math.Max(0, (int)Math.Round((inc.GapEndAt - (now > inc.GapStartAt ? now : inc.GapStartAt)).TotalMinutes));

        return new IncidentDetailDto(
            inc.Id, inc.LocationId,
            locs.TryGetValue(inc.LocationId, out var loc) ? loc.Name : string.Empty,
            inc.WorkDate.ToString("yyyy-MM-dd"),
            inc.SourceIntervalId, inc.SourceAssignmentId,
            inc.GapStartAt, inc.GapEndAt, inc.RequiredCount,
            inc.Status, phase, remExpected, inc.ActualDeficitMinutes,
            inc.Version, inc.CreatedAt,
            inc.ReplacementEmployeeId,
            inc.ReplacementEmployeeId.HasValue && emps.TryGetValue(inc.ReplacementEmployeeId.Value, out var re) ? re.DisplayName : null,
            inc.ReplacementIntervalId, inc.ReplacementAssignedAt, inc.ReplacementArrivedAt,
            inc.EscalatedAt, inc.EscalationNote);
    }

    private async Task<HashSet<Guid>> GetScopedLocationIdsAsync(Account account, CancellationToken ct)
    {
        if (account.Role == "admin")
            return (await db.Locations.AsNoTracking().Where(l => l.FacilityId == account.FacilityId).Select(l => l.Id).ToListAsync(ct)).ToHashSet();
        return (await db.AccountScopes.AsNoTracking().Where(s => s.AccountId == account.Id).Select(s => s.LocationId).ToListAsync(ct)).ToHashSet();
    }

    private async Task LockFacilityAsync(Guid facilityId, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM facility WHERE id = {facilityId} FOR UPDATE", ct);

    private async Task BumpFacilityManagersAndEmployeeAsync(Guid facilityId, IEnumerable<Guid> empIds, DateTimeOffset now, CancellationToken ct)
    {
        var empIdList = empIds.Distinct().ToList();
        var accIds = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == facilityId && a.IsActive &&
                        (a.Role == "admin" || a.Role == "supervisor" || (a.EmployeeId != null && empIdList.Contains(a.EmployeeId.Value))))
            .Select(a => a.Id)
            .ToListAsync(ct);

        var existing = await db.ViewerRevisions.Where(v => accIds.Contains(v.AccountId)).ToListAsync(ct);
        var map = existing.ToDictionary(v => v.AccountId);
        foreach (var id in accIds)
        {
            if (map.TryGetValue(id, out var rev)) { rev.Revision += 1; rev.UpdatedAt = now; }
            else db.ViewerRevisions.Add(new ViewerRevision { AccountId = id, Revision = 2, UpdatedAt = now });
        }
    }

    private async Task<T> ExecuteIdempotentAsync<T>(
        Account account, Guid key, string method, string path, object payload, Func<Task<T>> action, CancellationToken ct)
    {
        var payloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts))));
        var now = clock.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.IdempotencyRecords.FirstOrDefaultAsync(r => r.AccountId == account.Id && r.Key == key, ct);
        if (existing is not null)
        {
            if (existing.Method != method || existing.Path != path || existing.PayloadHash != payloadHash)
                throw new ApiProblemException(409, "KEY_REUSED", "مفتاح منع التكرار مستخدم مسبقًا لطلب مختلف.");
            await tx.CommitAsync(ct);
            return JsonSerializer.Deserialize<T>(existing.ResponseJson, JsonOpts)!;
        }

        var result = await action();
        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            AccountId = account.Id,
            Key = key,
            Method = method,
            Path = path,
            PayloadHash = payloadHash,
            StatusCode = 200,
            ResponseJson = JsonSerializer.Serialize(result, JsonOpts),
            ExpiresAt = now.AddHours(48),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
