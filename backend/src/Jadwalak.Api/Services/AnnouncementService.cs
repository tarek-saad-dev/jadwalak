using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B4 Module C: Targeted Announcements, Audience Preview & Drift Check (409),
/// Deduplicated Frozen Recipient Snapshots, Atomic First-Open Read Receipts,
/// Linked Immutable Corrections, Pinning, Archiving, and Scoped Recipient Stats.
/// </summary>
public sealed class AnnouncementService(JadwalakDbContext db, IClock clock)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    // -------------------------------------------------------------------------
    // 1. POST /v1/announcements/preview (Read-only Audience Resolution + Hash)
    // -------------------------------------------------------------------------
    public async Task<AnnouncementAudiencePreviewDto> PreviewAudienceAsync(
        Account actor,
        AnnouncementAudienceFilterDto filter,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "معاينة ونشر التعليمات متاح للمشرف أو المدير فقط.");

        var (recipients, hash) = await ResolveAudienceAsync(actor, filter, ct);
        return new AnnouncementAudiencePreviewDto(
            filter.AudienceType,
            hash,
            recipients.Count,
            recipients.Select(a => new AnnouncementRecipientDto(a.Id, a.DisplayName, a.Role)).ToList());
    }

    // -------------------------------------------------------------------------
    // 2. POST /v1/announcements (Create with Audience Drift Check & Snapshot)
    // -------------------------------------------------------------------------
    public async Task<AnnouncementDetailDto> CreateAnnouncementAsync(
        Account actor,
        CreateAnnouncementDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "نشر التعليمات متاح للمشرف أو المدير فقط.");

        if (string.IsNullOrWhiteSpace(input.Body))
            throw new ApiProblemException(422, "INVALID_INPUT", "نص التعليم مطلوب.");
        if (input.Priority is not ("normal" or "important" or "urgent"))
            throw new ApiProblemException(422, "INVALID_INPUT", "درجة الأهمية غير صالحة.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", "/v1/announcements", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var (recipients, hash) = await ResolveAudienceAsync(actor, input.Audience, ct);

            if (!string.IsNullOrWhiteSpace(input.ExpectedAudienceHash) &&
                !string.Equals(input.ExpectedAudienceHash, hash, StringComparison.Ordinal))
            {
                throw new ApiProblemException(
                    409,
                    "AUDIENCE_CHANGED",
                    $"تغيّر الجمهور المستهدف منذ المعاينة (العدد الحالي: {recipients.Count})؛ يرجى إعادة المعاينة والتأكيد.");
            }

            if (recipients.Count == 0)
                throw new ApiProblemException(422, "EMPTY_AUDIENCE", "لا يمكن نشر تعليم لجمهور فارغ.");

            var ann = new Announcement
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                Title = string.IsNullOrWhiteSpace(input.Title) ? null : input.Title.Trim(),
                Body = input.Body.Trim(),
                Priority = input.Priority,
                AudienceType = input.Audience.AudienceType,
                AudienceFilterJson = JsonSerializer.Serialize(input.Audience, JsonOpts),
                AudienceHash = hash,
                IsPinned = input.IsPinned,
                CreatedByAccountId = actor.Id,
                Version = 1,
                CreatedAt = now,
            };
            db.Announcements.Add(ann);
            await db.SaveChangesAsync(ct);

            var bumpIds = new HashSet<Guid> { actor.Id };
            foreach (var r in recipients)
            {
                db.AnnouncementRecipients.Add(new AnnouncementRecipient
                {
                    AnnouncementId = ann.Id,
                    RecipientAccountId = r.Id,
                    DeliveredAt = now,
                });
                bumpIds.Add(r.Id);

                db.Notifications.Add(new Notification
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    RecipientAccountId = r.Id,
                    Kind = "announcement_published",
                    AnnouncementId = ann.Id,
                    TitleAr = ann.Title ?? "تعليم تشغيلي جديد",
                    BodyAr = ann.Body.Length > 120 ? ann.Body[..120] + "…" : ann.Body,
                    CreatedAt = now,
                });
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "announcement",
                SubjectId = ann.Id,
                Action = "announcement_published",
                AfterJson = JsonSerializer.Serialize(new { ann.AudienceType, recipients = recipients.Count, ann.Priority }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpViewerRevisionsAsync(bumpIds, now, ct);
            await db.SaveChangesAsync(ct);

            return await BuildDetailDtoAsync(ann, actor, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 3. GET /v1/announcements & GET /v1/announcements/{id}
    // -------------------------------------------------------------------------
    public async Task<AnnouncementsListDto> ListAnnouncementsAsync(Account actor, bool includeArchived, CancellationToken ct)
    {
        IQueryable<Announcement> q = db.Announcements.AsNoTracking()
            .Where(a => a.FacilityId == actor.FacilityId && a.ParentAnnouncementId == null);

        if (!includeArchived)
            q = q.Where(a => a.ArchivedAt == null);

        if (actor.Role == "employee")
        {
            var myAnnIds = await db.AnnouncementRecipients.AsNoTracking()
                .Where(r => r.RecipientAccountId == actor.Id)
                .Select(r => r.AnnouncementId)
                .ToListAsync(ct);
            q = q.Where(a => myAnnIds.Contains(a.Id));
        }

        var rows = await q
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        var items = new List<AnnouncementDetailDto>();
        foreach (var ann in rows)
            items.Add(await BuildDetailDtoAsync(ann, actor, ct));
        return new AnnouncementsListDto(items);
    }

    public async Task<AnnouncementDetailDto> GetAnnouncementAsync(Account actor, Guid id, CancellationToken ct)
    {
        var ann = await db.Announcements.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id && a.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "التعليم غير موجود.");

        if (actor.Role == "employee")
        {
            var isRecip = await db.AnnouncementRecipients.AsNoTracking()
                .AnyAsync(r => r.AnnouncementId == ann.Id && r.RecipientAccountId == actor.Id, ct);
            if (!isRecip)
                throw new ApiProblemException(403, "FORBIDDEN", "هذا التعليم غير موجه لحسابك.");
        }

        return await BuildDetailDtoAsync(ann, actor, ct);
    }

    // -------------------------------------------------------------------------
    // 4. POST /v1/announcements/{id}/read (Atomic Unique First-Open Receipt!)
    // -------------------------------------------------------------------------
    public async Task MarkReadAsync(Account actor, Guid announcementId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        // Single atomic SQL UPDATE: COALESCE preserves exact first_read_at even under 20x concurrent opens!
        var rowsAffected = await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE announcement_recipient
            SET first_read_at = COALESCE(first_read_at, {now})
            WHERE announcement_id = {announcementId} AND recipient_account_id = {actor.Id}
            """, ct);

        if (rowsAffected == 0)
            throw new ApiProblemException(403, "FORBIDDEN", "التعليم غير موجود في صندوقك.");
    }

    // -------------------------------------------------------------------------
    // 5. POST /v1/announcements/{id}/corrections (Immutable Linked Correction)
    // -------------------------------------------------------------------------
    public async Task<AnnouncementDetailDto> CreateCorrectionAsync(
        Account actor,
        Guid parentId,
        CreateAnnouncementCorrectionDto input,
        Guid idempotencyKey,
        string traceId,
        CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "نشر تصحيح متاح للمشرف أو المدير فقط.");
        if (string.IsNullOrWhiteSpace(input.Body))
            throw new ApiProblemException(422, "INVALID_INPUT", "نص التصحيح مطلوب.");

        return await ExecuteIdempotentAsync(actor, idempotencyKey, "POST", $"/v1/announcements/{parentId}/corrections", input, async () =>
        {
            await LockFacilityAsync(actor.FacilityId, ct);
            var now = clock.UtcNow;

            var parent = await db.Announcements.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == parentId && a.FacilityId == actor.FacilityId, ct)
                ?? throw new ApiProblemException(404, "NOT_FOUND", "التعليم الأصلي غير موجود.");

            // Target the active accounts from the ORIGINAL audience snapshot (without modifying parent!)
            var origRecipIds = await db.AnnouncementRecipients.AsNoTracking()
                .Where(r => r.AnnouncementId == parent.Id)
                .Select(r => r.RecipientAccountId)
                .ToListAsync(ct);

            var activeOrigRecips = await db.Accounts.AsNoTracking()
                .Where(a => origRecipIds.Contains(a.Id) && a.IsActive)
                .ToListAsync(ct);

            if (activeOrigRecips.Count == 0)
                throw new ApiProblemException(422, "EMPTY_AUDIENCE", "لا يوجد مستلمون نشطون من الجمهور الأصلي.");

            var corr = new Announcement
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                Title = string.IsNullOrWhiteSpace(input.Title) ? $"تصحيح: {parent.Title ?? "تعليم تشغيلي"}" : input.Title.Trim(),
                Body = input.Body.Trim(),
                Priority = input.Priority is ("normal" or "important" or "urgent") ? input.Priority : "important",
                AudienceType = parent.AudienceType,
                AudienceFilterJson = parent.AudienceFilterJson,
                AudienceHash = parent.AudienceHash,
                ParentAnnouncementId = parent.Id,
                CreatedByAccountId = actor.Id,
                Version = 1,
                CreatedAt = now,
            };
            db.Announcements.Add(corr);
            await db.SaveChangesAsync(ct);

            var bumpIds = new HashSet<Guid> { actor.Id };
            foreach (var r in activeOrigRecips)
            {
                // Independent read receipt record for the correction!
                db.AnnouncementRecipients.Add(new AnnouncementRecipient
                {
                    AnnouncementId = corr.Id,
                    RecipientAccountId = r.Id,
                    DeliveredAt = now,
                });
                bumpIds.Add(r.Id);
                db.Notifications.Add(new Notification
                {
                    Id = Guid.NewGuid(),
                    FacilityId = actor.FacilityId,
                    RecipientAccountId = r.Id,
                    Kind = "announcement_correction",
                    AnnouncementId = corr.Id,
                    TitleAr = corr.Title,
                    BodyAr = corr.Body.Length > 120 ? corr.Body[..120] + "…" : corr.Body,
                    CreatedAt = now,
                });
            }

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                ActorAccountId = actor.Id,
                SubjectType = "announcement",
                SubjectId = corr.Id,
                Action = "announcement_correction_published",
                AfterJson = JsonSerializer.Serialize(new { parentId = parent.Id, recipients = activeOrigRecips.Count }, JsonOpts),
                CorrelationId = traceId,
                At = now,
            });

            await BumpViewerRevisionsAsync(bumpIds, now, ct);
            await db.SaveChangesAsync(ct);

            return await BuildDetailDtoAsync(corr, actor, ct);
        }, ct);
    }

    // -------------------------------------------------------------------------
    // 6. Pin, Archive & Recipients Stats (Authorized Managers Only!)
    // -------------------------------------------------------------------------
    public async Task<AnnouncementDetailDto> PinAnnouncementAsync(Account actor, Guid id, PinAnnouncementDto input, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "تثبيت التعليمات متاح للمشرف أو المدير فقط.");

        var ann = await db.Announcements.FirstOrDefaultAsync(a => a.Id == id && a.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "التعليم غير موجود.");

        ann.IsPinned = input.IsPinned;
        ann.Version += 1;
        await db.SaveChangesAsync(ct);
        return await BuildDetailDtoAsync(ann, actor, ct);
    }

    public async Task<AnnouncementDetailDto> ArchiveAnnouncementAsync(Account actor, Guid id, CancellationToken ct)
    {
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "أرشفة التعليمات متاحة للمشرف أو المدير فقط.");

        var ann = await db.Announcements.FirstOrDefaultAsync(a => a.Id == id && a.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "التعليم غير موجود.");

        ann.ArchivedAt ??= clock.UtcNow;
        ann.IsPinned = false;
        ann.Version += 1;
        await db.SaveChangesAsync(ct);
        return await BuildDetailDtoAsync(ann, actor, ct);
    }

    public async Task<AnnouncementRecipientsDto> GetRecipientsAsync(Account actor, Guid id, CancellationToken ct)
    {
        // Privacy check (Scenario 24): Employees CANNOT inspect read receipt lists!
        if (actor.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "إحصاءات الفتح وقائمة المستلمين متاحة للمشرف أو المدير فقط.");

        var exists = await db.Announcements.AsNoTracking().AnyAsync(a => a.Id == id && a.FacilityId == actor.FacilityId, ct);
        if (!exists)
            throw new ApiProblemException(404, "NOT_FOUND", "التعليم غير موجود.");

        var recips = await db.AnnouncementRecipients.AsNoTracking()
            .Where(r => r.AnnouncementId == id)
            .ToListAsync(ct);

        var accIds = recips.Select(r => r.RecipientAccountId).ToList();
        var accs = await db.Accounts.AsNoTracking()
            .Where(a => accIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var list = recips.Select(r =>
        {
            accs.TryGetValue(r.RecipientAccountId, out var a);
            return new AnnouncementRecipientDto(r.RecipientAccountId, a?.DisplayName ?? string.Empty, a?.Role ?? "employee", r.FirstReadAt);
        }).OrderBy(x => x.DisplayName).ToList();

        return new AnnouncementRecipientsDto(id, list.Count, list.Count(x => x.FirstReadAt != null), list);
    }

    // -------------------------------------------------------------------------
    // Audience Resolver (Scope Enforced + Deduplicated + Deterministic Hash)
    // -------------------------------------------------------------------------
    private async Task<(List<Account> Recipients, string Hash)> ResolveAudienceAsync(
        Account actor,
        AnnouncementAudienceFilterDto filter,
        CancellationToken ct)
    {
        var scopedLocs = actor.Role == "admin"
            ? (await db.Locations.AsNoTracking().Where(l => l.FacilityId == actor.FacilityId).Select(l => l.Id).ToListAsync(ct)).ToHashSet()
            : (await db.AccountScopes.AsNoTracking().Where(s => s.AccountId == actor.Id).Select(s => s.LocationId).ToListAsync(ct)).ToHashSet();

        if (filter.LocationId.HasValue && !scopedLocs.Contains(filter.LocationId.Value))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المختارة خارج نطاق صلاحياتك.");

        var now = clock.UtcNow;
        var targetEmpIds = new HashSet<Guid>();
        var targetAccIds = new HashSet<Guid>();

        switch (filter.AudienceType)
        {
            case "all_in_scope":
            {
                var quals = await db.EmployeeQualifications.AsNoTracking()
                    .Where(q => scopedLocs.Contains(q.LocationId))
                    .Select(q => q.EmployeeId)
                    .ToListAsync(ct);
                var emps = await db.Employees.AsNoTracking()
                    .Where(e => e.FacilityId == actor.FacilityId && e.IsActive &&
                                (scopedLocs.Contains(e.PrimaryLocationId) || quals.Contains(e.Id)))
                    .Select(e => e.Id)
                    .ToListAsync(ct);
                foreach (var id in emps) targetEmpIds.Add(id);
                break;
            }
            case "location_date":
            {
                if (!filter.LocationId.HasValue || string.IsNullOrWhiteSpace(filter.WorkDate) || !DateOnly.TryParse(filter.WorkDate, out var wd))
                    throw new ApiProblemException(422, "INVALID_INPUT", "النقطة والتاريخ مطلوبان.");
                var asgIds = await db.Assignments.AsNoTracking()
                    .Where(a => a.FacilityId == actor.FacilityId && a.LocationId == filter.LocationId.Value && a.WorkDate == wd && a.CancelledAt == null)
                    .Select(a => a.Id)
                    .ToListAsync(ct);
                var emps = await db.EmployeeIntervals.AsNoTracking()
                    .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null && i.Kind == "work")
                    .Select(i => i.EmployeeId)
                    .Distinct()
                    .ToListAsync(ct);
                foreach (var id in emps) targetEmpIds.Add(id);
                break;
            }
            case "shift_date":
            {
                if (!filter.AssignmentId.HasValue)
                    throw new ApiProblemException(422, "INVALID_INPUT", "معرف التكليف مطلوب.");
                var asg = await db.Assignments.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == filter.AssignmentId.Value && a.FacilityId == actor.FacilityId, ct)
                    ?? throw new ApiProblemException(404, "NOT_FOUND", "التكليف غير موجود.");
                if (!scopedLocs.Contains(asg.LocationId))
                    throw new ApiProblemException(403, "OUT_OF_SCOPE", "التكليف خارج نطاق صلاحياتك.");
                var emps = await db.EmployeeIntervals.AsNoTracking()
                    .Where(i => i.AssignmentId == asg.Id && i.SupersededAt == null && i.Kind == "work")
                    .Select(i => i.EmployeeId)
                    .ToListAsync(ct);
                foreach (var id in emps) targetEmpIds.Add(id);
                break;
            }
            case "present_now":
            {
                var filterLocs = filter.LocationId.HasValue ? new HashSet<Guid> { filter.LocationId.Value } : scopedLocs;
                var activeIntervals = await db.EmployeeIntervals.AsNoTracking()
                    .Where(i => i.FacilityId == actor.FacilityId && i.SupersededAt == null && i.Kind == "work" &&
                                i.StartAt <= now && i.EndAt > now)
                    .Select(i => i.Id)
                    .ToListAsync(ct);
                var presentEmps = activeIntervals.Count == 0
                    ? []
                    : await db.AttendanceRecords.AsNoTracking()
                        .Where(r => activeIntervals.Contains(r.IntervalId) &&
                                    filterLocs.Contains(r.LocationId) &&
                                    r.Status == "present")
                        .Select(r => r.EmployeeId)
                        .Distinct()
                        .ToListAsync(ct);
                foreach (var id in presentEmps) targetEmpIds.Add(id);
                break;
            }
            case "assigned_now":
            {
                var filterLocs = filter.LocationId.HasValue ? new HashSet<Guid> { filter.LocationId.Value } : scopedLocs;
                var asgIds = await db.Assignments.AsNoTracking()
                    .Where(a => a.FacilityId == actor.FacilityId && filterLocs.Contains(a.LocationId) &&
                                a.CancelledAt == null && a.StartAt <= now && a.EndAt > now)
                    .Select(a => a.Id)
                    .ToListAsync(ct);
                var emps = asgIds.Count == 0
                    ? []
                    : await db.EmployeeIntervals.AsNoTracking()
                        .Where(i => i.AssignmentId.HasValue && asgIds.Contains(i.AssignmentId.Value) &&
                                    i.SupersededAt == null && i.Kind == "work" && i.StartAt <= now && i.EndAt > now)
                        .Select(i => i.EmployeeId)
                        .Distinct()
                        .ToListAsync(ct);
                foreach (var id in emps) targetEmpIds.Add(id);
                break;
            }
            case "specific_accounts":
            {
                if (filter.AccountIds is null || filter.AccountIds.Count == 0)
                    throw new ApiProblemException(422, "EMPTY_AUDIENCE", "يرجى اختيار مستلم واحد على الأقل.");
                var distinctIds = filter.AccountIds.Distinct().ToList();
                var candidateAccs = await db.Accounts.AsNoTracking()
                    .Where(a => a.FacilityId == actor.FacilityId && distinctIds.Contains(a.Id) && a.IsActive)
                    .ToListAsync(ct);

                // Scope enforcement for supervisors (Scenario 17): reject out-of-scope employee accounts!
                if (actor.Role == "supervisor")
                {
                    var empIds = candidateAccs.Where(a => a.EmployeeId.HasValue).Select(a => a.EmployeeId!.Value).ToList();
                    var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
                    var quals = await db.EmployeeQualifications.AsNoTracking().Where(q => empIds.Contains(q.EmployeeId)).ToListAsync(ct);
                    foreach (var ca in candidateAccs)
                    {
                        if (ca.EmployeeId.HasValue && emps.TryGetValue(ca.EmployeeId.Value, out var emp))
                        {
                            var inScope = scopedLocs.Contains(emp.PrimaryLocationId) ||
                                          quals.Any(q => q.EmployeeId == emp.Id && scopedLocs.Contains(q.LocationId));
                            if (!inScope)
                                throw new ApiProblemException(403, "OUT_OF_SCOPE", $"الموظف {ca.DisplayName} خارج نطاق صلاحياتك.");
                        }
                    }
                }
                foreach (var ca in candidateAccs) targetAccIds.Add(ca.Id);
                break;
            }
            default:
                throw new ApiProblemException(422, "INVALID_INPUT", $"نوع الجمهور غير معروف: {filter.AudienceType}");
        }

        List<Account> recipients;
        if (filter.AudienceType == "specific_accounts")
        {
            recipients = await db.Accounts.AsNoTracking()
                .Where(a => targetAccIds.Contains(a.Id) && a.IsActive)
                .OrderBy(a => a.Id)
                .ToListAsync(ct);
        }
        else
        {
            recipients = targetEmpIds.Count == 0
                ? []
                : await db.Accounts.AsNoTracking()
                    .Where(a => a.FacilityId == actor.FacilityId && a.IsActive && a.EmployeeId != null && targetEmpIds.Contains(a.EmployeeId.Value))
                    .OrderBy(a => a.Id)
                    .ToListAsync(ct);
        }

        var sortedIds = string.Join(",", recipients.Select(r => r.Id));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sortedIds)));
        return (recipients, hash);
    }

    private async Task<AnnouncementDetailDto> BuildDetailDtoAsync(Announcement ann, Account viewer, CancellationToken ct)
    {
        var author = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == ann.CreatedByAccountId, ct);
        var recips = await db.AnnouncementRecipients.AsNoTracking()
            .Where(r => r.AnnouncementId == ann.Id)
            .ToListAsync(ct);

        var myRecip = recips.FirstOrDefault(r => r.RecipientAccountId == viewer.Id);
        var isManager = viewer.Role is ("supervisor" or "admin");

        List<AnnouncementDetailDto>? corrections = null;
        if (ann.ParentAnnouncementId is null)
        {
            var corrRows = await db.Announcements.AsNoTracking()
                .Where(a => a.ParentAnnouncementId == ann.Id)
                .OrderBy(a => a.CreatedAt)
                .ToListAsync(ct);
            if (corrRows.Count > 0)
            {
                corrections = [];
                foreach (var c in corrRows)
                    corrections.Add(await BuildDetailDtoAsync(c, viewer, ct));
            }
        }

        return new AnnouncementDetailDto(
            ann.Id, ann.Body, ann.Priority, ann.AudienceType, ann.IsPinned, ann.Version,
            ann.CreatedAt, author?.DisplayName ?? string.Empty,
            ann.Title, ann.ParentAnnouncementId, ann.ArchivedAt,
            myRecip?.FirstReadAt,
            isManager ? recips.Count : null,
            isManager ? recips.Count(r => r.FirstReadAt != null) : null,
            corrections);
    }

    private async Task LockFacilityAsync(Guid facilityId, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM facility WHERE id = {facilityId} FOR UPDATE", ct);

    private async Task BumpViewerRevisionsAsync(IEnumerable<Guid> accountIds, DateTimeOffset now, CancellationToken ct)
    {
        var distinct = accountIds.Distinct().ToList();
        if (distinct.Count == 0) return;
        var existing = await db.ViewerRevisions.Where(v => distinct.Contains(v.AccountId)).ToListAsync(ct);
        var map = existing.ToDictionary(v => v.AccountId);
        foreach (var id in distinct)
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
