using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B5C — Automated Notifications & Local Delivery Engine.
/// Reuses existing outbox_event table with recoverable leases (FOR UPDATE SKIP LOCKED),
/// Cairo DST-aware 20:00 / 07:00 / last-12h reminders, pre-delivery staleness suppression,
/// retry backoff + failure visibility, and external channels strictly disabled by default.
/// </summary>
public sealed class DeliveryEngineService(
    JadwalakDbContext db,
    IClock clock,
    INotificationDeliveryAdapter adapter)
{
    public const bool ExternalChannelsEnabled = false;
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Evaluates Cairo local time and enqueues:
    /// - 20:00 Cairo: tomorrow's published schedule summary per active employee (never says "راحة" if no published schedule exists).
    /// - 07:00 Cairo: early reminder for today's published shifts that have not started yet.
    /// Safe to run repeatedly; deduplicated by (event_key, recipient_account_id, channel).
    /// </summary>
    public async Task<int> RunScheduledRemindersAsync(CancellationToken ct = default)
    {
        var nowUtc = clock.UtcNow;
        var nowCairo = TimeZoneInfo.ConvertTime(nowUtc, CoverageEngine.CairoTimeZone);
        var todayCairo = DateOnly.FromDateTime(nowCairo.DateTime);
        int enqueued = 0;

        // 1. 20:00 Cairo — Tomorrow's published schedule summary
        if (nowCairo.Hour == 20)
        {
            var tomorrow = todayCairo.AddDays(1);
            enqueued += await EnqueueScheduleRemindersForDateAsync(
                tomorrow,
                eventType: "daily_summary_2000",
                logicalSlot: $"daily_2000:{tomorrow:yyyy-MM-dd}",
                onlyNotStartedYet: false,
                nowUtc: nowUtc,
                ct: ct);
        }

        // 2. 07:00 Cairo — Early reminder for today's shifts that haven't started yet
        if (nowCairo.Hour == 7)
        {
            enqueued += await EnqueueScheduleRemindersForDateAsync(
                todayCairo,
                eventType: "early_reminder_0700",
                logicalSlot: $"early_0700:{todayCairo:yyyy-MM-dd}",
                onlyNotStartedYet: true,
                nowUtc: nowUtc,
                ct: ct);
        }

        return enqueued;
    }

    private async Task<int> EnqueueScheduleRemindersForDateAsync(
        DateOnly targetDate,
        string eventType,
        string logicalSlot,
        bool onlyNotStartedYet,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        // Only for PUBLISHED periods (never say "راحة" when no published schedule exists!)
        var publishedPeriodIds = await db.SchedulePeriods
            .Where(p => p.Status == "published" && p.StartDate <= targetDate && p.EndDate >= targetDate)
            .Select(p => p.Id)
            .ToListAsync(ct);

        if (publishedPeriodIds.Count == 0) return 0;

        var asgs = await db.Assignments
            .Where(a => publishedPeriodIds.Contains(a.PeriodId)
                     && a.WorkDate == targetDate
                     && a.CancelledAt == null
                     && (!onlyNotStartedYet || a.StartAt > nowUtc))
            .ToListAsync(ct);

        if (asgs.Count == 0) return 0;
        var asgIds = asgs.Select(a => a.Id).ToList();

        var intervals = await db.EmployeeIntervals
            .Where(i => i.Kind == "work" && i.SupersededAt == null && i.AssignmentId != null && asgIds.Contains(i.AssignmentId.Value))
            .ToListAsync(ct);

        var empIds = intervals.Select(i => i.EmployeeId).Distinct().ToList();
        var accounts = await db.Accounts
            .Where(a => a.IsActive && a.EmployeeId != null && empIds.Contains(a.EmployeeId.Value))
            .ToListAsync(ct);

        int count = 0;
        foreach (var acc in accounts)
        {
            var myIntervals = intervals.Where(i => i.EmployeeId == acc.EmployeeId).ToList();
            if (myIntervals.Count == 0) continue;

            var firstAsg = asgs.First(a => a.Id == myIntervals[0].AssignmentId!.Value);
            var eventKey = $"{logicalSlot}:{acc.Id:N}";
            var exists = await db.OutboxEvents.AnyAsync(
                o => o.EventKey == eventKey && o.RecipientAccountId == acc.Id && o.Channel == "local_test", ct);
            if (exists) continue;

            db.OutboxEvents.Add(new OutboxEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = acc.FacilityId,
                EventKey = eventKey,
                EventType = eventType,
                EntityId = firstAsg.Id,
                EntityVersion = firstAsg.Version,
                RecipientAccountId = acc.Id,
                Channel = "local_test",
                LogicalSlot = logicalSlot,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    workDate = targetDate.ToString("yyyy-MM-dd"),
                    shiftsCount = myIntervals.Count,
                    startAt = firstAsg.StartAt,
                }),
                State = "pending",
                ProviderStatus = "pending",
                Attempts = 0,
                MaxAttempts = 3,
                NextAttemptAt = nowUtc,
                CreatedAt = nowUtc,
            });
            count++;
        }

        if (count > 0)
            await db.SaveChangesAsync(ct);
        return count;
    }

    /// <summary>
    /// Enqueues a last-12-hour shift change notification + optional 1-hour-before reminder
    /// if more than 1 hour remains before shift start.
    /// </summary>
    public async Task EnqueueLast12hShiftChangeAsync(
        Guid facilityId,
        Guid recipientAccountId,
        Guid assignmentId,
        long assignmentVersion,
        DateTimeOffset shiftStartAt,
        CancellationToken ct = default)
    {
        var nowUtc = clock.UtcNow;
        var immediateKey = $"shift_change_immediate:{assignmentId:N}:v{assignmentVersion}";
        if (!await db.OutboxEvents.AnyAsync(o => o.EventKey == immediateKey && o.RecipientAccountId == recipientAccountId && o.Channel == "local_test", ct))
        {
            db.OutboxEvents.Add(new OutboxEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = facilityId,
                EventKey = immediateKey,
                EventType = "shift_changed_immediate",
                EntityId = assignmentId,
                EntityVersion = assignmentVersion,
                RecipientAccountId = recipientAccountId,
                Channel = "local_test",
                LogicalSlot = $"immediate:{assignmentId:N}",
                PayloadJson = JsonSerializer.Serialize(new { assignmentId, shiftStartAt }),
                State = "pending",
                ProviderStatus = "pending",
                MaxAttempts = 3,
                NextAttemptAt = nowUtc,
                CreatedAt = nowUtc,
            });
        }

        // Schedule 1-hour-before reminder ONLY if shift is within 12h and >1h remains
        var timeUntilStart = shiftStartAt - nowUtc;
        if (timeUntilStart <= TimeSpan.FromHours(12) && timeUntilStart > TimeSpan.FromHours(1))
        {
            var remKey = $"last12h_1h:{assignmentId:N}:v{assignmentVersion}";
            if (!await db.OutboxEvents.AnyAsync(o => o.EventKey == remKey && o.RecipientAccountId == recipientAccountId && o.Channel == "local_test", ct))
            {
                db.OutboxEvents.Add(new OutboxEvent
                {
                    Id = Guid.NewGuid(),
                    FacilityId = facilityId,
                    EventKey = remKey,
                    EventType = "shift_reminder_1h",
                    EntityId = assignmentId,
                    EntityVersion = assignmentVersion,
                    RecipientAccountId = recipientAccountId,
                    Channel = "local_test",
                    LogicalSlot = $"last12h_1h:{assignmentId:N}",
                    PayloadJson = JsonSerializer.Serialize(new { assignmentId, shiftStartAt }),
                    State = "pending",
                    ProviderStatus = "pending",
                    MaxAttempts = 3,
                    NextAttemptAt = shiftStartAt.AddHours(-1),
                    CreatedAt = nowUtc,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Claims due outbox events using PostgreSQL FOR UPDATE SKIP LOCKED with a recoverable lease,
    /// validates recipient/entity freshness, invokes the local delivery adapter, logs attempts,
    /// and updates delivery state atomically. Safe across concurrent workers and crash recovery.
    /// </summary>
    public async Task<int> ProcessDueOutboxBatchAsync(string workerId, int maxBatch = 20, CancellationToken ct = default)
    {
        var nowUtc = clock.UtcNow;
        var leasedIds = new List<Guid>();

        // Phase 1: Claim lease atomically using SKIP LOCKED
        await using (var claimTx = await db.Database.BeginTransactionAsync(ct))
        {
            var dueRows = await db.OutboxEvents
                .FromSqlInterpolated($"""
                    SELECT * FROM outbox_event
                    WHERE state = 'pending'
                      AND next_attempt_at <= {nowUtc}
                      AND (leased_until IS NULL OR leased_until <= {nowUtc})
                    ORDER BY created_at
                    LIMIT {maxBatch}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(ct);

            foreach (var ev in dueRows)
            {
                ev.LeaseOwner = workerId;
                ev.LeasedUntil = nowUtc.Add(LeaseDuration);
                leasedIds.Add(ev.Id);
            }

            if (dueRows.Count > 0)
                await db.SaveChangesAsync(ct);
            await claimTx.CommitAsync(ct);
        }

        if (leasedIds.Count == 0) return 0;

        // Phase 2: Process each leased event
        int processed = 0;
        foreach (var evId in leasedIds)
        {
            var ev = await db.OutboxEvents.FirstOrDefaultAsync(e => e.Id == evId && e.LeaseOwner == workerId, ct);
            if (ev == null || ev.State != "pending") continue;

            // Pre-delivery validation (account active + entity not cancelled/stale)
            var suppressReason = await EvaluateSuppressionAsync(ev, nowUtc, ct);
            if (suppressReason != null)
            {
                ev.State = "suppressed";
                ev.ProviderStatus = suppressReason;
                ev.LeaseOwner = null;
                ev.LeasedUntil = null;
                db.DeliveryAttemptLogs.Add(new DeliveryAttemptLog
                {
                    Id = Guid.NewGuid(),
                    OutboxEventId = ev.Id,
                    AttemptNumber = ev.Attempts + 1,
                    WorkerId = workerId,
                    Outcome = "suppressed",
                    ErrorCode = suppressReason,
                    At = nowUtc,
                });
                await db.SaveChangesAsync(ct);
                processed++;
                continue;
            }

            ev.Attempts += 1;
            var res = await adapter.DeliverAsync(
                ev.Id,
                ev.RecipientAccountId ?? Guid.Empty,
                ev.EventType,
                ev.Channel,
                ev.PayloadJson,
                ct);

            if (res.Accepted)
            {
                ev.State = "delivered";
                ev.ProviderStatus = res.ProviderStatus;
                ev.DeliveredAt = nowUtc;
                ev.LastError = null;
                ev.LeaseOwner = null;
                ev.LeasedUntil = null;
                db.DeliveryAttemptLogs.Add(new DeliveryAttemptLog
                {
                    Id = Guid.NewGuid(),
                    OutboxEventId = ev.Id,
                    AttemptNumber = ev.Attempts,
                    WorkerId = workerId,
                    Outcome = "accepted_local",
                    At = nowUtc,
                });
            }
            else if (res.Retryable && ev.Attempts < ev.MaxAttempts)
            {
                ev.State = "pending";
                ev.ProviderStatus = res.ProviderStatus;
                ev.LastError = res.ErrorCode;
                ev.NextAttemptAt = nowUtc.AddSeconds(Math.Pow(2, ev.Attempts) * 10);
                ev.LeaseOwner = null;
                ev.LeasedUntil = null;
                db.DeliveryAttemptLogs.Add(new DeliveryAttemptLog
                {
                    Id = Guid.NewGuid(),
                    OutboxEventId = ev.Id,
                    AttemptNumber = ev.Attempts,
                    WorkerId = workerId,
                    Outcome = "retryable_error",
                    ErrorCode = res.ErrorCode,
                    At = nowUtc,
                });
            }
            else
            {
                ev.State = "failed";
                ev.ProviderStatus = "failed_permanent";
                ev.LastError = res.ErrorCode ?? "DELIVERY_FAILED";
                ev.LeaseOwner = null;
                ev.LeasedUntil = null;
                db.DeliveryAttemptLogs.Add(new DeliveryAttemptLog
                {
                    Id = Guid.NewGuid(),
                    OutboxEventId = ev.Id,
                    AttemptNumber = ev.Attempts,
                    WorkerId = workerId,
                    Outcome = "permanent_error",
                    ErrorCode = ev.LastError,
                    At = nowUtc,
                });
            }

            await db.SaveChangesAsync(ct);
            processed++;
        }

        return processed;
    }

    private async Task<string?> EvaluateSuppressionAsync(OutboxEvent ev, DateTimeOffset nowUtc, CancellationToken ct)
    {
        if (ev.RecipientAccountId.HasValue)
        {
            var acc = await db.Accounts.FirstOrDefaultAsync(a => a.Id == ev.RecipientAccountId.Value, ct);
            if (acc == null || !acc.IsActive)
                return "suppressed_inactive";
        }

        if (ev.EventType is "daily_summary_2000" or "early_reminder_0700" or "shift_reminder_1h" or "shift_changed_immediate")
        {
            var asg = await db.Assignments.FirstOrDefaultAsync(a => a.Id == ev.EntityId, ct);
            if (asg == null || asg.CancelledAt != null || asg.Version > ev.EntityVersion)
                return "suppressed_stale";
            if (ev.EventType is "early_reminder_0700" or "shift_reminder_1h" && asg.StartAt <= nowUtc)
                return "suppressed_stale";
        }

        return null;
    }

    public async Task<DeliveryStatusListDto> GetDeliveryStatusAsync(Account actor, CancellationToken ct = default)
    {
        if (actor.Role == "employee")
            throw new ApiProblemException(403, "FORBIDDEN", "حالة تسليم التنبيهات متاحة للمشرف أو المدير فقط.");

        var events = await db.OutboxEvents
            .Where(o => o.FacilityId == actor.FacilityId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        var ids = events.Select(e => e.Id).ToList();
        var logs = await db.DeliveryAttemptLogs
            .Where(l => ids.Contains(l.OutboxEventId))
            .OrderByDescending(l => l.At)
            .ToListAsync(ct);
        var logsByEvent = logs.GroupBy(l => l.OutboxEventId).ToDictionary(g => g.Key, g => g.Take(5).ToList());

        var items = events.Select(e => new DeliveryStatusItemDto(
            e.Id,
            e.EventType,
            e.Channel,
            e.LogicalSlot,
            e.State,
            e.ProviderStatus,
            e.Attempts,
            e.MaxAttempts,
            e.NextAttemptAt,
            e.CreatedAt,
            e.DeliveredAt,
            e.LastError,
            (logsByEvent.GetValueOrDefault(e.Id) ?? [])
                .Select(l => new DeliveryAttemptDto(l.AttemptNumber, l.WorkerId, l.Outcome, l.ErrorCode, l.At))
                .ToList())).ToList();

        return new DeliveryStatusListDto(
            ExternalChannelsEnabled: ExternalChannelsEnabled,
            PendingCount: events.Count(e => e.State == "pending"),
            DeliveredLocalCount: events.Count(e => e.State == "delivered"),
            SuppressedCount: events.Count(e => e.State == "suppressed"),
            FailedCount: events.Count(e => e.State == "failed"),
            Items: items);
    }
}
