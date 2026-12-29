using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B3 Service: Daily Leave Quotas, Employee Leave Calendar, Normal & Emergency Leave Requests,
/// Atomic Seat Reservation, Coverage Impact Preview, Multi-Shift Replacement Decisions,
/// Cancellation/Withdrawal, Approved Leave Reversals, and Cross-Module B1/B2 Invalidation.
/// </summary>
public sealed class LeaveAndQuotaService(
    JadwalakDbContext db,
    IClock clock,
    IB3FaultInjector faultInjector)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // -------------------------------------------------------------------------
    // Shared Cross-Module Helpers (called under Facility Lock by B1, B2, and B3)
    // -------------------------------------------------------------------------
    public static async Task<int> ExpireOverdueLeavesUnderLockAsync(
        JadwalakDbContext db,
        Guid facilityId,
        DateTimeOffset now,
        string traceId,
        CancellationToken ct)
    {
        var overdue = await db.LeaveRequests
            .Where(l => l.FacilityId == facilityId && l.Status == "pending" && l.ExpiresAt <= now)
            .ToListAsync(ct);

        if (overdue.Count == 0) return 0;

        var empIds = overdue.Select(l => l.EmployeeId).Distinct().ToList();
        var accsByEmp = await db.Accounts.AsNoTracking()
            .Where(a => a.EmployeeId != null && empIds.Contains(a.EmployeeId.Value))
            .ToDictionaryAsync(a => a.EmployeeId!.Value, ct);

        var bumpIds = new HashSet<Guid>();
        foreach (var lr in overdue)
        {
            lr.Status = "expired";
            lr.Version += 1;
            lr.DecidedAt = now;
            lr.DecisionReason = "انتهت مهلة طلب الإجازة ببدء أول وردية في اليوم.";

            db.LeaveRequestEvents.Add(new LeaveRequestEvent
            {
                Id = Guid.NewGuid(),
                LeaveRequestId = lr.Id,
                Transition = "expired",
                ActorAccountId = null,
                Version = lr.Version,
                Reason = lr.DecisionReason,
                At = now,
            });

            if (accsByEmp.TryGetValue(lr.EmployeeId, out var acc))
            {
                bumpIds.Add(acc.Id);
                var body = lr.LeaveType == "normal"
                    ? $"انتهت مهلة طلب إجازتك العادية ليوم {lr.WorkDate:yyyy-MM-dd} وتم تحرير المقعد في الحصة."
                    : $"انتهت مهلة طلب إجازتك الطارئة ليوم {lr.WorkDate:yyyy-MM-dd}.";
                AddNotificationAndOutboxStatic(db, facilityId, acc.Id, "leave_expired", lr.Id, lr.Version, "انتهاء مهلة طلب الإجازة", body, now);
            }
        }

        if (bumpIds.Count > 0)
            await BumpViewerRevisionsStaticAsync(db, bumpIds, now, ct);

        await db.SaveChangesAsync(ct);
        return overdue.Count;
    }

    public static async Task<List<Guid>> InvalidateAffectedPendingLeavesUnderLockAsync(
        JadwalakDbContext db,
        Guid facilityId,
        IReadOnlyCollection<Guid> modifiedAssignmentIds,
        Guid actorAccountId,
        DateTimeOffset now,
        string traceId,
        CancellationToken ct)
    {
        if (modifiedAssignmentIds.Count == 0) return [];

        var impactedLeaveIds = await db.LeaveImpacts.AsNoTracking()
            .Where(i => modifiedAssignmentIds.Contains(i.AssignmentId))
            .Select(i => i.LeaveRequestId)
            .Distinct()
            .ToListAsync(ct);

        if (impactedLeaveIds.Count == 0) return [];

        var pendingLeaves = await db.LeaveRequests
            .Where(l => l.FacilityId == facilityId && l.Status == "pending" && impactedLeaveIds.Contains(l.Id))
            .ToListAsync(ct);

        if (pendingLeaves.Count == 0) return [];

        var empIds = pendingLeaves.Select(l => l.EmployeeId).Distinct().ToList();
        var accsByEmp = await db.Accounts.AsNoTracking()
            .Where(a => a.EmployeeId != null && empIds.Contains(a.EmployeeId.Value))
            .ToDictionaryAsync(a => a.EmployeeId!.Value, ct);

        var bumpIds = new HashSet<Guid>();
        var invalidatedIds = new List<Guid>();
        foreach (var lr in pendingLeaves)
        {
            lr.Status = "invalidated";
            lr.Version += 1;
            lr.DecidedAt = now;
            lr.DecisionReason = "تم تعديل أحد التكليفات المرتبطة بيوم الإجازة؛ يرجى إعادة التقديم عند الحاجة.";
            invalidatedIds.Add(lr.Id);

            db.LeaveRequestEvents.Add(new LeaveRequestEvent
            {
                Id = Guid.NewGuid(),
                LeaveRequestId = lr.Id,
                Transition = "invalidated",
                ActorAccountId = actorAccountId,
                Version = lr.Version,
                Reason = lr.DecisionReason,
                At = now,
            });

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = facilityId,
                ActorAccountId = actorAccountId,
                SubjectType = "leave_request",
                SubjectId = lr.Id,
                Action = "leave_invalidated",
                AfterJson = JsonSerializer.Serialize(new { lr.Version, lr.WorkDate, reason = lr.DecisionReason }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            if (accsByEmp.TryGetValue(lr.EmployeeId, out var acc))
            {
                bumpIds.Add(acc.Id);
                var body = lr.LeaveType == "normal"
                    ? $"تم إبطال طلب إجازتك العادية ليوم {lr.WorkDate:yyyy-MM-dd} لتغيّر التكليفات وتم تحرير المقعد."
                    : $"تم إبطال طلب إجازتك الطارئة ليوم {lr.WorkDate:yyyy-MM-dd} لتغيّر التكليفات.";
                AddNotificationAndOutboxStatic(db, facilityId, acc.Id, "leave_invalidated", lr.Id, lr.Version, "إبطال طلب إجازة", body, now);
            }
        }

        if (bumpIds.Count > 0)
            await BumpViewerRevisionsStaticAsync(db, bumpIds, now, ct);

        return invalidatedIds;
    }

    // -------------------------------------------------------------------------
    // 1. Quotas: GET /v1/quotas, POST /v1/quotas, PUT /v1/quotas/{id}
    // -------------------------------------------------------------------------
    public async Task<QuotasListDto> ListQuotasAsync(Account actor, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "عرض حصص الإجازات متاح للمشرف أو المدير فقط.");

        var now = clock.UtcNow;
        IQueryable<LeaveQuota> q = db.LeaveQuotas.AsNoTracking()
            .Where(x => x.FacilityId == actor.FacilityId);
        if (from.HasValue) q = q.Where(x => x.WorkDate >= from.Value);
        if (to.HasValue) q = q.Where(x => x.WorkDate <= to.Value);

        var quotas = await q.OrderBy(x => x.WorkDate).ToListAsync(ct);
        if (quotas.Count == 0) return new QuotasListDto([]);

        var dates = quotas.Select(x => x.WorkDate).Distinct().ToList();
        var liveNormalCounts = await db.LeaveRequests.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId &&
                        dates.Contains(l.WorkDate) &&
                        l.LeaveType == "normal" &&
                        (l.Status == "approved" || (l.Status == "pending" && l.ExpiresAt > now)))
            .GroupBy(l => l.WorkDate)
            .Select(g => new { WorkDate = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WorkDate, x => x.Count, ct);

        return new QuotasListDto(quotas.Select(x =>
        {
            var reserved = liveNormalCounts.TryGetValue(x.WorkDate, out var c) ? c : 0;
            return new QuotaDetailDto(
                x.Id, x.WorkDate.ToString("yyyy-MM-dd"), x.LeaveType,
                x.MaxCount, reserved, Math.Max(0, x.MaxCount - reserved),
                x.Version, x.UpdatedAt);
        }).ToList());
    }

    public async Task<QuotaDetailDto> CreateQuotaAsync(
        Account actor,
        CreateQuotaDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "إعداد حصص الإجازات متاح للمشرف أو المدير فقط.");

        if (!DateOnly.TryParse(input.WorkDate, out var workDate) || input.MaxCount < 0)
            throw new ApiProblemException(422, "INVALID_INPUT", "تاريخ الحصة أو السقف غير صالح.");
        if (input.LeaveType != "normal")
            throw new ApiProblemException(422, "INVALID_INPUT", "الحصة مخصصة للإجازات العادية فقط (الطارئ خارج الحصة).");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", "/v1/quotas", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var locked = await db.SchedulePeriods.AsNoTracking()
                .AnyAsync(p => p.FacilityId == actor.FacilityId && p.Status == "locked" && workDate >= p.StartDate && workDate <= p.EndDate, ct);
            if (locked)
                throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن تعديل حصة يوم داخل فترة مقفلة.");

            var exists = await db.LeaveQuotas.AnyAsync(
                x => x.FacilityId == actor.FacilityId && x.WorkDate == workDate && x.LeaveType == "normal", ct);
            if (exists)
                throw new ApiProblemException(409, "QUOTA_EXISTS", "توجد حصة مضبوطة بالفعل لهذا اليوم؛ استخدم التعديل.");

            var q = new LeaveQuota
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                WorkDate = workDate,
                LeaveType = "normal",
                MaxCount = input.MaxCount,
                Version = 1,
                UpdatedAt = now,
            };
            db.LeaveQuotas.Add(q);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "leave_quota",
                SubjectId = q.Id,
                Action = "quota_created",
                AfterJson = JsonSerializer.Serialize(new { workDate, q.MaxCount }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });
            await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
            await db.SaveChangesAsync(ct);

            return new QuotaDetailDto(q.Id, q.WorkDate.ToString("yyyy-MM-dd"), q.LeaveType, q.MaxCount, 0, q.MaxCount, q.Version, q.UpdatedAt);
        }, ct);
    }

    public async Task<QuotaDetailDto> UpdateQuotaAsync(
        Account actor,
        Guid quotaId,
        UpdateQuotaDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تعديل الحصة متاح للمشرف أو المدير فقط.");

        if (input.MaxCount < 0)
            throw new ApiProblemException(422, "INVALID_INPUT", "سقف الحصة لا يمكن أن يكون سالبًا.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "PUT", $"/v1/quotas/{quotaId}", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;
            await ExpireOverdueLeavesUnderLockAsync(db, actor.FacilityId, now, traceId, ct);

            var q = await db.LeaveQuotas
                .FirstOrDefaultAsync(x => x.Id == quotaId && x.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "الحصة غير موجودة.");

            var locked = await db.SchedulePeriods.AsNoTracking()
                .AnyAsync(p => p.FacilityId == actor.FacilityId && p.Status == "locked" && q.WorkDate >= p.StartDate && q.WorkDate <= p.EndDate, ct);
            if (locked)
                throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن تعديل حصة يوم داخل فترة مقفلة.");

            if (q.Version != input.ExpectedVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الحصة؛ يرجى التحديث.", q.Version);

            var reserved = await db.LeaveRequests.CountAsync(l =>
                l.FacilityId == actor.FacilityId &&
                l.WorkDate == q.WorkDate &&
                l.LeaveType == "normal" &&
                (l.Status == "pending" || l.Status == "approved"), ct);

            if (input.MaxCount < reserved)
            {
                throw new ApiProblemException(
                    422,
                    "QUOTA_BELOW_RESERVED",
                    $"لا يمكن خفض السقف ({input.MaxCount}) تحت عدد المقاعد المحجوزة حاليًا ({reserved}).");
            }

            var beforeMax = q.MaxCount;
            q.MaxCount = input.MaxCount;
            q.Version += 1;
            q.UpdatedAt = now;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "leave_quota",
                SubjectId = q.Id,
                Action = "quota_updated",
                BeforeJson = JsonSerializer.Serialize(new { maxCount = beforeMax }, JsonOpts),
                AfterJson = JsonSerializer.Serialize(new { maxCount = q.MaxCount, reserved, version = q.Version }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });
            await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
            await db.SaveChangesAsync(ct);

            return new QuotaDetailDto(q.Id, q.WorkDate.ToString("yyyy-MM-dd"), q.LeaveType, q.MaxCount, reserved, Math.Max(0, q.MaxCount - reserved), q.Version, q.UpdatedAt);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 2. GET /v1/me/leave-calendar?from=&to=
    // -------------------------------------------------------------------------
    public async Task<LeaveCalendarDto> GetMyLeaveCalendarAsync(
        Account account,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        if (to < from || (to.DayNumber - from.DayNumber + 1) > 31)
            throw new ApiProblemException(422, "INVALID_INPUT", "نطاق التاريخ يجب أن يكون بين يوم واحد و31 يومًا شاملًا.");

        var now = clock.UtcNow;
        var rev = (await db.ViewerRevisions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AccountId == account.Id, ct))?.Revision ?? 1;

        var periods = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == account.FacilityId && p.EndDate >= from && p.StartDate <= to)
            .ToListAsync(ct);

        var quotas = await db.LeaveQuotas.AsNoTracking()
            .Where(q => q.FacilityId == account.FacilityId && q.WorkDate >= from && q.WorkDate <= to && q.LeaveType == "normal")
            .ToDictionaryAsync(q => q.WorkDate, ct);

        var reservedByDate = await db.LeaveRequests.AsNoTracking()
            .Where(l => l.FacilityId == account.FacilityId &&
                        l.WorkDate >= from && l.WorkDate <= to &&
                        l.LeaveType == "normal" &&
                        (l.Status == "approved" || (l.Status == "pending" && l.ExpiresAt > now)))
            .GroupBy(l => l.WorkDate)
            .Select(g => new { WorkDate = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.WorkDate, x => x.Count, ct);

        var myLiveLeaves = account.EmployeeId is null
            ? new Dictionary<DateOnly, LeaveRequest>()
            : (await db.LeaveRequests.AsNoTracking()
                .Where(l => l.EmployeeId == account.EmployeeId.Value &&
                            l.WorkDate >= from && l.WorkDate <= to &&
                            (l.Status == "approved" || (l.Status == "pending" && l.ExpiresAt > now)))
                .ToListAsync(ct))
                .GroupBy(l => l.WorkDate)
                .ToDictionary(g => g.Key, g => g.First());

        var (rangeStartUtc, _) = CoverageEngine.CairoDayBoundsUtc(from.AddDays(-1));
        var (_, rangeEndUtc) = CoverageEngine.CairoDayBoundsUtc(to.AddDays(1));
        var myIntervals = account.EmployeeId is null
            ? new List<EmployeeInterval>()
            : await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.EmployeeId == account.EmployeeId.Value && i.SupersededAt == null && i.StartAt < rangeEndUtc && i.EndAt > rangeStartUtc)
                .ToListAsync(ct);

        var days = new List<LeaveCalendarDayDto>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var quota = quotas.TryGetValue(d, out var q) ? q : null;
            var reserved = reservedByDate.TryGetValue(d, out var r) ? r : 0;
            var remaining = quota is null ? (int?)null : Math.Max(0, quota.MaxCount - reserved);
            var quotaState = quota is null
                ? "unconfigured"
                : quota.MaxCount == 0
                    ? "zero"
                    : remaining > 0 ? "available" : "full";

            myLiveLeaves.TryGetValue(d, out var activeLeave);
            var period = periods.FirstOrDefault(p => d >= p.StartDate && d <= p.EndDate);
            var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(d);

            if (account.EmployeeId is null)
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "الحساب غير مرتبط بمنقذ.", null, null));
                continue;
            }
            if (period is null || period.Status == "draft")
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "الجدول غير منشور لهذا اليوم.", activeLeave?.Id, activeLeave?.Status));
                continue;
            }
            if (period.Status == "locked")
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "الفترة مقفلة.", activeLeave?.Id, activeLeave?.Status));
                continue;
            }
            if (activeLeave is not null)
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, activeLeave.LeaveType, "يوجد طلب إجازة حي لهذا اليوم بالفعل.", activeLeave.Id, activeLeave.Status));
                continue;
            }

            var hasRest = myIntervals.Any(i => i.Kind == "rest" && CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, dayStartUtc, dayEndUtc));
            if (hasRest)
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "يوم راحة أسبوعية — لا يحتاج إجازة.", null, null));
                continue;
            }

            var dayWork = myIntervals
                .Where(i => i.Kind == "work" && CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, dayStartUtc, dayEndUtc))
                .OrderBy(i => i.StartAt)
                .ToList();

            if (dayWork.Count == 0)
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "لا توجد وردية عمل في هذا اليوم.", null, null));
                continue;
            }

            var firstStart = dayWork.First().StartAt;
            if (now >= firstStart)
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), false, quotaState, quota?.MaxCount, remaining, null, "بدأت الوردية بالفعل؛ استخدم مسار الحضور.", null, null));
                continue;
            }

            var isNormalWindow = (firstStart - now) >= TimeSpan.FromHours(48);
            if (isNormalWindow)
            {
                var eligible = quotaState == "available";
                var unavailReason = quotaState switch
                {
                    "unconfigured" => "لم تُضبط حصة الإجازات العادية لهذا اليوم بعد.",
                    "zero" => "الحصة اليومية مضبوطة على صفر (مغلقة).",
                    "full" => "آخر مكان اتحجز — الحصة ممتلئة لهذا اليوم.",
                    _ => null,
                };
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), eligible, quotaState, quota?.MaxCount, remaining, "normal", unavailReason, null, null));
            }
            else
            {
                days.Add(new LeaveCalendarDayDto(d.ToString("yyyy-MM-dd"), true, quotaState, quota?.MaxCount, remaining, "emergency", null, null, null));
            }
        }

        return new LeaveCalendarDto(rev, now, days);
    }

    // -------------------------------------------------------------------------
    // 3. POST /v1/leaves (Create Leave Request with Atomic Seat Reservation)
    // -------------------------------------------------------------------------
    public async Task<LeaveRequestDetailDto> CreateLeaveAsync(
        Account account,
        CreateLeaveDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (account.EmployeeId is null)
            throw new ApiProblemException(403, "FORBIDDEN", "تقديم طلب الإجازة متاح للمنقذ المرتبط بحساب فقط.");

        if (!DateOnly.TryParse(input.WorkDate, out var workDate))
            throw new ApiProblemException(422, "INVALID_INPUT", "صيغة تاريخ الإجازة غير صالحة (YYYY-MM-DD).");

        return await ExecuteIdempotentAsync(account, idempotencyKey, "POST", "/v1/leaves", input, async () =>
        {
            await LockFacilityAsync(account.FacilityId, ct);
            var now = clock.UtcNow;

            // Expire overdue pending leaves FIRST before checking seats (Scenario 09)
            await ExpireOverdueLeavesUnderLockAsync(db, account.FacilityId, now, traceId, ct);

            var period = await db.SchedulePeriods.AsNoTracking()
                .FirstOrDefaultAsync(p => p.FacilityId == account.FacilityId && workDate >= p.StartDate && workDate <= p.EndDate, ct);
            if (period is null || period.Status == "draft")
                throw new ApiProblemException(422, "PERIOD_NOT_PUBLISHED", "لا يمكن طلب إجازة ليوم في جدول غير منشور.");
            if (period.Status == "locked")
                throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن طلب إجازة ليوم داخل فترة مقفلة.");

            var empId = account.EmployeeId.Value;
            var existingLive = await db.LeaveRequests.AsNoTracking()
                .AnyAsync(l => l.FacilityId == account.FacilityId && l.EmployeeId == empId && l.WorkDate == workDate &&
                               (l.Status == "pending" || l.Status == "approved"), ct);
            if (existingLive)
                throw new ApiProblemException(409, "DUPLICATE_LEAVE", "يوجد لديك طلب إجازة حي لهذا اليوم بالفعل.");

            var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(workDate);
            var myIntervals = await db.EmployeeIntervals.AsNoTracking()
                .Where(i => i.EmployeeId == empId && i.SupersededAt == null && i.StartAt < dayEndUtc && i.EndAt > dayStartUtc)
                .ToListAsync(ct);

            if (myIntervals.Any(i => i.Kind == "rest"))
                throw new ApiProblemException(422, "REST_DAY", "هذا اليوم يوم راحة أسبوعية ولا يقبل طلب إجازة.");

            if (myIntervals.Any(i => i.Kind == "leave"))
                throw new ApiProblemException(409, "DUPLICATE_LEAVE", "لديك إجازة معتمدة بالفعل في هذا اليوم.");

            var workIntervals = myIntervals.Where(i => i.Kind == "work" && i.AssignmentId.HasValue)
                .OrderBy(i => i.StartAt)
                .ToList();
            if (workIntervals.Count == 0)
                throw new ApiProblemException(422, "NO_WORK_SHIFT", "لا توجد وردية عمل مجدولة لك في هذا اليوم.");

            var asgIds = workIntervals.Select(i => i.AssignmentId!.Value).Distinct().ToList();
            var asgs = await db.Assignments.AsNoTracking()
                .Where(a => asgIds.Contains(a.Id) && a.CancelledAt == null)
                .ToDictionaryAsync(a => a.Id, ct);

            var validWork = workIntervals.Where(i => asgs.ContainsKey(i.AssignmentId!.Value)).ToList();
            if (validWork.Count == 0)
                throw new ApiProblemException(422, "NO_WORK_SHIFT", "لا توجد وردية عمل نشطة لك في هذا اليوم.");

            // Earliest start time of any shift intersecting this Cairo day (including overnight from yesterday)
            var firstShiftStartAt = validWork.Min(i => i.StartAt);
            if (now >= firstShiftStartAt)
                throw new ApiProblemException(422, "SHIFT_STARTED", "لا يمكن تقديم طلب إجازة بعد بداية أول وردية.");

            var normalCutoffAt = firstShiftStartAt.AddHours(-48);
            var isNormalWindow = now <= normalCutoffAt;

            // Server strictly determines leaveType (Scenario 03 & Section 4.2: never allow emergency to bypass full quota!)
            string resolvedType;
            Guid? quotaId = null;

            if (isNormalWindow)
            {
                if (string.Equals(input.RequestedType, "emergency", StringComparison.OrdinalIgnoreCase))
                    throw new ApiProblemException(422, "EMERGENCY_NOT_ALLOWED_BEFORE_48H", "قبل 48 ساعة من بداية الوردية يُقبل طلب الإجازة العادية فقط ولا يمكن اختيار طارئ لتجاوز الحصة.");

                resolvedType = "normal";
                var quota = await db.LeaveQuotas
                    .FirstOrDefaultAsync(q => q.FacilityId == account.FacilityId && q.WorkDate == workDate && q.LeaveType == "normal", ct);
                if (quota is null)
                    throw new ApiProblemException(422, "QUOTA_NOT_CONFIGURED", "لم تُضبط حصة الإجازات العادية لهذا اليوم بعد.");

                var reserved = await db.LeaveRequests.CountAsync(l =>
                    l.FacilityId == account.FacilityId && l.WorkDate == workDate && l.LeaveType == "normal" &&
                    (l.Status == "pending" || l.Status == "approved"), ct);

                if (quota.MaxCount == 0 || reserved >= quota.MaxCount)
                    throw new ApiProblemException(409, "QUOTA_FULL", "آخر مكان اتحجز — لا توجد مقاعد متاحة في حصة الإجازات العادية لهذا اليوم.");

                quotaId = quota.Id;
            }
            else
            {
                resolvedType = "emergency";
                if (string.IsNullOrWhiteSpace(input.PrivateReason))
                    throw new ApiProblemException(422, "EMERGENCY_REASON_REQUIRED", "الإجازة الطارئة (أقل من 48 ساعة قبل الوردية) تتطلب ذكر السبب.");
            }

            var lr = new LeaveRequest
            {
                Id = Guid.NewGuid(),
                FacilityId = account.FacilityId,
                EmployeeId = empId,
                WorkDate = workDate,
                LeaveType = resolvedType,
                Status = "pending",
                QuotaId = quotaId,
                PrivateReason = string.IsNullOrWhiteSpace(input.PrivateReason) ? null : input.PrivateReason.Trim(),
                FirstShiftStartAt = firstShiftStartAt,
                NormalCutoffAt = normalCutoffAt,
                ExpiresAt = firstShiftStartAt,
                CreatedByAccountId = account.Id,
                Version = 1,
                CreatedAt = now,
            };
            db.LeaveRequests.Add(lr);
            await db.SaveChangesAsync(ct);

            var impactedLocIds = new HashSet<Guid>();
            foreach (var wi in validWork)
            {
                var a = asgs[wi.AssignmentId!.Value];
                impactedLocIds.Add(a.LocationId);
                var affStart = wi.StartAt < dayStartUtc ? dayStartUtc : wi.StartAt;
                var affEnd = wi.EndAt > dayEndUtc ? dayEndUtc : wi.EndAt;
                db.LeaveImpacts.Add(new LeaveImpact
                {
                    Id = Guid.NewGuid(),
                    LeaveRequestId = lr.Id,
                    AssignmentId = a.Id,
                    AssignmentVersionSnapshot = a.Version,
                    LocationId = a.LocationId,
                    AffectedStartAt = affStart,
                    AffectedEndAt = affEnd,
                    OriginalEmployeeId = empId,
                });
            }

            db.LeaveRequestEvents.Add(new LeaveRequestEvent
            {
                Id = Guid.NewGuid(),
                LeaveRequestId = lr.Id,
                Transition = "submitted",
                ActorAccountId = account.Id,
                Version = 1,
                At = now,
            });

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = account.FacilityId,
                ActorAccountId = account.Id,
                SubjectType = "leave_request",
                SubjectId = lr.Id,
                Action = "leave_submitted",
                // NEVER write privateReason into public audit_event!
                AfterJson = JsonSerializer.Serialize(new { lr.WorkDate, lr.LeaveType, lr.QuotaId, impacts = validWork.Count }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            // Notify scoped supervisors & admins (without leaking private reason in public title)
            var reviewerIds = await GetScopedReviewerAccountIdsAsync(account.FacilityId, impactedLocIds, account.Id, ct);
            var bumpIds = new HashSet<Guid> { account.Id };
            foreach (var rid in reviewerIds)
            {
                bumpIds.Add(rid);
                AddNotificationAndOutboxStatic(
                    db, account.FacilityId, rid, "leave_submitted", lr.Id, lr.Version,
                    resolvedType == "emergency" ? "طلب إجازة طارئة جديد" : "طلب إجازة عادية جديد",
                    $"قدّم {account.DisplayName} طلب إجازة ({(resolvedType == "emergency" ? "طارئة" : "عادية")}) ليوم {workDate:yyyy-MM-dd}.",
                    now);
            }

            await BumpViewerRevisionsStaticAsync(db, bumpIds, now, ct);
            await db.SaveChangesAsync(ct);

            return await BuildLeaveDetailDtoAsync(lr, account, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 4. GET /v1/leaves?scope=mine|review & GET /v1/leaves/{id}
    // -------------------------------------------------------------------------
    public async Task<LeaveRequestsListDto> ListLeavesAsync(Account actor, string scope, CancellationToken ct)
    {
        IQueryable<LeaveRequest> q = db.LeaveRequests.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId);

        if (scope == "mine")
        {
            if (actor.EmployeeId is null) return new LeaveRequestsListDto([]);
            q = q.Where(l => l.EmployeeId == actor.EmployeeId.Value);
        }
        else if (scope == "review")
        {
            if (actor.Role is not ("supervisor" or "admin"))
                throw new ApiProblemException(403, "FORBIDDEN", "صندوق مراجعة الإجازات متاح للمشرف أو المدير فقط.");

            if (actor.Role == "supervisor")
            {
                var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
                var allImpacts = await db.LeaveImpacts.AsNoTracking().ToListAsync(ct);
                var allowedLeaveIds = allImpacts
                    .GroupBy(i => i.LeaveRequestId)
                    .Where(g => g.All(i => scopedLocs.Contains(i.LocationId)))
                    .Select(g => g.Key)
                    .ToHashSet();
                q = q.Where(l => allowedLeaveIds.Contains(l.Id));
            }
        }
        else
        {
            throw new ApiProblemException(400, "INVALID_INPUT", "قيمة scope يجب أن تكون mine أو review.");
        }

        var rows = await q.OrderByDescending(l => l.CreatedAt).Take(50).ToListAsync(ct);
        var items = new List<LeaveRequestDetailDto>();
        foreach (var lr in rows)
            items.Add(await BuildLeaveDetailDtoAsync(lr, actor, ct));
        return new LeaveRequestsListDto(items);
    }

    public async Task<LeaveRequestDetailDto> GetLeaveAsync(Account actor, Guid leaveId, CancellationToken ct)
    {
        var lr = await db.LeaveRequests.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب الإجازة غير موجود.");

        var isOwner = actor.EmployeeId.HasValue && actor.EmployeeId.Value == lr.EmployeeId;
        if (!isOwner)
        {
            if (actor.Role is not ("supervisor" or "admin"))
                throw new ApiProblemException(403, "FORBIDDEN", "لا تملك صلاحية عرض طلب إجازة زميل آخر.");

            if (actor.Role == "supervisor")
            {
                var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
                var impactLocs = await db.LeaveImpacts.AsNoTracking()
                    .Where(i => i.LeaveRequestId == lr.Id)
                    .Select(i => i.LocationId)
                    .ToListAsync(ct);
                if (impactLocs.Any(loc => !scopedLocs.Contains(loc)))
                    throw new ApiProblemException(403, "OUT_OF_SCOPE", "طلب الإجازة يشمل نقاطًا خارج نطاق صلاحياتك.");
            }
        }

        return await BuildLeaveDetailDtoAsync(lr, actor, ct);
    }

    // -------------------------------------------------------------------------
    // 5. POST /v1/leaves/{id}/preview (READ-ONLY — ZERO DB WRITES)
    // -------------------------------------------------------------------------
    public async Task<LeavePreviewDto> PreviewLeaveAsync(Account actor, Guid leaveId, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "معاينة أثر الإجازة متاحة للمشرف أو المدير فقط.");

        var lr = await db.LeaveRequests.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب الإجازة غير موجود.");

        if (actor.EmployeeId.HasValue && actor.EmployeeId.Value == lr.EmployeeId)
            throw new ApiProblemException(403, "SELF_APPROVAL", "لا يمكن للمشرف مراجعة أو اعتماد طلب إجازته الشخصية.");

        var impacts = await db.LeaveImpacts.AsNoTracking()
            .Where(i => i.LeaveRequestId == lr.Id)
            .ToListAsync(ct);

        var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
        if (impacts.Any(i => !scopedLocs.Contains(i.LocationId)))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "طلب الإجازة يشمل نقاطًا خارج نطاق صلاحياتك.");

        var now = clock.UtcNow;
        var blockingIssues = new List<string>();
        if (lr.Status != "pending")
            blockingIssues.Add("طلب الإجازة ليس في حالة انتظار.");
        if (lr.ExpiresAt <= now)
            blockingIssues.Add("انتهت مهلة الطلب ببدء أول وردية.");

        var asgIds = impacts.Select(i => i.AssignmentId).Distinct().ToList();
        var asgs = await db.Assignments.AsNoTracking()
            .Where(a => asgIds.Contains(a.Id) && a.CancelledAt == null)
            .ToDictionaryAsync(a => a.Id, ct);

        var locsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(lr.WorkDate);
        var windows = await db.CoverageWindows.AsNoTracking()
            .Where(w => w.FacilityId == actor.FacilityId && w.StartAt < dayEndUtc && w.EndAt > dayStartUtc)
            .ToListAsync(ct);

        var allDayAsgs = await db.Assignments.AsNoTracking()
            .Where(a => a.FacilityId == actor.FacilityId && a.CancelledAt == null && a.StartAt < dayEndUtc && a.EndAt > dayStartUtc)
            .ToDictionaryAsync(a => a.Id, ct);

        var allActiveIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null && i.StartAt < dayEndUtc.AddDays(1) && i.EndAt > dayStartUtc.AddDays(-1))
            .ToListAsync(ct);

        var allQuals = await db.EmployeeQualifications.AsNoTracking().ToListAsync(ct);
        var qualsByEmp = allQuals.GroupBy(q => q.EmployeeId).ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());
        var activeEmps = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == actor.FacilityId && e.IsActive)
            .OrderBy(e => e.Code)
            .ToListAsync(ct);

        var workBefore = allActiveIntervals
            .Where(i => i.Kind == "work" && i.AssignmentId.HasValue && allDayAsgs.ContainsKey(i.AssignmentId.Value))
            .Select(i => new WorkIntervalSlice(i.EmployeeId, allDayAsgs[i.AssignmentId!.Value].LocationId, i.StartAt, i.EndAt))
            .ToList();

        // Remove ONLY the requester's affected slices on this day in simulation
        var workWithoutRequester = new List<WorkIntervalSlice>();
        foreach (var w in workBefore)
        {
            if (w.EmployeeId != lr.EmployeeId)
            {
                workWithoutRequester.Add(w);
                continue;
            }
            // If overnight shift from yesterday extends into today, preserve yesterday's portion [StartAt, dayStartUtc)
            if (w.StartAt < dayStartUtc && w.EndAt > dayStartUtc)
                workWithoutRequester.Add(w with { EndAt = dayStartUtc });
            if (w.EndAt > dayEndUtc && w.StartAt < dayEndUtc)
                workWithoutRequester.Add(w with { StartAt = dayEndUtc });
        }

        var gaps = new List<LeaveGapPreviewDto>();
        var totalBefore = 0;
        var totalAfter = 0;

        foreach (var imp in impacts)
        {
            if (!asgs.TryGetValue(imp.AssignmentId, out var a))
            {
                blockingIssues.Add("أحد التكليفات المتأثرة تم إلغاؤه أو تعديله.");
                continue;
            }
            if (a.Version != imp.AssignmentVersionSnapshot)
                blockingIssues.Add($"تغيّرت نسخة التكليف في {locsById[a.LocationId].Name} منذ تقديم الطلب.");

            var locWindows = windows
                .Where(w => w.LocationId == a.LocationId)
                .Select(w => new CoverageWindowSlice(w.LocationId, w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen))
                .ToList();

            var (_, defBefore) = CoverageEngine.ComputeLocationCoverage(a.LocationId, locWindows, workBefore, qualsByEmp);
            var (_, defAfter) = CoverageEngine.ComputeLocationCoverage(a.LocationId, locWindows, workWithoutRequester, qualsByEmp);
            totalBefore += defBefore;
            totalAfter += defAfter;
            var needsReplacement = defAfter > defBefore;

            var candidates = new List<LeaveGapCandidateDto>();
            foreach (var emp in activeEmps)
            {
                if (emp.Id == lr.EmployeeId) continue;
                string? reason = null;
                if (actor.EmployeeId.HasValue && emp.Id == actor.EmployeeId.Value)
                {
                    reason = "لا يمكن للمشرف المعتمد إسناد البديل لنفسه.";
                }
                else if (!allQuals.Any(q => q.EmployeeId == emp.Id && q.LocationId == a.LocationId &&
                                            q.ValidFrom <= imp.AffectedStartAt &&
                                            (q.ValidTo == null || q.ValidTo.Value >= imp.AffectedEndAt)))
                {
                    reason = "غير مؤهل لهذه النقطة خلال كامل المقطع.";
                }
                else
                {
                    var conflict = allActiveIntervals.FirstOrDefault(i =>
                        i.EmployeeId == emp.Id &&
                        CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, imp.AffectedStartAt, imp.AffectedEndAt));
                    if (conflict is not null)
                    {
                        reason = conflict.Kind switch
                        {
                            "rest" => "لديه يوم راحة في هذا التوقيت.",
                            "leave" or "sick" => "لديه إجازة أو غياب في هذا التوقيت.",
                            _ => "لديه وردية متداخلة في هذا التوقيت.",
                        };
                    }
                }
                candidates.Add(new LeaveGapCandidateDto(emp.Id, emp.Code, emp.DisplayName, reason is null, reason));
            }
            candidates = candidates.OrderByDescending(c => c.Eligible).ThenBy(c => c.Code).ToList();

            gaps.Add(new LeaveGapPreviewDto(
                a.Id, a.Version, a.LocationId, a.LocationNameSnapshot ?? locsById[a.LocationId].Name,
                imp.AffectedStartAt, imp.AffectedEndAt, needsReplacement, defBefore, defAfter, candidates));
        }

        var affectedSwaps = await db.SwapRequests.AsNoTracking()
            .Where(s => s.FacilityId == actor.FacilityId &&
                        (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                        (asgIds.Contains(s.SourceAssignmentId) || asgIds.Contains(s.TargetAssignmentId)))
            .Select(s => s.Id)
            .ToListAsync(ct);

        return new LeavePreviewDto(
            lr.Id, lr.Version, blockingIssues.Count == 0,
            totalBefore, totalAfter, blockingIssues, gaps, affectedSwaps);
    }

    // -------------------------------------------------------------------------
    // 6. POST /v1/leaves/{id}/decision (Approve with Replacements / Reject — Atomic)
    // -------------------------------------------------------------------------
    public async Task<LeaveRequestDetailDto> DecideLeaveAsync(
        Account actor,
        Guid leaveId,
        DecideLeaveDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "اعتماد أو رفض الإجازة متاح للمشرف أو المدير فقط.");

        if (input.Decision is not ("approve" or "reject"))
            throw new ApiProblemException(422, "INVALID_INPUT", "القرار يجب أن يكون approve أو reject.");

        // Check expiration OUTSIDE rollbackable error path if expired so expiry commits cleanly (Scenario 09)
        await using (var expTx = await db.Database.BeginTransactionAsync(ct))
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var nowCheck = clock.UtcNow;
            var checkLr = await db.LeaveRequests.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct);
            if (checkLr is not null && checkLr.Status == "pending" && checkLr.ExpiresAt <= nowCheck)
            {
                await ExpireOverdueLeavesUnderLockAsync(db, actor.FacilityId, nowCheck, traceId, ct);
                await expTx.CommitAsync(ct);
                throw new ApiProblemException(409, "EXPIRED", "انتهت مهلة طلب الإجازة ببدء أول وردية وتم تحرير المقعد.", checkLr.Version);
            }
            await expTx.CommitAsync(ct);
        }
        db.ChangeTracker.Clear();

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/leaves/{leaveId}/decision", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var lr = await db.LeaveRequests
                .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب الإجازة غير موجود.");

            if (actor.EmployeeId.HasValue && actor.EmployeeId.Value == lr.EmployeeId)
                throw new ApiProblemException(403, "SELF_APPROVAL", "لا يمكن للمشرف اعتماد أو رفض طلب إجازته الشخصية.");

            var impacts = await db.LeaveImpacts
                .Where(i => i.LeaveRequestId == lr.Id)
                .ToListAsync(ct);

            var scopedLocs = await GetScopedLocationIdsAsync(actor, ct);
            if (impacts.Any(i => !scopedLocs.Contains(i.LocationId)))
                throw new ApiProblemException(403, "OUT_OF_SCOPE", "طلب الإجازة يشمل نقاطًا خارج نطاق صلاحياتك.");

            if (lr.Status != "pending")
                throw new ApiProblemException(409, "STALE_STATE", "طلب الإجازة لم يعد في حالة انتظار.", lr.Version);

            if (lr.Version != input.Version)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة طلب الإجازة؛ يرجى التحديث.", lr.Version);

            var empAcc = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.EmployeeId == lr.EmployeeId, ct);

            // --- REJECT PATH ---
            if (input.Decision == "reject")
            {
                lr.Status = "rejected";
                lr.Version += 1;
                lr.DecidedByAccountId = actor.Id;
                lr.DecidedAt = now;
                lr.DecisionReason = string.IsNullOrWhiteSpace(input.Reason) ? "تم رفض الطلب." : input.Reason.Trim();

                db.LeaveRequestEvents.Add(new LeaveRequestEvent
                {
                    Id = Guid.NewGuid(),
                    LeaveRequestId = lr.Id,
                    Transition = "rejected",
                    ActorAccountId = actor.Id,
                    Version = lr.Version,
                    Reason = lr.DecisionReason,
                    At = now,
                });
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    ActorAccountId = actor.Id,
                    SubjectType = "leave_request",
                    SubjectId = lr.Id,
                    Action = "leave_rejected",
                    AfterJson = JsonSerializer.Serialize(new { lr.Version, lr.WorkDate, lr.LeaveType }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });

                var bump = new HashSet<Guid> { actor.Id };
                if (empAcc is not null)
                {
                    bump.Add(empAcc.Id);
                    // Emergency leave NEVER shows "تحرير المقعد"!
                    var body = lr.LeaveType == "normal"
                        ? $"تم رفض طلب إجازتك العادية ليوم {lr.WorkDate:yyyy-MM-dd} وتم تحرير المقعد في الحصة."
                        : $"تم رفض طلب إجازتك الطارئة ليوم {lr.WorkDate:yyyy-MM-dd}.";
                    AddNotificationAndOutboxStatic(db, actor.FacilityId, empAcc.Id, "leave_rejected", lr.Id, lr.Version, "رفض طلب الإجازة", body, now);
                }
                await BumpViewerRevisionsStaticAsync(db, bump, now, ct);
                await db.SaveChangesAsync(ct);
                return await BuildLeaveDetailDtoAsync(lr, actor, ct);
            }

            // --- APPROVE PATH (All-or-Nothing Atomic Multi-Shift Replacements) ---
            var asgIds = impacts.Select(i => i.AssignmentId).Distinct().ToList();
            var asgs = await db.Assignments
                .Where(a => asgIds.Contains(a.Id) && a.CancelledAt == null)
                .ToDictionaryAsync(a => a.Id, ct);

            if (asgs.Count != asgIds.Count)
                throw new ApiProblemException(409, "STALE_VERSION", "تم إلغاء أحد التكليفات المرتبطة بالطلب؛ يرجى إعادة المعاينة.");

            var periodIds = asgs.Values.Select(a => a.PeriodId).Distinct().ToList();
            var periods = await db.SchedulePeriods.Where(p => periodIds.Contains(p.Id)).ToListAsync(ct);
            if (periods.Any(p => p.Status != "published"))
                throw new ApiProblemException(409, "PERIOD_LOCKED", "إحدى الفترات المرتبطة بالطلب مقفلة أو غير منشورة.");

            // Verify every assignment version still matches snapshot (prevents stale B1 swap / B2 edit race!)
            foreach (var imp in impacts)
            {
                var a = asgs[imp.AssignmentId];
                if (a.Version != imp.AssignmentVersionSnapshot)
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة أحد التكليفات منذ تقديم الطلب؛ يرجى إعادة المعاينة.", lr.Version);
            }

            var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(lr.WorkDate);
            var allActiveIntervals = await db.EmployeeIntervals
                .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null && i.StartAt < dayEndUtc.AddDays(1) && i.EndAt > dayStartUtc.AddDays(-1))
                .ToListAsync(ct);

            var allQuals = await db.EmployeeQualifications.AsNoTracking().ToListAsync(ct);
            var qualsByEmp = allQuals.GroupBy(q => q.EmployeeId).ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());
            var activeEmps = await db.Employees.AsNoTracking()
                .Where(e => e.FacilityId == actor.FacilityId && e.IsActive)
                .ToDictionaryAsync(e => e.Id, ct);

            var replacements = input.Replacements ?? [];

            // Validate ALL replacements as a combined set (Scenarios 12 & 13)
            var plannedRepIntervals = new List<(Guid EmpId, Guid LocId, Guid AssignmentId, DateTimeOffset Start, DateTimeOffset End)>();
            foreach (var rep in replacements)
            {
                if (!asgs.TryGetValue(rep.AssignmentId, out var a))
                    throw new ApiProblemException(422, "INVALID_REPLACEMENT", "الخانة المحددة للبديل غير تابعة لهذا الطلب.");
                if (a.Version != rep.ExpectedAssignmentVersion)
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الخانة؛ يرجى إعادة المعاينة.", a.Version);
                if (rep.ReplacementEmployeeId == lr.EmployeeId)
                    throw new ApiProblemException(422, "INVALID_REPLACEMENT", "لا يمكن اختيار صاحب الإجازة كبديل لنفسه.");
                if (actor.EmployeeId.HasValue && rep.ReplacementEmployeeId == actor.EmployeeId.Value)
                    throw new ApiProblemException(403, "SELF_APPROVAL", "لا يمكن للمشرف المعتمد اختيار نفسه كبديل.");
                if (!activeEmps.TryGetValue(rep.ReplacementEmployeeId, out var repEmp))
                    throw new ApiProblemException(422, "INELIGIBLE_REPLACEMENT", "البديل المختار غير موجود أو غير نشط.");

                var sUtc = rep.StartAt.ToUniversalTime();
                var eUtc = rep.EndAt.ToUniversalTime();
                if (eUtc <= sUtc)
                    throw new ApiProblemException(422, "INVALID_INPUT", "وقت نهاية البديل يجب أن يكون بعد وقت البداية.");

                if (!allQuals.Any(q => q.EmployeeId == repEmp.Id && q.LocationId == a.LocationId &&
                                       q.ValidFrom <= sUtc && (q.ValidTo == null || q.ValidTo.Value >= eUtc)))
                {
                    throw new ApiProblemException(422, "INELIGIBLE_REPLACEMENT", $"البديل {repEmp.DisplayName} غير مؤهل لهذه النقطة طوال المقطع.");
                }

                // Check conflict against existing active intervals (work, rest, leave, sick)
                var conflict = allActiveIntervals.FirstOrDefault(i =>
                    i.EmployeeId == repEmp.Id && CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, sUtc, eUtc));
                if (conflict is not null)
                    throw new ApiProblemException(422, "REPLACEMENT_CONFLICT", $"البديل {repEmp.DisplayName} لديه تعارض ({conflict.Kind}) في هذا التوقيت.");

                // Check conflict against OTHER replacements chosen in the SAME decision batch!
                if (plannedRepIntervals.Any(p => p.EmpId == repEmp.Id && CoverageEngine.IntervalsOverlap(p.Start, p.End, sUtc, eUtc)))
                    throw new ApiProblemException(422, "REPLACEMENT_DOUBLE_BOOKED", $"تم اختيار البديل {repEmp.DisplayName} في فترتين متداخلتين.");

                plannedRepIntervals.Add((repEmp.Id, a.LocationId, a.Id, sUtc, eUtc));
            }

            // Simulate full coverage before vs after with submitted replacements (Scenario 11 & 12)
            var windows = await db.CoverageWindows.AsNoTracking()
                .Where(w => w.FacilityId == actor.FacilityId && w.StartAt < dayEndUtc && w.EndAt > dayStartUtc)
                .ToListAsync(ct);

            var allDayAsgs = await db.Assignments.AsNoTracking()
                .Where(a => a.FacilityId == actor.FacilityId && a.CancelledAt == null && a.StartAt < dayEndUtc && a.EndAt > dayStartUtc)
                .ToDictionaryAsync(a => a.Id, ct);

            var workBefore = allActiveIntervals
                .Where(i => i.Kind == "work" && i.AssignmentId.HasValue && allDayAsgs.ContainsKey(i.AssignmentId.Value))
                .Select(i => new WorkIntervalSlice(i.EmployeeId, allDayAsgs[i.AssignmentId!.Value].LocationId, i.StartAt, i.EndAt))
                .ToList();

            var workAfter = new List<WorkIntervalSlice>();
            foreach (var w in workBefore)
            {
                if (w.EmployeeId != lr.EmployeeId)
                {
                    workAfter.Add(w);
                    continue;
                }
                if (w.StartAt < dayStartUtc && w.EndAt > dayStartUtc)
                    workAfter.Add(w with { EndAt = dayStartUtc });
                if (w.EndAt > dayEndUtc && w.StartAt < dayEndUtc)
                    workAfter.Add(w with { StartAt = dayEndUtc });
            }
            foreach (var pr in plannedRepIntervals)
                workAfter.Add(new WorkIntervalSlice(pr.EmpId, pr.LocId, pr.Start, pr.End));

            foreach (var locId in impacts.Select(i => i.LocationId).Distinct())
            {
                var locWindows = windows
                    .Where(w => w.LocationId == locId)
                    .Select(w => new CoverageWindowSlice(w.LocationId, w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen))
                    .ToList();
                var (_, defBefore) = CoverageEngine.ComputeLocationCoverage(locId, locWindows, workBefore, qualsByEmp);
                var (_, defAfter) = CoverageEngine.ComputeLocationCoverage(locId, locWindows, workAfter, qualsByEmp);
                if (defAfter > defBefore)
                {
                    throw new ApiProblemException(
                        422,
                        "INCOMPLETE_REPLACEMENTS",
                        $"لا يمكن اعتماد الإجازة بشكل جزئي؛ لا يزال هناك عجز إضافي ({defAfter - defBefore} دقيقة عجز لمنقذ) يحتاج إلى بديل.");
                }
            }

            // --- ATOMIC WRITE PHASE ---
            // 1. Supersede requester's work intervals on affected assignments (preserving adjacent day segment if overnight!)
            var requesterIntervals = allActiveIntervals
                .Where(i => i.EmployeeId == lr.EmployeeId && i.Kind == "work" && i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value))
                .ToList();

            foreach (var ri in requesterIntervals)
            {
                ri.SupersededAt = now;
            }
            await db.SaveChangesAsync(ct);

            // Preserve any portion of an overnight shift outside [dayStartUtc, dayEndUtc) (Scenario 17)
            foreach (var ri in requesterIntervals)
            {
                if (ri.StartAt < dayStartUtc && ri.EndAt > dayStartUtc)
                {
                    db.EmployeeIntervals.Add(new EmployeeInterval
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = actor.FacilityId,
                        EmployeeId = lr.EmployeeId,
                        Kind = "work",
                        StartAt = ri.StartAt,
                        EndAt = dayStartUtc,
                        AssignmentId = ri.AssignmentId,
                        Source = $"leave_boundary_keep:{lr.Id}",
                    });
                }
                if (ri.EndAt > dayEndUtc && ri.StartAt < dayEndUtc)
                {
                    db.EmployeeIntervals.Add(new EmployeeInterval
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = actor.FacilityId,
                        EmployeeId = lr.EmployeeId,
                        Kind = "work",
                        StartAt = dayEndUtc,
                        EndAt = ri.EndAt,
                        AssignmentId = ri.AssignmentId,
                        Source = $"leave_boundary_keep:{lr.Id}",
                    });
                }
            }

            // 2. Insert approved leave block for [dayStartUtc, dayEndUtc)
            db.EmployeeIntervals.Add(new EmployeeInterval
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                EmployeeId = lr.EmployeeId,
                Kind = "leave",
                StartAt = dayStartUtc,
                EndAt = dayEndUtc,
                AssignmentId = null,
                Source = $"leave:{lr.Id}",
            });
            await db.SaveChangesAsync(ct);

            // 3. Persist replacements & call IB3FaultInjector after the FIRST replacement (Scenario 14!)
            var didFirstRep = false;
            var repEmpIds = new HashSet<Guid>();
            foreach (var pr in plannedRepIntervals)
            {
                var origAsg = asgs[pr.AssignmentId];
                origAsg.Version += 1;

                db.EmployeeIntervals.Add(new EmployeeInterval
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    EmployeeId = pr.EmpId,
                    Kind = "work",
                    StartAt = pr.Start,
                    EndAt = pr.End,
                    AssignmentId = origAsg.Id,
                    Source = $"leave_replacement:{lr.Id}",
                });

                var imp = impacts.First(i => i.AssignmentId == origAsg.Id);
                imp.ReplacementEmployeeId = pr.EmpId;
                imp.ReplacementAssignmentId = origAsg.Id;
                imp.ReplacementStartAt = pr.Start;
                imp.ReplacementEndAt = pr.End;
                repEmpIds.Add(pr.EmpId);

                await db.SaveChangesAsync(ct);
                if (!didFirstRep)
                {
                    didFirstRep = true;
                    faultInjector.AfterFirstLeaveReplacement(lr.Id);
                }
            }

            // Bump versions of assignments even if no replacement was needed (surplus case)
            foreach (var a in asgs.Values)
            {
                if (!plannedRepIntervals.Any(p => p.AssignmentId == a.Id))
                    a.Version += 1;
            }

            // 4. Invalidate any open B1 swaps referencing affected assignments & release holds (Scenario 15)
            var affectedSwaps = await db.SwapRequests
                .Where(s => s.FacilityId == actor.FacilityId &&
                            (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                            (asgIds.Contains(s.SourceAssignmentId) || asgIds.Contains(s.TargetAssignmentId)))
                .ToListAsync(ct);

            var bumpIds = new HashSet<Guid> { actor.Id };
            if (affectedSwaps.Count > 0)
            {
                var swIds = affectedSwaps.Select(s => s.Id).ToList();
                var holds = await db.SwapHolds.Where(h => swIds.Contains(h.SwapRequestId)).ToListAsync(ct);
                db.SwapHolds.RemoveRange(holds);

                var partyIds = affectedSwaps.SelectMany(s => new[] { s.RequesterEmployeeId, s.CounterpartEmployeeId }).Distinct().ToList();
                var partyAccs = await db.Accounts.AsNoTracking()
                    .Where(a => a.EmployeeId != null && partyIds.Contains(a.EmployeeId.Value))
                    .ToDictionaryAsync(a => a.EmployeeId!.Value, ct);

                foreach (var sw in affectedSwaps)
                {
                    sw.Status = "invalidated";
                    sw.Version += 1;
                    sw.Reason = "تم إبطال التبديل لاعتماد إجازة على إحدى الخانتين.";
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
                    foreach (var pe in new[] { sw.RequesterEmployeeId, sw.CounterpartEmployeeId }.Distinct())
                    {
                        if (!partyAccs.TryGetValue(pe, out var pa)) continue;
                        bumpIds.Add(pa.Id);
                        AddNotificationAndOutboxStatic(db, actor.FacilityId, pa.Id, "swap_invalidated", null, sw.Version, "إبطال طلب التبديل", sw.Reason, now, swapId: sw.Id);
                    }
                }
            }

            // 5. Increment period version(s), approve leave, log event + audit + notifications
            foreach (var p in periods) p.Version += 1;

            lr.Status = "approved";
            lr.Version += 1;
            lr.DecidedByAccountId = actor.Id;
            lr.DecidedAt = now;
            lr.DecisionReason = string.IsNullOrWhiteSpace(input.Reason) ? "تم اعتماد الإجازة." : input.Reason.Trim();

            db.LeaveRequestEvents.Add(new LeaveRequestEvent
            {
                Id = Guid.NewGuid(),
                LeaveRequestId = lr.Id,
                Transition = "approved",
                ActorAccountId = actor.Id,
                Version = lr.Version,
                Reason = lr.DecisionReason,
                At = now,
            });

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "leave_request",
                SubjectId = lr.Id,
                Action = "leave_approved",
                AfterJson = JsonSerializer.Serialize(new { lr.Version, lr.WorkDate, lr.LeaveType, replacements = repEmpIds.Count, invalidatedSwaps = affectedSwaps.Count }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            if (empAcc is not null)
            {
                bumpIds.Add(empAcc.Id);
                AddNotificationAndOutboxStatic(
                    db, actor.FacilityId, empAcc.Id, "leave_approved", lr.Id, lr.Version,
                    "تم اعتماد إجازتك",
                    $"تم اعتماد إجازتك ليوم {lr.WorkDate:yyyy-MM-dd} وتحديث جدولك.",
                    now);
            }

            if (repEmpIds.Count > 0)
            {
                var repAccs = await db.Accounts.AsNoTracking()
                    .Where(a => a.EmployeeId != null && repEmpIds.Contains(a.EmployeeId.Value) && a.IsActive)
                    .ToListAsync(ct);
                foreach (var ra in repAccs)
                {
                    bumpIds.Add(ra.Id);
                    // NEVER leak requester's private reason to replacement!
                    AddNotificationAndOutboxStatic(
                        db, actor.FacilityId, ra.Id, "leave_replacement_assigned", lr.Id, lr.Version,
                        "تكليف وردية تغطية بديلة",
                        $"تم إسناد وردية تغطية لك يوم {lr.WorkDate:yyyy-MM-dd}. راجع جدولك للتفاصيل.",
                        now);
                }
            }

            var mgrIds = await db.Accounts.AsNoTracking()
                .Where(a => a.FacilityId == actor.FacilityId && (a.Role == "admin" || a.Role == "supervisor") && a.IsActive)
                .Select(a => a.Id)
                .ToListAsync(ct);
            foreach (var mid in mgrIds) bumpIds.Add(mid);

            await BumpViewerRevisionsStaticAsync(db, bumpIds, now, ct);
            await db.SaveChangesAsync(ct);

            return await BuildLeaveDetailDtoAsync(lr, actor, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 7. POST /v1/leaves/{id}/cancel (Self-Withdraw before 48h or Late Review)
    // -------------------------------------------------------------------------
    public async Task<LeaveRequestDetailDto> CancelLeaveAsync(
        Account actor,
        Guid leaveId,
        CancelLeaveDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/leaves/{leaveId}/cancel", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var lr = await db.LeaveRequests
                .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب الإجازة غير موجود.");

            var isOwner = actor.EmployeeId.HasValue && actor.EmployeeId.Value == lr.EmployeeId;
            var isReviewer = actor.Role is ("supervisor" or "admin") && !isOwner;
            if (!isOwner && !isReviewer)
                throw new ApiProblemException(403, "FORBIDDEN", "لا تملك صلاحية سحب هذا الطلب.");

            if (lr.Status != "pending")
                throw new ApiProblemException(409, "STALE_STATE", "لا يمكن سحب طلب غير معلّق.", lr.Version);

            if (lr.Version != input.Version)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الطلب.", lr.Version);

            // Employee within 48h cutoff OR supervisor approving late withdrawal -> withdrawn immediately
            if ((isOwner && now <= lr.NormalCutoffAt) || isReviewer)
            {
                lr.Status = "withdrawn";
                lr.Version += 1;
                lr.DecidedByAccountId = actor.Id;
                lr.DecidedAt = now;
                lr.DecisionReason = string.IsNullOrWhiteSpace(input.Reason) ? "تم سحب الطلب." : input.Reason.Trim();

                db.LeaveRequestEvents.Add(new LeaveRequestEvent
                {
                    Id = Guid.NewGuid(),
                    LeaveRequestId = lr.Id,
                    Transition = "withdrawn",
                    ActorAccountId = actor.Id,
                    Version = lr.Version,
                    Reason = lr.DecisionReason,
                    At = now,
                });
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    ActorAccountId = actor.Id,
                    SubjectType = "leave_request",
                    SubjectId = lr.Id,
                    Action = "leave_withdrawn",
                    AfterJson = JsonSerializer.Serialize(new { lr.Version, lr.WorkDate }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });
            }
            else
            {
                // Past 48h cutoff: record withdrawal request for supervisor review
                lr.WithdrawalRequestedAt = now;
                lr.Version += 1;
                db.LeaveRequestEvents.Add(new LeaveRequestEvent
                {
                    Id = Guid.NewGuid(),
                    LeaveRequestId = lr.Id,
                    Transition = "withdrawal_requested",
                    ActorAccountId = actor.Id,
                    Version = lr.Version,
                    Reason = input.Reason,
                    At = now,
                });
            }

            await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
            await db.SaveChangesAsync(ct);
            return await BuildLeaveDetailDtoAsync(lr, actor, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 8. Approved Leave Reversal: POST /v1/leaves/{id}/reversal & POST /v1/leave-reversals/{id}/decision
    // -------------------------------------------------------------------------
    public async Task<LeaveReversalsListDto> ListLeaveReversalsAsync(Account actor, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "مراجعة طلبات العدول متاحة للمشرف أو المدير فقط.");

        var rows = await db.LeaveReversals.AsNoTracking()
            .Where(r => r.FacilityId == actor.FacilityId)
            .OrderByDescending(r => r.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        return new LeaveReversalsListDto(rows.Select(ToReversalDto).ToList());
    }

    public async Task<LeaveReversalDetailDto> RequestReversalAsync(
        Account actor,
        Guid leaveId,
        RequestReversalDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/leaves/{leaveId}/reversal", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var lr = await db.LeaveRequests.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == leaveId && l.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب الإجازة غير موجود.");

            if (!actor.EmployeeId.HasValue || actor.EmployeeId.Value != lr.EmployeeId)
                throw new ApiProblemException(403, "FORBIDDEN", "صاحب الإجازة وحده يمكنه طلب العدول عنها.");
            if (lr.Status != "approved")
                throw new ApiProblemException(409, "STALE_STATE", "العدول متاح للإجازات المعتمدة فقط.", lr.Version);
            if (lr.Version != input.LeaveVersion)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الإجازة.", lr.Version);
            if (now >= lr.FirstShiftStartAt)
                throw new ApiProblemException(422, "SHIFT_STARTED", "لا يمكن طلب العدول بعد بدء العمل.");

            var hasPending = await db.LeaveReversals.AnyAsync(r => r.LeaveRequestId == lr.Id && r.Status == "pending", ct);
            if (hasPending)
                throw new ApiProblemException(409, "REVERSAL_ALREADY_PENDING", "يوجد طلب عدول معلّق لهذه الإجازة بالفعل.");

            var rev = new LeaveReversal
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                LeaveRequestId = lr.Id,
                RequestedByAccountId = actor.Id,
                Status = "pending",
                Reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim(),
                Version = 1,
                CreatedAt = now,
            };
            db.LeaveReversals.Add(rev);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "leave_reversal",
                SubjectId = rev.Id,
                Action = "leave_reversal_requested",
                AfterJson = JsonSerializer.Serialize(new { lr.Id, lr.WorkDate }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });
            await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
            await db.SaveChangesAsync(ct);

            return ToReversalDto(rev);
        }, ct);
    }

    public async Task<LeaveReversalDetailDto> DecideReversalAsync(
        Account actor,
        Guid reversalId,
        DecideReversalDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "قرار العدول متاح للمشرف أو المدير فقط.");

        if (input.Decision is not ("approve" or "reject"))
            throw new ApiProblemException(422, "INVALID_INPUT", "القرار يجب أن يكون approve أو reject.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/leave-reversals/{reversalId}/decision", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var rev = await db.LeaveReversals
                .FirstOrDefaultAsync(r => r.Id == reversalId && r.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب العدول غير موجود.");

            var lr = await db.LeaveRequests
                .FirstOrDefaultAsync(l => l.Id == rev.LeaveRequestId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "الإجازة الأصلية غير موجودة.");

            if (actor.EmployeeId.HasValue && actor.EmployeeId.Value == lr.EmployeeId)
                throw new ApiProblemException(403, "SELF_APPROVAL", "لا يمكن للمشرف اعتماد طلب عدول لإجازته الشخصية.");

            if (rev.Status != "pending")
                throw new ApiProblemException(409, "STALE_STATE", "طلب العدول ليس في حالة انتظار.", rev.Version);
            if (rev.Version != input.Version)
                throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة طلب العدول.", rev.Version);

            // Reject -> approved leave & quota seat remain 100% untouched!
            if (input.Decision == "reject")
            {
                rev.Status = "rejected";
                rev.Version += 1;
                rev.DecidedByAccountId = actor.Id;
                rev.DecidedAt = now;
                rev.DecisionReason = string.IsNullOrWhiteSpace(input.Reason) ? "تم رفض طلب العدول." : input.Reason.Trim();

                await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
                await db.SaveChangesAsync(ct);
                return ToReversalDto(rev);
            }

            // Approve -> explicit return plan, NEVER auto-displace an active replacement!
            if (now >= lr.FirstShiftStartAt)
                throw new ApiProblemException(422, "SHIFT_STARTED", "لا يمكن اعتماد العدول بعد بدء الوردية.");

            var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(lr.WorkDate);
            var leaveIntervals = await db.EmployeeIntervals
                .Where(i => i.EmployeeId == lr.EmployeeId && i.Kind == "leave" && i.SupersededAt == null &&
                            i.StartAt < dayEndUtc && i.EndAt > dayStartUtc)
                .ToListAsync(ct);

            foreach (var li in leaveIntervals)
                li.SupersededAt = now;
            await db.SaveChangesAsync(ct);

            // If explicit return slots provided, create new assignments for the returning employee
            // WITHOUT displacing any active replacement on the old slot!
            if (input.ReturnMode == "explicit_slots" && input.ReturnSlots is { Count: > 0 })
            {
                var period = await db.SchedulePeriods
                    .FirstOrDefaultAsync(p => p.FacilityId == actor.FacilityId && lr.WorkDate >= p.StartDate && lr.WorkDate <= p.EndDate, ct)
                    ?? throw new ApiProblemException(409, "PERIOD_NOT_FOUND", "الفترة غير موجودة.");
                if (period.Status == "locked")
                    throw new ApiProblemException(409, "PERIOD_LOCKED", "الفترة مقفلة.");

                var locsById = await db.Locations.AsNoTracking()
                    .Where(l => l.FacilityId == actor.FacilityId)
                    .ToDictionaryAsync(l => l.Id, ct);

                foreach (var rs in input.ReturnSlots)
                {
                    var sUtc = rs.StartAt.ToUniversalTime();
                    var eUtc = rs.EndAt.ToUniversalTime();
                    var newAsg = new Assignment
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = actor.FacilityId,
                        PeriodId = period.Id,
                        LocationId = rs.LocationId,
                        WorkDate = lr.WorkDate,
                        StartAt = sUtc,
                        EndAt = eUtc,
                        IsCustom = true,
                        Version = 1,
                        Origin = $"leave_reversal:{rev.Id}",
                        LocationNameSnapshot = locsById[rs.LocationId].Name,
                    };
                    db.Assignments.Add(newAsg);
                    await db.SaveChangesAsync(ct);

                    db.EmployeeIntervals.Add(new EmployeeInterval
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = actor.FacilityId,
                        EmployeeId = lr.EmployeeId,
                        Kind = "work",
                        StartAt = sUtc,
                        EndAt = eUtc,
                        AssignmentId = newAsg.Id,
                        Source = $"leave_reversal:{rev.Id}",
                    });
                }
                period.Version += 1;
            }

            // Transition approved leave -> withdrawn (frees the single quota seat once!)
            lr.Status = "withdrawn";
            lr.Version += 1;
            rev.Status = "approved";
            rev.Version += 1;
            rev.DecidedByAccountId = actor.Id;
            rev.DecidedAt = now;
            rev.DecisionReason = string.IsNullOrWhiteSpace(input.Reason) ? "تم اعتماد العدول عن الإجازة." : input.Reason.Trim();
            rev.ReturnPlanJson = JsonSerializer.Serialize(new { input.ReturnMode, slots = input.ReturnSlots ?? [] }, JsonOpts);

            db.LeaveRequestEvents.Add(new LeaveRequestEvent
            {
                Id = Guid.NewGuid(),
                LeaveRequestId = lr.Id,
                Transition = "reversal_approved",
                ActorAccountId = actor.Id,
                Version = lr.Version,
                Reason = rev.DecisionReason,
                At = now,
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "leave_reversal",
                SubjectId = rev.Id,
                Action = "leave_reversal_approved",
                AfterJson = rev.ReturnPlanJson,
                CorrelationId = traceId,
                At = now,
            });

            await BumpAllFacilityViewerRevisionsAsync(actor.FacilityId, now, ct);
            await db.SaveChangesAsync(ct);
            return ToReversalDto(rev);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // Internal Helpers
    // -------------------------------------------------------------------------
    private async Task<LeaveRequestDetailDto> BuildLeaveDetailDtoAsync(LeaveRequest lr, Account viewer, CancellationToken ct)
    {
        var emp = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == lr.EmployeeId, ct);
        var impacts = await db.LeaveImpacts.AsNoTracking().Where(i => i.LeaveRequestId == lr.Id).ToListAsync(ct);
        var events = await db.LeaveRequestEvents.AsNoTracking()
            .Where(e => e.LeaveRequestId == lr.Id)
            .OrderBy(e => e.At)
            .ToListAsync(ct);

        var locsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == lr.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var repIds = impacts.Where(i => i.ReplacementEmployeeId.HasValue).Select(i => i.ReplacementEmployeeId!.Value).Distinct().ToList();
        var repNames = repIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Employees.AsNoTracking()
                .Where(e => repIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);

        var isOwnerOrAuthorizedReviewer =
            (viewer.EmployeeId.HasValue && viewer.EmployeeId.Value == lr.EmployeeId) ||
            viewer.Role is ("supervisor" or "admin");

        return new LeaveRequestDetailDto(
            lr.Id, lr.EmployeeId, emp.DisplayName, lr.WorkDate.ToString("yyyy-MM-dd"),
            lr.LeaveType, lr.Status, lr.Version,
            lr.FirstShiftStartAt, lr.NormalCutoffAt, lr.ExpiresAt, lr.CreatedAt,
            impacts.Select(i => new LeaveImpactDto(
                i.Id, i.AssignmentId, i.AssignmentVersionSnapshot, i.LocationId,
                locsById.TryGetValue(i.LocationId, out var loc) ? loc.Name : string.Empty,
                i.AffectedStartAt, i.AffectedEndAt,
                i.ReplacementEmployeeId,
                i.ReplacementEmployeeId.HasValue && repNames.TryGetValue(i.ReplacementEmployeeId.Value, out var rn) ? rn : null,
                i.ReplacementStartAt, i.ReplacementEndAt)).ToList(),
            events.Select(e => new LeaveEventDto(e.Transition, e.Version, e.At, e.Reason)).ToList(),
            lr.QuotaId,
            isOwnerOrAuthorizedReviewer ? lr.PrivateReason : null,
            lr.DecisionReason,
            lr.WithdrawalRequestedAt,
            lr.DecidedAt);
    }

    private async Task<HashSet<Guid>> GetScopedLocationIdsAsync(Account account, CancellationToken ct)
    {
        if (account.Role == "admin")
            return (await db.Locations.AsNoTracking().Where(l => l.FacilityId == account.FacilityId).Select(l => l.Id).ToListAsync(ct)).ToHashSet();

        return (await db.AccountScopes.AsNoTracking().Where(s => s.AccountId == account.Id).Select(s => s.LocationId).ToListAsync(ct)).ToHashSet();
    }

    private async Task<List<Guid>> GetScopedReviewerAccountIdsAsync(Guid facilityId, HashSet<Guid> locIds, Guid excludeAccountId, CancellationToken ct)
    {
        var managers = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == facilityId && a.IsActive && a.Id != excludeAccountId && (a.Role == "admin" || a.Role == "supervisor"))
            .ToListAsync(ct);

        var scopes = await db.AccountScopes.AsNoTracking().ToListAsync(ct);
        var scopeByAcc = scopes.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());

        var result = new List<Guid>();
        foreach (var m in managers)
        {
            if (m.Role == "admin") { result.Add(m.Id); continue; }
            if (scopeByAcc.TryGetValue(m.Id, out var sc) && locIds.All(l => sc.Contains(l)))
                result.Add(m.Id);
        }
        return result;
    }

    private async Task LockFacilityAsync(Guid facilityId, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM facility WHERE id = {facilityId} FOR UPDATE", ct);

    private static void AddNotificationAndOutboxStatic(
        JadwalakDbContext db,
        Guid facilityId,
        Guid recipientAccountId,
        string kind,
        Guid? leaveId,
        long entityVersion,
        string titleAr,
        string bodyAr,
        DateTimeOffset now,
        Guid? swapId = null)
    {
        var notifId = Guid.NewGuid();
        db.Notifications.Add(new Notification
        {
            Id = notifId,
            FacilityId = facilityId,
            RecipientAccountId = recipientAccountId,
            Kind = kind,
            SwapId = swapId,
            LeaveId = leaveId,
            TitleAr = titleAr,
            BodyAr = bodyAr,
            CreatedAt = now,
        });

        var entityId = leaveId ?? swapId ?? notifId;
        db.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            EventKey = $"{kind}:{entityId}:v{entityVersion}:{recipientAccountId}:{notifId}",
            EventType = kind,
            EntityId = entityId,
            EntityVersion = entityVersion,
            PayloadJson = JsonSerializer.Serialize(new { notifId, recipientAccountId, kind, leaveId, swapId, titleAr }, JsonOpts),
            State = "pending",
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now,
        });
    }

    private async Task BumpAllFacilityViewerRevisionsAsync(Guid facilityId, DateTimeOffset now, CancellationToken ct)
    {
        var ids = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == facilityId && a.IsActive)
            .Select(a => a.Id)
            .ToListAsync(ct);
        await BumpViewerRevisionsStaticAsync(db, ids, now, ct);
    }

    private static async Task BumpViewerRevisionsStaticAsync(JadwalakDbContext db, IEnumerable<Guid> accountIds, DateTimeOffset now, CancellationToken ct)
    {
        var distinct = accountIds.Distinct().ToList();
        if (distinct.Count == 0) return;

        var existing = await db.ViewerRevisions.Where(v => distinct.Contains(v.AccountId)).ToListAsync(ct);
        var map = existing.ToDictionary(v => v.AccountId);
        foreach (var id in distinct)
        {
            if (map.TryGetValue(id, out var rev))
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

    private static LeaveReversalDetailDto ToReversalDto(LeaveReversal r) =>
        new(r.Id, r.LeaveRequestId, r.Status, r.Version, r.CreatedAt, r.Reason, r.DecisionReason, r.DecidedAt);
}
