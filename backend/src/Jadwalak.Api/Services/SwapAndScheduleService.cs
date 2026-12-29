using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// Implements all B1 schedule, swap-candidate, swap workflow, notification, and roster operations
/// strictly matching docs/contracts/Jadwalak-B1.openapi.yaml and Jadwalak-Backend.md Sections 5–8.
/// </summary>
public sealed class SwapAndScheduleService(
    JadwalakDbContext db,
    IClock clock,
    ISwapFaultInjector faultInjector)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // -------------------------------------------------------------------------
    // 1. GET /v1/me/revision
    // -------------------------------------------------------------------------
    public async Task<RevisionDto> GetRevisionAsync(Guid accountId, CancellationToken ct)
    {
        var rev = await db.ViewerRevisions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AccountId == accountId, ct);
        return new RevisionDto(rev?.Revision ?? 1, clock.UtcNow);
    }

    // -------------------------------------------------------------------------
    // 2. GET /v1/me/schedule?from=YYYY-MM-DD&to=YYYY-MM-DD (max 31 days inclusive)
    // -------------------------------------------------------------------------
    public async Task<ScheduleDto> GetMyScheduleAsync(
        Account account,
        Facility facility,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        if (to < from || (to.DayNumber - from.DayNumber + 1) > 31)
        {
            throw new ApiProblemException(422, "INVALID_INPUT", "نطاق التاريخ يجب أن يكون بين يوم واحد و31 يومًا شاملًا.");
        }

        var rev = (await db.ViewerRevisions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AccountId == account.Id, ct))?.Revision ?? 1;

        var periods = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == facility.Id && p.EndDate >= from && p.StartDate <= to)
            .ToListAsync(ct);

        var locationsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == facility.Id)
            .ToDictionaryAsync(l => l.Id, ct);

        var (rangeStartUtc, _) = CoverageEngine.CairoDayBoundsUtc(from);
        var (_, rangeEndUtc) = CoverageEngine.CairoDayBoundsUtc(to);

        var intervals = account.EmployeeId is null
            ? new List<EmployeeInterval>()
            : await db.EmployeeIntervals.AsNoTracking()
                .Where(i =>
                    i.EmployeeId == account.EmployeeId.Value &&
                    i.SupersededAt == null &&
                    i.StartAt < rangeEndUtc &&
                    i.EndAt > rangeStartUtc)
                .ToListAsync(ct);

        var assignmentIds = intervals
            .Where(i => i.AssignmentId.HasValue)
            .Select(i => i.AssignmentId!.Value)
            .Distinct()
            .ToList();

        var assignmentsById = assignmentIds.Count == 0
            ? new Dictionary<Guid, Assignment>()
            : await db.Assignments.AsNoTracking()
                .Where(a => assignmentIds.Contains(a.Id) && a.CancelledAt == null)
                .ToDictionaryAsync(a => a.Id, ct);

        var days = new List<DayDto>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var period = periods.FirstOrDefault(p => d >= p.StartDate && d <= p.EndDate);
            if (period is null || period.Status == "draft")
            {
                days.Add(new DayDto(d.ToString("yyyy-MM-dd"), "unpublished", Array.Empty<SlotDto>()));
                continue;
            }

            var (dayStartUtc, dayEndUtc) = CoverageEngine.CairoDayBoundsUtc(d);
            var daySlots = intervals
                .Where(i => i.Kind == "work" && i.AssignmentId.HasValue && assignmentsById.TryGetValue(i.AssignmentId.Value, out var a) && a.WorkDate == d)
                .Select(i =>
                {
                    var a = assignmentsById[i.AssignmentId!.Value];
                    var locName = a.LocationNameSnapshot ?? locationsById[a.LocationId].Name;
                    return ToSlotDto(a, locName);
                })
                .OrderBy(s => s.StartAt)
                .ToList();

            if (daySlots.Count > 0)
            {
                days.Add(new DayDto(d.ToString("yyyy-MM-dd"), "working", daySlots));
                continue;
            }

            var nonWork = intervals.FirstOrDefault(i =>
                i.Kind != "work" && CoverageEngine.IntervalsOverlap(i.StartAt, i.EndAt, dayStartUtc, dayEndUtc));

            var state = nonWork?.Kind switch
            {
                "rest" => "rest",
                "leave" => "leave",
                "sick" => "sick",
                _ => "unassigned",
            };
            days.Add(new DayDto(d.ToString("yyyy-MM-dd"), state, Array.Empty<SlotDto>()));
        }

        return new ScheduleDto(rev, clock.UtcNow, facility.TimeZone, days);
    }

    // -------------------------------------------------------------------------
    // 3. GET /v1/assignments/{id}/swap-candidates
    // -------------------------------------------------------------------------
    public async Task<CandidatesDto> GetSwapCandidatesAsync(Account account, Guid assignmentId, CancellationToken ct)
    {
        if (account.EmployeeId is null)
            throw new ApiProblemException(403, "FORBIDDEN", "هذا المسار متاح للمنقذ صاحب التكليف فقط.");

        var source = await db.Assignments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == assignmentId && a.CancelledAt == null, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "التكليف غير موجود.");

        var sourcePeriod = await db.SchedulePeriods.AsNoTracking().FirstOrDefaultAsync(p => p.Id == source.PeriodId, ct);
        if (sourcePeriod is null || sourcePeriod.Status != "published")
            throw new ApiProblemException(409, "PERIOD_NOT_PUBLISHED", "التبديل متاح للفترات المنشورة فقط.");

        var myInterval = await db.EmployeeIntervals.AsNoTracking()
            .FirstOrDefaultAsync(i => i.AssignmentId == assignmentId && i.SupersededAt == null && i.Kind == "work", ct);

        if (myInterval is null || myInterval.EmployeeId != account.EmployeeId.Value)
            throw new ApiProblemException(403, "FORBIDDEN", "لا تملك هذا التكليف.");

        var now = clock.UtcNow;
        if (source.StartAt <= now)
            throw new ApiProblemException(422, "SHIFT_STARTED", "لا يمكن طلب تبديل بعد بداية الوردية.");

        var locationsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == source.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var activeHolds = await db.SwapHolds.AsNoTracking().Select(h => h.AssignmentId).ToHashSetAsync(ct);
        if (activeHolds.Contains(source.Id))
            throw new ApiProblemException(409, "HOLD_CONFLICT", "هذا التكليف محجوز بالفعل في طلب تبديل مفتوح.");

        var publishedPeriodIds = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == source.FacilityId && p.Status == "published")
            .Select(p => p.Id)
            .ToListAsync(ct);

        var sameDayAssignments = await db.Assignments.AsNoTracking()
            .Where(a => a.FacilityId == source.FacilityId && publishedPeriodIds.Contains(a.PeriodId) && a.CancelledAt == null && a.WorkDate == source.WorkDate && a.Id != source.Id && a.StartAt > now)
            .ToListAsync(ct);

        var sameDayIds = sameDayAssignments.Select(a => a.Id).ToList();
        var activeWorkIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.AssignmentId.HasValue && sameDayIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null && i.Kind == "work")
            .ToListAsync(ct);

        var employeesById = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == source.FacilityId && e.IsActive)
            .ToDictionaryAsync(e => e.Id, ct);

        var quals = await db.EmployeeQualifications.AsNoTracking()
            .Where(q => q.ValidFrom <= now && (q.ValidTo == null || q.ValidTo >= now))
            .ToListAsync(ct);
        var qualsByEmp = quals.GroupBy(q => q.EmployeeId).ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());

        var allActiveIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == source.FacilityId && i.SupersededAt == null)
            .ToListAsync(ct);

        var items = new List<CandidateDto>();
        foreach (var target in sameDayAssignments)
        {
            if (activeHolds.Contains(target.Id)) continue;
            var targetInterval = activeWorkIntervals.FirstOrDefault(i => i.AssignmentId == target.Id);
            if (targetInterval is null || targetInterval.EmployeeId == account.EmployeeId.Value) continue;
            if (!employeesById.TryGetValue(targetInterval.EmployeeId, out var peer)) continue;
            if (peer.SwapAvailability == "no") continue;

            // Reject operationally identical slot (same location & same start/end)
            if (target.LocationId == source.LocationId && target.StartAt == source.StartAt && target.EndAt == source.EndAt)
                continue;

            // Check mutual qualification
            if (!qualsByEmp.TryGetValue(account.EmployeeId.Value, out var myQuals) || !myQuals.Contains(target.LocationId))
                continue;
            if (!qualsByEmp.TryGetValue(peer.Id, out var peerQuals) || !peerQuals.Contains(source.LocationId))
                continue;

            // Simulate removing both old intervals and checking against remaining intervals
            var requesterConflict = allActiveIntervals.Any(i =>
                i.EmployeeId == account.EmployeeId.Value &&
                i.Id != myInterval.Id &&
                CoverageEngine.IntervalsOverlap(target.StartAt, target.EndAt, i.StartAt, i.EndAt));
            if (requesterConflict) continue;

            var peerConflict = allActiveIntervals.Any(i =>
                i.EmployeeId == peer.Id &&
                i.Id != targetInterval.Id &&
                CoverageEngine.IntervalsOverlap(source.StartAt, source.EndAt, i.StartAt, i.EndAt));
            if (peerConflict) continue;

            items.Add(new CandidateDto(
                Name: peer.DisplayName,
                Availability: peer.SwapAvailability == "yes" ? "yes" : "unknown",
                Slot: ToSlotDto(target, locationsById[target.LocationId].Name)));
        }

        // Section 7: Prioritize "yes" over "unknown"
        var ordered = items
            .OrderBy(i => i.Availability == "yes" ? 0 : 1)
            .ThenBy(i => i.Slot.StartAt)
            .ThenBy(i => i.Name)
            .ToList();

        return new CandidatesDto(ToSlotDto(source, locationsById[source.LocationId].Name), ordered);
    }

    // -------------------------------------------------------------------------
    // 4. POST /v1/swaps (Request Swap + Hold Both Slots)
    // -------------------------------------------------------------------------
    public async Task<SwapDto> RequestSwapAsync(
        Account account,
        NewSwapDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (account.EmployeeId is null)
            throw new ApiProblemException(403, "FORBIDDEN", "فقط المنقذ يمكنه طلب تبديل لورديته.");

        return await ExecuteIdempotentMutationAsync(
            account,
            idempotencyKey,
            "POST",
            "/v1/swaps",
            input,
            async () =>
            {
                await LockFacilityAsync(account.FacilityId, ct);
                var now = clock.UtcNow;

                // Expire any overdue swaps before checking holds (Section 7)
                await ExpireOverdueSwapsUnderLockAsync(account.FacilityId, now, traceId, ct);

                var source = await db.Assignments.FirstOrDefaultAsync(a => a.Id == input.SourceId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "التكليف المصدر غير موجود.");
                var target = await db.Assignments.FirstOrDefaultAsync(a => a.Id == input.TargetId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "التكليف المستهدف غير موجود.");

                if (source.Version != input.SourceVersion)
                    throw new ApiProblemException(409, "STALE_VERSION", "تم تحديث نسخة التكليف المصدر.", source.Version);
                if (target.Version != input.TargetVersion)
                    throw new ApiProblemException(409, "STALE_VERSION", "تم تحديث نسخة التكليف المستهدف.", target.Version);

                var sourcePeriod = await db.SchedulePeriods.AsNoTracking().FirstAsync(p => p.Id == source.PeriodId, ct);
                var targetPeriod = await db.SchedulePeriods.AsNoTracking().FirstAsync(p => p.Id == target.PeriodId, ct);
                if (sourcePeriod.Status != "published" || targetPeriod.Status != "published")
                    throw new ApiProblemException(422, "UNPUBLISHED_PERIOD", "التبديل متاح للتكليفات المنشورة فقط.");

                if (source.WorkDate != target.WorkDate)
                    throw new ApiProblemException(422, "DIFFERENT_WORK_DATE", "يجب أن يكون للتكليفين نفس تاريخ البداية المحلي.");

                if (source.LocationId == target.LocationId && source.StartAt == target.StartAt && source.EndAt == target.EndAt)
                    throw new ApiProblemException(422, "IDENTICAL_SLOT", "لا يوجد فرق تشغيلي بين الخانتين.");

                if (source.StartAt <= now || target.StartAt <= now)
                    throw new ApiProblemException(422, "SHIFT_STARTED", "أحد التكليفين قد بدأ بالفعل.");

                var sourceInt = await db.EmployeeIntervals.FirstOrDefaultAsync(
                    i => i.AssignmentId == source.Id && i.SupersededAt == null && i.Kind == "work", ct);
                var targetInt = await db.EmployeeIntervals.FirstOrDefaultAsync(
                    i => i.AssignmentId == target.Id && i.SupersededAt == null && i.Kind == "work", ct);

                if (sourceInt is null || sourceInt.EmployeeId != account.EmployeeId.Value)
                    throw new ApiProblemException(403, "FORBIDDEN", "لا تملك التكليف المصدر.");
                if (targetInt is null || targetInt.EmployeeId == account.EmployeeId.Value)
                    throw new ApiProblemException(422, "SAME_EMPLOYEE", "لا يمكن التبديل مع نفس الموظف.");

                var peer = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == targetInt.EmployeeId, ct);
                if (!peer.IsActive || peer.SwapAvailability == "no")
                    throw new ApiProblemException(422, "COUNTERPART_UNAVAILABLE", "الزميل غير متاح للتبديل.");

                var holdExists = await db.SwapHolds.AnyAsync(
                    h => h.AssignmentId == source.Id || h.AssignmentId == target.Id, ct);
                if (holdExists)
                    throw new ApiProblemException(409, "HOLD_CONFLICT", "أحد التكليفين محجوز بالفعل في طلب تبديل مفتوح.");

                await ValidateSwapEligibilityAndOverlapAsync(
                    source.FacilityId,
                    sourceInt,
                    targetInt,
                    source,
                    target,
                    now,
                    ct);

                var policy = await db.PolicyVersions.AsNoTracking()
                    .Where(p => p.FacilityId == source.FacilityId)
                    .OrderByDescending(p => p.EffectiveFrom)
                    .FirstAsync(ct);

                var earliestStart = source.StartAt < target.StartAt ? source.StartAt : target.StartAt;
                var byHours = now.AddHours(policy.SwapExpiryHours);
                var expiresAt = byHours < earliestStart ? byHours : earliestStart;

                var locNames = await db.Locations.AsNoTracking()
                    .Where(l => l.Id == source.LocationId || l.Id == target.LocationId)
                    .ToDictionaryAsync(l => l.Id, l => l.Name, ct);

                var sourceSlot = ToSlotDto(source, locNames[source.LocationId]);
                var targetSlot = ToSlotDto(target, locNames[target.LocationId]);

                var swapId = Guid.NewGuid();
                var swap = new SwapRequest
                {
                    Id = swapId,
                    FacilityId = source.FacilityId,
                    RequesterEmployeeId = sourceInt.EmployeeId,
                    CounterpartEmployeeId = targetInt.EmployeeId,
                    SourceAssignmentId = source.Id,
                    SourceVersionSnapshot = source.Version,
                    TargetAssignmentId = target.Id,
                    TargetVersionSnapshot = target.Version,
                    SourceSnapshotJson = JsonSerializer.Serialize(sourceSlot, JsonOpts),
                    TargetSnapshotJson = JsonSerializer.Serialize(targetSlot, JsonOpts),
                    Status = "pending_counterpart",
                    ExpiresAt = expiresAt,
                    Version = 1,
                    Note = input.Note?.Trim(),
                    CreatedAt = now,
                };
                db.SwapRequests.Add(swap);
                await db.SaveChangesAsync(ct);

                db.SwapHolds.AddRange(
                    new SwapHold { AssignmentId = source.Id, SwapRequestId = swapId, CreatedAt = now },
                    new SwapHold { AssignmentId = target.Id, SwapRequestId = swapId, CreatedAt = now });

                db.RequestEvents.Add(new RequestEvent
                {
                    Id = Guid.NewGuid(),
                    SwapRequestId = swapId,
                    Transition = "requested",
                    ActorAccountId = account.Id,
                    Version = 1,
                    At = now,
                });

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = source.FacilityId,
                    ActorAccountId = account.Id,
                    SubjectType = "swap_request",
                    SubjectId = swapId,
                    Action = "swap_requested",
                    AfterJson = JsonSerializer.Serialize(new { swapId, status = swap.Status, version = 1 }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });

                var peerAccount = await db.Accounts.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.EmployeeId == targetInt.EmployeeId && a.IsActive, ct);
                if (peerAccount is not null)
                {
                    AddNotificationAndOutbox(source.FacilityId, peerAccount.Id, "swap_requested", swapId, 1, now);
                    await BumpViewerRevisionsAsync([account.Id, peerAccount.Id], now, ct);
                }
                else
                {
                    await BumpViewerRevisionsAsync([account.Id], now, ct);
                }

                await db.SaveChangesAsync(ct);
                return await BuildSwapDtoAsync(swap, account, ct);
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // 5. GET /v1/swaps?scope=mine|review
    // -------------------------------------------------------------------------
    public async Task<SwapsDto> ListSwapsAsync(Account account, string scope, string? cursor, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 50);
        IQueryable<SwapRequest> query = db.SwapRequests.AsNoTracking()
            .Where(s => s.FacilityId == account.FacilityId);

        if (scope == "mine")
        {
            if (account.EmployeeId is null)
                return new SwapsDto(Array.Empty<SwapDto>());
            var empId = account.EmployeeId.Value;
            query = query.Where(s => s.RequesterEmployeeId == empId || s.CounterpartEmployeeId == empId);
        }
        else if (scope == "review")
        {
            if (account.Role is not ("supervisor" or "admin"))
                throw new ApiProblemException(403, "FORBIDDEN", "صندوق المراجعة متاح للمشرفين والمدير فقط.");

            var scopedLocs = await db.AccountScopes.AsNoTracking()
                .Where(s => s.AccountId == account.Id)
                .Select(s => s.LocationId)
                .ToListAsync(ct);

            var scopedAssignments = db.Assignments.AsNoTracking()
                .Where(a => scopedLocs.Contains(a.LocationId))
                .Select(a => a.Id);

            query = query.Where(s =>
                scopedAssignments.Contains(s.SourceAssignmentId) &&
                scopedAssignments.Contains(s.TargetAssignmentId));
        }
        else
        {
            throw new ApiProblemException(422, "INVALID_INPUT", "قيمة scope يجب أن تكون mine أو review.");
        }

        if (!string.IsNullOrWhiteSpace(cursor) && DateTimeOffset.TryParse(cursor, out var cursorTs))
        {
            query = query.Where(s => s.CreatedAt < cursorTs);
        }

        var rows = await query
            .OrderByDescending(s => s.CreatedAt)
            .Take(limit + 1)
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            nextCursor = rows[limit - 1].CreatedAt.ToString("O");
            rows = rows.Take(limit).ToList();
        }

        var dtos = new List<SwapDto>(rows.Count);
        foreach (var r in rows)
            dtos.Add(await BuildSwapDtoAsync(r, account, ct));

        return new SwapsDto(dtos, nextCursor);
    }

    // -------------------------------------------------------------------------
    // 6. GET /v1/swaps/{id}
    // -------------------------------------------------------------------------
    public async Task<SwapDto> GetSwapAsync(Account account, Guid swapId, CancellationToken ct)
    {
        var swap = await db.SwapRequests.AsNoTracking().FirstOrDefaultAsync(s => s.Id == swapId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب التبديل غير موجود.");

        if (!await CanViewSwapAsync(account, swap, ct))
            throw new ApiProblemException(404, "NOT_FOUND", "طلب التبديل غير موجود.");

        return await BuildSwapDtoAsync(swap, account, ct);
    }

    // -------------------------------------------------------------------------
    // 7. POST /v1/swaps/{id}/reply (Counterpart Only)
    // -------------------------------------------------------------------------
    public async Task<SwapDto> ReplySwapAsync(
        Account account,
        Guid swapId,
        ReplyDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (input.Decision is not ("accept" or "reject"))
            throw new ApiProblemException(422, "INVALID_INPUT", "القرار يجب أن يكون accept أو reject.");

        return await ExecuteIdempotentMutationAsync(
            account,
            idempotencyKey,
            "POST",
            $"/v1/swaps/{swapId}/reply",
            input,
            async () =>
            {
                await LockFacilityAsync(account.FacilityId, ct);
                var now = clock.UtcNow;

                var swap = await db.SwapRequests.FirstOrDefaultAsync(s => s.Id == swapId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب التبديل غير موجود.");

                if (account.EmployeeId != swap.CounterpartEmployeeId)
                    throw new ApiProblemException(403, "FORBIDDEN", "الزميل المحدد وحده يملك الرد على هذا الطلب.");

                if (swap.Status != "pending_counterpart")
                    throw new ApiProblemException(409, "STALE_STATE", "لم يعد الطلب بانتظار رد الزميل.", swap.Version);

                if (swap.Version != input.Version)
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الطلب. يرجى التحديث.", swap.Version);

                // Section 7: Check expiry AFTER acquiring lock and commit expiration explicitly!
                if (now >= swap.ExpiresAt)
                {
                    await MarkSwapExpiredAndCommitAsync(swap, now, traceId, ct);
                    throw new ApiProblemException(409, "EXPIRED", "انتهت مهلة طلب التبديل.", swap.Version);
                }

                var oldStatus = swap.Status;
                swap.Version += 1;
                if (input.Decision == "accept")
                {
                    swap.Status = "pending_supervisor";
                    db.RequestEvents.Add(new RequestEvent
                    {
                        Id = Guid.NewGuid(),
                        SwapRequestId = swap.Id,
                        Transition = "accepted",
                        ActorAccountId = account.Id,
                        Version = swap.Version,
                        At = now,
                    });

                    // Notify scoped supervisors (independent of requester/counterpart)
                    var supAccounts = await GetScopedSupervisorAccountIdsAsync(swap, ct);
                    foreach (var supId in supAccounts)
                        AddNotificationAndOutbox(swap.FacilityId, supId, "swap_pending_supervisor", swap.Id, swap.Version, now);

                    var reqAcc = await db.Accounts.AsNoTracking()
                        .FirstOrDefaultAsync(a => a.EmployeeId == swap.RequesterEmployeeId, ct);
                    var toBump = new List<Guid>(supAccounts) { account.Id };
                    if (reqAcc is not null) toBump.Add(reqAcc.Id);
                    await BumpViewerRevisionsAsync(toBump, now, ct);
                }
                else
                {
                    swap.Status = "rejected_counterpart";
                    swap.Reason = input.Reason?.Trim();
                    await ReleaseSwapHoldsAsync(swap.Id, ct);

                    db.RequestEvents.Add(new RequestEvent
                    {
                        Id = Guid.NewGuid(),
                        SwapRequestId = swap.Id,
                        Transition = "rejected_peer",
                        ActorAccountId = account.Id,
                        Version = swap.Version,
                        Reason = swap.Reason,
                        At = now,
                    });

                    var reqAcc = await db.Accounts.AsNoTracking()
                        .FirstOrDefaultAsync(a => a.EmployeeId == swap.RequesterEmployeeId, ct);
                    if (reqAcc is not null)
                    {
                        AddNotificationAndOutbox(swap.FacilityId, reqAcc.Id, "swap_rejected_peer", swap.Id, swap.Version, now);
                        await BumpViewerRevisionsAsync([account.Id, reqAcc.Id], now, ct);
                    }
                    else
                    {
                        await BumpViewerRevisionsAsync([account.Id], now, ct);
                    }
                }

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = swap.FacilityId,
                    ActorAccountId = account.Id,
                    SubjectType = "swap_request",
                    SubjectId = swap.Id,
                    Action = $"swap_{input.Decision}",
                    BeforeJson = JsonSerializer.Serialize(new { status = oldStatus }, JsonOpts),
                    AfterJson = JsonSerializer.Serialize(new { status = swap.Status, version = swap.Version }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });

                await db.SaveChangesAsync(ct);
                return await BuildSwapDtoAsync(swap, account, ct);
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // 8. POST /v1/swaps/{id}/decision (Independent Scoped Supervisor Only)
    // -------------------------------------------------------------------------
    public async Task<SwapDto> DecideSwapAsync(
        Account account,
        Guid swapId,
        DecisionDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (input.Decision is not ("approve" or "reject"))
            throw new ApiProblemException(422, "INVALID_INPUT", "القرار يجب أن يكون approve أو reject.");

        if (account.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "اعتماد التبديل متاح للمشرفين والمدير فقط.");

        return await ExecuteIdempotentMutationAsync(
            account,
            idempotencyKey,
            "POST",
            $"/v1/swaps/{swapId}/decision",
            input,
            async () =>
            {
                await LockFacilityAsync(account.FacilityId, ct);
                var now = clock.UtcNow;

                var swap = await db.SwapRequests.FirstOrDefaultAsync(s => s.Id == swapId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب التبديل غير موجود.");

                // Rule 21: Block self-approval even if supervisor/admin
                if (account.EmployeeId.HasValue &&
                    (account.EmployeeId.Value == swap.RequesterEmployeeId || account.EmployeeId.Value == swap.CounterpartEmployeeId))
                {
                    throw new ApiProblemException(403, "SELF_APPROVAL", "ممنوع: لا يعتمد المشرف تبديلًا هو طرف فيه.");
                }

                var source = await db.Assignments.FirstAsync(a => a.Id == swap.SourceAssignmentId, ct);
                var target = await db.Assignments.FirstAsync(a => a.Id == swap.TargetAssignmentId, ct);

                // Scope check: Supervisor must cover BOTH locations!
                var scopes = await db.AccountScopes.AsNoTracking()
                    .Where(s => s.AccountId == account.Id)
                    .Select(s => s.LocationId)
                    .ToHashSetAsync(ct);
                if (!scopes.Contains(source.LocationId) || !scopes.Contains(target.LocationId))
                {
                    throw new ApiProblemException(403, "FORBIDDEN", "نطاق إشرافك لا يغطي كلتا النقطتين.");
                }

                if (swap.Status != "pending_supervisor")
                    throw new ApiProblemException(409, "STALE_STATE", "الطلب ليس في مرحلة انتظار المشرف.", swap.Version);

                if (swap.Version != input.Version)
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الطلب.", swap.Version);

                if (now >= swap.ExpiresAt || source.StartAt <= now || target.StartAt <= now)
                {
                    await MarkSwapExpiredAndCommitAsync(swap, now, traceId, ct);
                    throw new ApiProblemException(409, "EXPIRED", "انتهت مهلة الطلب أو بدأت إحدى الورديتين.", swap.Version);
                }

                if (source.Version != swap.SourceVersionSnapshot || target.Version != swap.TargetVersionSnapshot)
                {
                    await MarkSwapInvalidatedAndCommitAsync(swap, now, traceId, ct);
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة إحدى الخانتين منذ تقديم الطلب.", swap.Version);
                }

                var reqAcc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.EmployeeId == swap.RequesterEmployeeId, ct);
                var peerAcc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.EmployeeId == swap.CounterpartEmployeeId, ct);

                if (input.Decision == "reject")
                {
                    swap.Status = "rejected_supervisor";
                    swap.Version += 1;
                    swap.Reason = input.Reason?.Trim();
                    await ReleaseSwapHoldsAsync(swap.Id, ct);

                    db.RequestEvents.Add(new RequestEvent
                    {
                        Id = Guid.NewGuid(),
                        SwapRequestId = swap.Id,
                        Transition = "rejected_supervisor",
                        ActorAccountId = account.Id,
                        Version = swap.Version,
                        Reason = swap.Reason,
                        At = now,
                    });

                    var toBump = new List<Guid> { account.Id };
                    if (reqAcc is not null)
                    {
                        AddNotificationAndOutbox(swap.FacilityId, reqAcc.Id, "swap_rejected_supervisor", swap.Id, swap.Version, now);
                        toBump.Add(reqAcc.Id);
                    }
                    if (peerAcc is not null)
                    {
                        AddNotificationAndOutbox(swap.FacilityId, peerAcc.Id, "swap_rejected_supervisor", swap.Id, swap.Version, now);
                        toBump.Add(peerAcc.Id);
                    }
                    await BumpViewerRevisionsAsync(toBump, now, ct);
                    await db.SaveChangesAsync(ct);
                    return await BuildSwapDtoAsync(swap, account, ct);
                }

                // APPROVE: Re-verify intervals, eligibility, and overlap under lock
                var sourceInt = await db.EmployeeIntervals.FirstOrDefaultAsync(
                    i => i.AssignmentId == source.Id && i.SupersededAt == null && i.Kind == "work", ct);
                var targetInt = await db.EmployeeIntervals.FirstOrDefaultAsync(
                    i => i.AssignmentId == target.Id && i.SupersededAt == null && i.Kind == "work", ct);

                if (sourceInt is null || targetInt is null ||
                    sourceInt.EmployeeId != swap.RequesterEmployeeId ||
                    targetInt.EmployeeId != swap.CounterpartEmployeeId)
                {
                    await MarkSwapInvalidatedAndCommitAsync(swap, now, traceId, ct);
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّر شاغل إحدى الخانتين.", swap.Version);
                }

                await ValidateSwapEligibilityAndOverlapAsync(
                    swap.FacilityId,
                    sourceInt,
                    targetInt,
                    source,
                    target,
                    now,
                    ct);

                // Two-phase EF write inside ONE PostgreSQL transaction so GiST exclusion constraints pass cleanly:
                // Phase 1: Supersede BOTH old intervals first and flush to DB inside open transaction!
                sourceInt.SupersededAt = now;
                targetInt.SupersededAt = now;
                await db.SaveChangesAsync(ct);

                // Phase 2: Insert first swapped interval (Counterpart -> Slot A), increment Slot A version (4 -> 5)
                db.EmployeeIntervals.Add(new EmployeeInterval
                {
                    Id = Guid.NewGuid(),
                    FacilityId = swap.FacilityId,
                    EmployeeId = swap.CounterpartEmployeeId,
                    Kind = "work",
                    StartAt = source.StartAt,
                    EndAt = source.EndAt,
                    AssignmentId = source.Id,
                    Source = $"swap:{swap.Id}",
                });
                source.Version += 1;
                await db.SaveChangesAsync(ct);

                // Rule 17 Fault Injection Point (after first assignment change, before second!)
                faultInjector.AfterFirstAssignmentSwap(swap.Id);

                // Phase 3: Insert second swapped interval (Requester -> Slot B), increment Slot B version (7 -> 8)
                db.EmployeeIntervals.Add(new EmployeeInterval
                {
                    Id = Guid.NewGuid(),
                    FacilityId = swap.FacilityId,
                    EmployeeId = swap.RequesterEmployeeId,
                    Kind = "work",
                    StartAt = target.StartAt,
                    EndAt = target.EndAt,
                    AssignmentId = target.Id,
                    Source = $"swap:{swap.Id}",
                });
                target.Version += 1;

                // B2 consistency: bump affected SchedulePeriod version(s) inside the same facility-locked transaction
                // and block swap if either period was locked.
                var affectedPeriodIds = new[] { source.PeriodId, target.PeriodId }.Distinct().ToList();
                var affectedPeriods = await db.SchedulePeriods
                    .Where(p => affectedPeriodIds.Contains(p.Id))
                    .ToListAsync(ct);
                if (affectedPeriods.Any(p => p.Status != "published"))
                    throw new ApiProblemException(409, "PERIOD_LOCKED", "لا يمكن اعتماد التبديل لأن الفترة مقفلة أو غير منشورة.");
                foreach (var ap in affectedPeriods)
                    ap.Version += 1;

                // B3 consistency: invalidate any pending leave requests referencing swapped slots (Scenario 10 & 15)
                await LeaveAndQuotaService.InvalidateAffectedPendingLeavesUnderLockAsync(
                    db, swap.FacilityId, [source.Id, target.Id], account.Id, now, traceId, ct);

                swap.Status = "approved";
                swap.Version += 1;
                await ReleaseSwapHoldsAsync(swap.Id, ct);

                db.RequestEvents.Add(new RequestEvent
                {
                    Id = Guid.NewGuid(),
                    SwapRequestId = swap.Id,
                    Transition = "approved",
                    ActorAccountId = account.Id,
                    Version = swap.Version,
                    At = now,
                });

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = swap.FacilityId,
                    ActorAccountId = account.Id,
                    SubjectType = "swap_request",
                    SubjectId = swap.Id,
                    Action = "swap_approved",
                    BeforeJson = JsonSerializer.Serialize(new { sourceVersion = swap.SourceVersionSnapshot, targetVersion = swap.TargetVersionSnapshot }, JsonOpts),
                    AfterJson = JsonSerializer.Serialize(new { sourceVersion = source.Version, targetVersion = target.Version, swapVersion = swap.Version }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });

                var bumpIds = new List<Guid> { account.Id };
                if (reqAcc is not null)
                {
                    AddNotificationAndOutbox(swap.FacilityId, reqAcc.Id, "swap_approved", swap.Id, swap.Version, now);
                    bumpIds.Add(reqAcc.Id);
                }
                if (peerAcc is not null)
                {
                    AddNotificationAndOutbox(swap.FacilityId, peerAcc.Id, "swap_approved", swap.Id, swap.Version, now);
                    bumpIds.Add(peerAcc.Id);
                }
                var allSups = await GetScopedSupervisorAccountIdsAsync(swap, ct);
                bumpIds.AddRange(allSups);
                await BumpViewerRevisionsAsync(bumpIds, now, ct);

                await db.SaveChangesAsync(ct);
                return await BuildSwapDtoAsync(swap, account, ct);
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // 9. POST /v1/swaps/{id}/cancel (Requester Only)
    // -------------------------------------------------------------------------
    public async Task<SwapDto> CancelSwapAsync(
        Account account,
        Guid swapId,
        CancelDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        return await ExecuteIdempotentMutationAsync(
            account,
            idempotencyKey,
            "POST",
            $"/v1/swaps/{swapId}/cancel",
            input,
            async () =>
            {
                await LockFacilityAsync(account.FacilityId, ct);
                var now = clock.UtcNow;

                var swap = await db.SwapRequests.FirstOrDefaultAsync(s => s.Id == swapId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "طلب التبديل غير موجود.");

                if (account.EmployeeId != swap.RequesterEmployeeId)
                    throw new ApiProblemException(403, "FORBIDDEN", "صاحب الطلب وحده يمكنه سحبه.");

                if (swap.Status is not ("pending_counterpart" or "pending_supervisor"))
                    throw new ApiProblemException(409, "STALE_STATE", "لا يمكن سحب طلب مغلق.", swap.Version);

                if (swap.Version != input.Version)
                    throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة الطلب.", swap.Version);

                swap.Status = "cancelled";
                swap.Version += 1;
                await ReleaseSwapHoldsAsync(swap.Id, ct);

                db.RequestEvents.Add(new RequestEvent
                {
                    Id = Guid.NewGuid(),
                    SwapRequestId = swap.Id,
                    Transition = "cancelled",
                    ActorAccountId = account.Id,
                    Version = swap.Version,
                    At = now,
                });

                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = swap.FacilityId,
                    ActorAccountId = account.Id,
                    SubjectType = "swap_request",
                    SubjectId = swap.Id,
                    Action = "swap_cancelled",
                    AfterJson = JsonSerializer.Serialize(new { status = swap.Status, version = swap.Version }, JsonOpts),
                    CorrelationId = traceId,
                    At = now,
                });

                var peerAcc = await db.Accounts.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.EmployeeId == swap.CounterpartEmployeeId, ct);
                var toBump = new List<Guid> { account.Id };
                if (peerAcc is not null)
                {
                    AddNotificationAndOutbox(swap.FacilityId, peerAcc.Id, "swap_cancelled", swap.Id, swap.Version, now);
                    toBump.Add(peerAcc.Id);
                }
                await BumpViewerRevisionsAsync(toBump, now, ct);

                await db.SaveChangesAsync(ct);
                return await BuildSwapDtoAsync(swap, account, ct);
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // 10. GET /v1/notifications & POST /v1/notifications/{id}/read
    // -------------------------------------------------------------------------
    public async Task<AlertsDto> ListNotificationsAsync(Account account, string? cursor, int limit, CancellationToken ct)
    {
        limit = Math.Clamp(limit, 1, 50);
        IQueryable<Notification> q = db.Notifications.AsNoTracking()
            .Where(n => n.RecipientAccountId == account.Id);

        if (!string.IsNullOrWhiteSpace(cursor) && DateTimeOffset.TryParse(cursor, out var cursorTs))
        {
            q = q.Where(n => n.CreatedAt < cursorTs);
        }

        var rows = await q.OrderByDescending(n => n.CreatedAt).Take(limit + 1).ToListAsync(ct);
        string? nextCursor = null;
        if (rows.Count > limit)
        {
            nextCursor = rows[limit - 1].CreatedAt.ToString("O");
            rows = rows.Take(limit).ToList();
        }

        return new AlertsDto(
            rows.Select(n => new AlertDto(n.Id, n.Kind, n.SwapId, n.CreatedAt, n.ReadAt, n.PeriodId, n.TitleAr, n.BodyAr, n.LeaveId, n.IncidentId, n.AnnouncementId)).ToList(),
            nextCursor);
    }

    public async Task MarkNotificationReadAsync(Account account, Guid notificationId, CancellationToken ct)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(
            x => x.Id == notificationId && x.RecipientAccountId == account.Id, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الإشعار غير موجود.");

        if (n.ReadAt is null)
        {
            n.ReadAt = clock.UtcNow;
            await BumpViewerRevisionsAsync([account.Id], clock.UtcNow, ct);
            await db.SaveChangesAsync(ct);
        }
    }

    // -------------------------------------------------------------------------
    // 11. GET /v1/roster?date=YYYY-MM-DD (Supervisor / Admin scoped only)
    // -------------------------------------------------------------------------
    public async Task<RosterDto> GetRosterAsync(Account account, DateOnly date, CancellationToken ct)
    {
        if (account.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "عرض جدول المجمع متاح للمشرفين والمدير فقط.");

        var rev = (await db.ViewerRevisions.AsNoTracking()
            .FirstOrDefaultAsync(v => v.AccountId == account.Id, ct))?.Revision ?? 1;

        var scopedLocs = account.Role == "admin"
            ? await db.Locations.AsNoTracking()
                .Where(l => l.FacilityId == account.FacilityId)
                .Select(l => l.Id)
                .ToListAsync(ct)
            : await db.AccountScopes.AsNoTracking()
                .Where(s => s.AccountId == account.Id)
                .Select(s => s.LocationId)
                .ToListAsync(ct);

        var publishedPeriods = await db.SchedulePeriods.AsNoTracking()
            .Where(p => p.FacilityId == account.FacilityId && p.Status != "draft" && date >= p.StartDate && date <= p.EndDate)
            .Select(p => p.Id)
            .ToListAsync(ct);

        if (publishedPeriods.Count == 0 || scopedLocs.Count == 0)
            return new RosterDto(rev, clock.UtcNow, date.ToString("yyyy-MM-dd"), Array.Empty<RosterEntryDto>());

        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => publishedPeriods.Contains(a.PeriodId) && a.CancelledAt == null && a.WorkDate == date && scopedLocs.Contains(a.LocationId))
            .OrderBy(a => a.StartAt)
            .ToListAsync(ct);

        var asgIds = assignments.Select(a => a.Id).ToList();
        var activeWork = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null && i.Kind == "work")
            .ToDictionaryAsync(i => i.AssignmentId!.Value, ct);

        var empNames = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == account.FacilityId)
            .ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);

        var locNames = await db.Locations.AsNoTracking()
            .Where(l => scopedLocs.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct);

        var items = new List<RosterEntryDto>();
        foreach (var a in assignments)
        {
            if (!activeWork.TryGetValue(a.Id, out var interval)) continue;
            items.Add(new RosterEntryDto(
                Slot: ToSlotDto(a, a.LocationNameSnapshot ?? locNames[a.LocationId]),
                EmployeeId: interval.EmployeeId,
                EmployeeName: empNames[interval.EmployeeId]));
        }

        return new RosterDto(rev, clock.UtcNow, date.ToString("yyyy-MM-dd"), items);
    }

    // -------------------------------------------------------------------------
    // Background Expiration Helper
    // -------------------------------------------------------------------------
    public async Task<int> ExpireOverdueSwapsAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var facility = await db.Facilities.FirstOrDefaultAsync(ct);
        if (facility is null) return 0;

        await LockFacilityAsync(facility.Id, ct);
        var count = await ExpireOverdueSwapsUnderLockAsync(facility.Id, clock.UtcNow, "bg-expire", ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }

    // =========================================================================
    // Private helpers
    // =========================================================================

    private async Task<T> ExecuteIdempotentMutationAsync<T>(
        Account account,
        Guid idempotencyKey,
        string method,
        string path,
        object payload,
        Func<Task<T>> action,
        CancellationToken ct)
    {
        var payloadJson = JsonSerializer.Serialize(payload, JsonOpts);
        var hash = AuthService.Sha256Hex($"{method}:{path}:{payloadJson}");
        var now = clock.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Lock or check existing idempotency record for this account + key
        var existing = await db.IdempotencyRecords
            .FirstOrDefaultAsync(r => r.AccountId == account.Id && r.Key == idempotencyKey, ct);

        if (existing is not null)
        {
            if (existing.PayloadHash != hash || existing.Method != method || existing.Path != path)
                throw new ApiProblemException(409, "KEY_REUSED", "مفتاح Idempotency-Key مستخدم مسبقًا لعملية مختلفة.");

            return JsonSerializer.Deserialize<T>(existing.ResponseJson, JsonOpts)!;
        }

        T result;
        try
        {
            result = await action();
        }
        catch (ApiProblemException ex) when (ex.Code is "EXPIRED" or "STALE_VERSION" && ex.MessageAr.Contains("انتهت مهلة"))
        {
            // Explicit expiration already committed inside its own path; rethrow cleanly
            throw;
        }

        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            AccountId = account.Id,
            Key = idempotencyKey,
            Method = method,
            Path = path,
            PayloadHash = hash,
            StatusCode = 200,
            ResponseJson = JsonSerializer.Serialize(result, JsonOpts),
            ExpiresAt = now.AddHours(48),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task LockFacilityAsync(Guid facilityId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT id FROM facility WHERE id = {facilityId} FOR UPDATE", ct);
    }

    private async Task ValidateSwapEligibilityAndOverlapAsync(
        Guid facilityId,
        EmployeeInterval sourceInt,
        EmployeeInterval targetInt,
        Assignment source,
        Assignment target,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var reqQualified = await db.EmployeeQualifications.AsNoTracking().AnyAsync(
            q => q.EmployeeId == sourceInt.EmployeeId && q.LocationId == target.LocationId &&
                 q.ValidFrom <= now && (q.ValidTo == null || q.ValidTo >= now), ct);
        if (!reqQualified)
            throw new ApiProblemException(422, "INELIGIBLE", "الطالب غير مؤهل للنقطة المستهدفة.");

        var peerQualified = await db.EmployeeQualifications.AsNoTracking().AnyAsync(
            q => q.EmployeeId == targetInt.EmployeeId && q.LocationId == source.LocationId &&
                 q.ValidFrom <= now && (q.ValidTo == null || q.ValidTo >= now), ct);
        if (!peerQualified)
            throw new ApiProblemException(422, "INELIGIBLE", "الزميل غير مؤهل للنقطة المصدر.");

        // Remove both old intervals from simulation and test against ALL remaining active intervals
        var reqIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == facilityId && i.EmployeeId == sourceInt.EmployeeId && i.SupersededAt == null && i.Id != sourceInt.Id)
            .ToListAsync(ct);

        if (reqIntervals.Any(i => CoverageEngine.IntervalsOverlap(target.StartAt, target.EndAt, i.StartAt, i.EndAt)))
            throw new ApiProblemException(422, "OVERLAP", "رفض التبديل: سيؤدي إلى تداخل زمني للطالب مع تكليف أو راحة أخرى.");

        var peerIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.FacilityId == facilityId && i.EmployeeId == targetInt.EmployeeId && i.SupersededAt == null && i.Id != targetInt.Id)
            .ToListAsync(ct);

        if (peerIntervals.Any(i => CoverageEngine.IntervalsOverlap(source.StartAt, source.EndAt, i.StartAt, i.EndAt)))
            throw new ApiProblemException(422, "OVERLAP", "رفض التبديل: سيؤدي إلى تداخل زمني للزميل مع تكليف أو راحة أخرى.");
    }

    private async Task<int> ExpireOverdueSwapsUnderLockAsync(Guid facilityId, DateTimeOffset now, string traceId, CancellationToken ct)
    {
        var overdue = await db.SwapRequests
            .Where(s => s.FacilityId == facilityId &&
                        (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                        s.ExpiresAt <= now)
            .ToListAsync(ct);

        foreach (var sw in overdue)
        {
            sw.Status = "expired";
            sw.Version += 1;
            await ReleaseSwapHoldsAsync(sw.Id, ct);
            db.RequestEvents.Add(new RequestEvent
            {
                Id = Guid.NewGuid(),
                SwapRequestId = sw.Id,
                Transition = "expired",
                Version = sw.Version,
                At = now,
            });
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = sw.FacilityId,
                SubjectType = "swap_request",
                SubjectId = sw.Id,
                Action = "swap_expired",
                CorrelationId = traceId,
                At = now,
            });
        }
        return overdue.Count;
    }

    private async Task MarkSwapExpiredAndCommitAsync(SwapRequest swap, DateTimeOffset now, string traceId, CancellationToken ct)
    {
        swap.Status = "expired";
        swap.Version += 1;
        await ReleaseSwapHoldsAsync(swap.Id, ct);
        db.RequestEvents.Add(new RequestEvent
        {
            Id = Guid.NewGuid(),
            SwapRequestId = swap.Id,
            Transition = "expired",
            Version = swap.Version,
            At = now,
        });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = swap.FacilityId,
            SubjectType = "swap_request",
            SubjectId = swap.Id,
            Action = "swap_expired",
            CorrelationId = traceId,
            At = now,
        });
        await db.SaveChangesAsync(ct);
        if (db.Database.CurrentTransaction is not null)
            await db.Database.CurrentTransaction.CommitAsync(ct);
    }

    private async Task MarkSwapInvalidatedAndCommitAsync(SwapRequest swap, DateTimeOffset now, string traceId, CancellationToken ct)
    {
        swap.Status = "invalidated";
        swap.Version += 1;
        await ReleaseSwapHoldsAsync(swap.Id, ct);
        db.RequestEvents.Add(new RequestEvent
        {
            Id = Guid.NewGuid(),
            SwapRequestId = swap.Id,
            Transition = "invalidated",
            Version = swap.Version,
            At = now,
        });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = swap.FacilityId,
            SubjectType = "swap_request",
            SubjectId = swap.Id,
            Action = "swap_invalidated",
            CorrelationId = traceId,
            At = now,
        });
        await db.SaveChangesAsync(ct);
        if (db.Database.CurrentTransaction is not null)
            await db.Database.CurrentTransaction.CommitAsync(ct);
    }

    private async Task ReleaseSwapHoldsAsync(Guid swapId, CancellationToken ct)
    {
        var holds = await db.SwapHolds.Where(h => h.SwapRequestId == swapId).ToListAsync(ct);
        if (holds.Count > 0) db.SwapHolds.RemoveRange(holds);
    }

    private void AddNotificationAndOutbox(
        Guid facilityId,
        Guid recipientAccountId,
        string kind,
        Guid swapId,
        long entityVersion,
        DateTimeOffset now)
    {
        var ntfId = Guid.NewGuid();
        db.Notifications.Add(new Notification
        {
            Id = ntfId,
            FacilityId = facilityId,
            RecipientAccountId = recipientAccountId,
            Kind = kind,
            SwapId = swapId,
            CreatedAt = now,
        });
        db.OutboxEvents.Add(new OutboxEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            EventKey = $"{kind}:{swapId}:v{entityVersion}:{recipientAccountId}",
            EventType = kind,
            EntityId = swapId,
            EntityVersion = entityVersion,
            PayloadJson = JsonSerializer.Serialize(new { notificationId = ntfId, recipientAccountId, kind, swapId }, JsonOpts),
            State = "pending",
            Attempts = 0,
            NextAttemptAt = now,
            CreatedAt = now,
        });
    }

    private async Task BumpViewerRevisionsAsync(IEnumerable<Guid> accountIds, DateTimeOffset now, CancellationToken ct)
    {
        var distinct = accountIds.Distinct().ToList();
        var existing = await db.ViewerRevisions.Where(v => distinct.Contains(v.AccountId)).ToListAsync(ct);
        var byId = existing.ToDictionary(v => v.AccountId);
        foreach (var id in distinct)
        {
            if (byId.TryGetValue(id, out var vr))
            {
                vr.Revision += 1;
                vr.UpdatedAt = now;
            }
            else
            {
                db.ViewerRevisions.Add(new ViewerRevision { AccountId = id, Revision = 2, UpdatedAt = now });
            }
        }
    }

    private async Task<List<Guid>> GetScopedSupervisorAccountIdsAsync(SwapRequest swap, CancellationToken ct)
    {
        var sourceLoc = (await db.Assignments.AsNoTracking().FirstAsync(a => a.Id == swap.SourceAssignmentId, ct)).LocationId;
        var targetLoc = (await db.Assignments.AsNoTracking().FirstAsync(a => a.Id == swap.TargetAssignmentId, ct)).LocationId;

        var supervisors = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == swap.FacilityId && a.IsActive && (a.Role == "supervisor" || a.Role == "admin"))
            .ToListAsync(ct);

        var scopes = await db.AccountScopes.AsNoTracking().ToListAsync(ct);
        var scopeMap = scopes.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => g.Select(x => x.LocationId).ToHashSet());

        return supervisors
            .Where(s =>
                s.EmployeeId != swap.RequesterEmployeeId &&
                s.EmployeeId != swap.CounterpartEmployeeId &&
                scopeMap.TryGetValue(s.Id, out var locs) &&
                locs.Contains(sourceLoc) &&
                locs.Contains(targetLoc))
            .Select(s => s.Id)
            .ToList();
    }

    private async Task<bool> CanViewSwapAsync(Account account, SwapRequest swap, CancellationToken ct)
    {
        if (account.EmployeeId.HasValue &&
            (account.EmployeeId.Value == swap.RequesterEmployeeId || account.EmployeeId.Value == swap.CounterpartEmployeeId))
            return true;

        if (account.Role is "supervisor" or "admin")
        {
            var sups = await GetScopedSupervisorAccountIdsAsync(swap, ct);
            return sups.Contains(account.Id);
        }
        return false;
    }

    private async Task<SwapDto> BuildSwapDtoAsync(SwapRequest swap, Account viewer, CancellationToken ct)
    {
        var emps = await db.Employees.AsNoTracking()
            .Where(e => e.Id == swap.RequesterEmployeeId || e.Id == swap.CounterpartEmployeeId)
            .ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);

        var events = await db.RequestEvents.AsNoTracking()
            .Where(e => e.SwapRequestId == swap.Id)
            .OrderBy(e => e.At)
            .Select(e => new StepDto(e.Transition, e.At))
            .ToListAsync(ct);

        var viewerAs = viewer.EmployeeId == swap.RequesterEmployeeId
            ? "requester"
            : viewer.EmployeeId == swap.CounterpartEmployeeId
                ? "counterpart"
                : "reviewer";

        var sourceSlot = JsonSerializer.Deserialize<SlotDto>(swap.SourceSnapshotJson, JsonOpts)!;
        var targetSlot = JsonSerializer.Deserialize<SlotDto>(swap.TargetSnapshotJson, JsonOpts)!;

        return new SwapDto(
            Id: swap.Id,
            Version: swap.Version,
            Status: swap.Status,
            RequesterName: emps[swap.RequesterEmployeeId],
            CounterpartName: emps[swap.CounterpartEmployeeId],
            Source: sourceSlot,
            Target: targetSlot,
            ViewerAs: viewerAs,
            ExpiresAt: swap.ExpiresAt,
            History: events,
            Note: swap.Note,
            Reason: swap.Reason);
    }

    private static SlotDto ToSlotDto(Assignment a, string locationName) => new(
        AssignmentId: a.Id,
        Version: a.Version,
        LocationId: a.LocationId,
        LocationName: locationName,
        WorkDate: a.WorkDate.ToString("yyyy-MM-dd"),
        StartAt: a.StartAt,
        EndAt: a.EndAt,
        Custom: a.IsCustom);
}
