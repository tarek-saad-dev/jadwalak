using System.Text.Json;
using System.Text.RegularExpressions;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B2 Module A & B: Employees, Accounts, Roles/Scopes, Qualifications,
/// Impact Preview, Locations, and Shift Templates.
/// </summary>
public sealed class TeamAndSetupService(JadwalakDbContext db, IClock clock)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly Regex PhoneRegex = new(@"^\+[1-9][0-9]{7,14}$", RegexOptions.Compiled);

    private static void RequireAdmin(Account account)
    {
        if (account.Role != "admin")
            throw new ApiProblemException(403, "FORBIDDEN", "هذا الإجراء متاح للمدير فقط.");
    }

    private static void RequireSupervisorOrAdmin(Account account)
    {
        if (account.Role is not ("supervisor" or "admin"))
            throw new ApiProblemException(403, "FORBIDDEN", "هذا الإجراء متاح للمشرف أو المدير فقط.");
    }

    private async Task<HashSet<Guid>> GetScopedLocationsAsync(Account account, CancellationToken ct)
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

    // -------------------------------------------------------------------------
    // Employees
    // -------------------------------------------------------------------------
    public async Task<EmployeesListDto> ListEmployeesAsync(
        Account account,
        string? search,
        Guid? locationId,
        bool? activeOnly,
        CancellationToken ct)
    {
        RequireSupervisorOrAdmin(account);
        var scopedLocs = await GetScopedLocationsAsync(account, ct);

        if (locationId.HasValue && !scopedLocs.Contains(locationId.Value))
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "النقطة المطلوبة خارج نطاق صلاحياتك.");

        var locationsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == account.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.FacilityId == account.FacilityId)
            .OrderBy(e => e.Code)
            .ToListAsync(ct);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == account.FacilityId && a.EmployeeId != null)
            .ToListAsync(ct);
        var accByEmp = accounts.GroupBy(a => a.EmployeeId!.Value).ToDictionary(g => g.Key, g => g.First());

        var quals = await db.EmployeeQualifications.AsNoTracking().ToListAsync(ct);
        var qualsByEmp = quals.GroupBy(q => q.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var items = new List<EmployeeDetailDto>();
        foreach (var e in employees)
        {
            if (activeOnly == true && !e.IsActive) continue;

            var empQuals = qualsByEmp.TryGetValue(e.Id, out var qList) ? qList : [];
            // Supervisor sees employees whose primary location OR any qualification is in scope
            if (account.Role != "admin")
            {
                var inScope = scopedLocs.Contains(e.PrimaryLocationId) ||
                              empQuals.Any(q => scopedLocs.Contains(q.LocationId));
                if (!inScope) continue;
            }

            if (locationId.HasValue)
            {
                var matchesLoc = e.PrimaryLocationId == locationId.Value ||
                                 empQuals.Any(q => q.LocationId == locationId.Value);
                if (!matchesLoc) continue;
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                if (!e.DisplayName.Contains(s, StringComparison.OrdinalIgnoreCase) &&
                    !e.Code.Contains(s, StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            accByEmp.TryGetValue(e.Id, out var acc);
            items.Add(BuildEmployeeDto(e, acc, empQuals, locationsById));
        }

        // Pure admin accounts without EmployeeId are NEVER counted as active lifeguards
        var activeLifeguards = items.Count(x => x.IsActive);
        return new EmployeesListDto(items, activeLifeguards);
    }

    public async Task<EmployeeDetailDto> GetEmployeeAsync(Account account, Guid employeeId, CancellationToken ct)
    {
        RequireSupervisorOrAdmin(account);
        var scopedLocs = await GetScopedLocationsAsync(account, ct);

        var emp = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.FacilityId == account.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الموظف غير موجود.");

        var quals = await db.EmployeeQualifications.AsNoTracking()
            .Where(q => q.EmployeeId == emp.Id)
            .ToListAsync(ct);

        if (account.Role != "admin" &&
            !scopedLocs.Contains(emp.PrimaryLocationId) &&
            !quals.Any(q => scopedLocs.Contains(q.LocationId)))
        {
            throw new ApiProblemException(403, "OUT_OF_SCOPE", "الموظف خارج نطاق صلاحياتك.");
        }

        var acc = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.EmployeeId == emp.Id, ct);
        var locationsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == account.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        return BuildEmployeeDto(emp, acc, quals, locationsById);
    }

    public async Task<EmployeeDetailDto> CreateEmployeeAsync(
        Account actor,
        CreateEmployeeDto input,
        string traceId,
        CancellationToken ct)
    {
        RequireAdmin(actor);

        var code = input.Code?.Trim() ?? string.Empty;
        var name = input.DisplayName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name))
            throw new ApiProblemException(422, "INVALID_INPUT", "كود الموظف واسمه مطلوبان.");

        if (input.SwapAvailability is not ("yes" or "unknown" or "no"))
            throw new ApiProblemException(422, "INVALID_INPUT", "قيمة تفضيل التبديل غير صالحة.");

        var existsCode = await db.Employees.AnyAsync(e => e.FacilityId == actor.FacilityId && e.Code == code, ct);
        if (existsCode)
            throw new ApiProblemException(409, "DUPLICATE_CODE", "كود الموظف مستخدم بالفعل داخل المجمع.");

        var primaryLoc = await db.Locations.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == input.PrimaryLocationId && l.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(422, "INVALID_LOCATION", "النقطة الأساسية غير موجودة.");

        var qualifiedIds = (input.QualifiedLocationIds ?? []).Distinct().ToList();
        if (qualifiedIds.Count > 0)
        {
            var validLocCount = await db.Locations.CountAsync(
                l => l.FacilityId == actor.FacilityId && qualifiedIds.Contains(l.Id), ct);
            if (validLocCount != qualifiedIds.Count)
                throw new ApiProblemException(422, "INVALID_LOCATION", "إحدى نقاط الأهلية غير موجودة.");
        }

        string? normalizedPhone = null;
        string accountRole = input.Role ?? "employee";
        if (!string.IsNullOrWhiteSpace(input.PhoneE164))
        {
            normalizedPhone = input.PhoneE164.Trim();
            if (!PhoneRegex.IsMatch(normalizedPhone))
                throw new ApiProblemException(422, "INVALID_PHONE", "صيغة رقم الهاتف غير صالحة (E.164).");
            if (accountRole is not ("employee" or "supervisor" or "admin"))
                throw new ApiProblemException(422, "INVALID_ROLE", "الدور غير صالح.");

            var phoneUsed = await db.Accounts.AnyAsync(a => a.PhoneE164 == normalizedPhone, ct);
            if (phoneUsed)
                throw new ApiProblemException(409, "DUPLICATE_PHONE", "رقم الهاتف مستخدم بالفعل لحساب آخر.");
        }

        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var emp = new Employee
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            Code = code,
            DisplayName = name,
            PrimaryLocationId = primaryLoc.Id,
            SwapAvailability = input.SwapAvailability,
            IsActive = true,
        };
        db.Employees.Add(emp);
        await db.SaveChangesAsync(ct);

        var quals = new List<EmployeeQualification>();
        foreach (var locId in qualifiedIds)
        {
            var q = new EmployeeQualification
            {
                EmployeeId = emp.Id,
                LocationId = locId,
                ValidFrom = now.AddDays(-1),
                ValidTo = null,
            };
            quals.Add(q);
            db.EmployeeQualifications.Add(q);
        }

        Account? createdAccount = null;
        if (normalizedPhone is not null)
        {
            createdAccount = new Account
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                EmployeeId = emp.Id,
                PhoneE164 = normalizedPhone,
                DisplayName = name,
                Role = accountRole,
                IsActive = true,
            };
            db.Accounts.Add(createdAccount);
            await db.SaveChangesAsync(ct);

            db.ViewerRevisions.Add(new ViewerRevision
            {
                AccountId = createdAccount.Id,
                Revision = 1,
                UpdatedAt = now,
            });
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "employee",
            SubjectId = emp.Id,
            Action = "employee_created",
            AfterJson = JsonSerializer.Serialize(new { emp.Code, emp.DisplayName, emp.PrimaryLocationId, qualifiedIds }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var locationsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);
        return BuildEmployeeDto(emp, createdAccount, quals, locationsById);
    }

    public async Task<ImpactPreviewDto> PreviewEmployeeImpactAsync(
        Account actor,
        Guid employeeId,
        ImpactPreviewRequestDto input,
        CancellationToken ct)
    {
        RequireAdmin(actor);
        var emp = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الموظف غير موجود.");

        return await ComputeImpactAsync(emp, input, ct);
    }

    public async Task<EmployeeDetailDto> UpdateEmployeeAsync(
        Account actor,
        Guid employeeId,
        UpdateEmployeeDto input,
        string traceId,
        CancellationToken ct)
    {
        RequireAdmin(actor);
        var emp = await db.Employees
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الموظف غير موجود.");

        var now = clock.UtcNow;

        if (input.IsActive == false && emp.IsActive)
        {
            var impact = await ComputeImpactAsync(emp, new ImpactPreviewRequestDto(DeactivateEmployee: true), ct);
            if (impact.BlocksChange)
            {
                throw new ApiProblemException(
                    422,
                    "EMPLOYEE_HAS_UPCOMING_PUBLISHED_SHIFTS",
                    $"لا يمكن تعطيل الموظف لوجود {impact.ImpactedAssignments.Count} وردية منشورة قادمة؛ يرجى إعادة إسنادها أولًا.");
            }
        }

        if (input.PrimaryLocationId.HasValue)
        {
            var locExists = await db.Locations.AnyAsync(
                l => l.Id == input.PrimaryLocationId.Value && l.FacilityId == actor.FacilityId, ct);
            if (!locExists)
                throw new ApiProblemException(422, "INVALID_LOCATION", "النقطة الأساسية غير موجودة.");
            emp.PrimaryLocationId = input.PrimaryLocationId.Value;
        }

        if (!string.IsNullOrWhiteSpace(input.DisplayName))
            emp.DisplayName = input.DisplayName.Trim();

        if (input.SwapAvailability is not null)
        {
            if (input.SwapAvailability is not ("yes" or "unknown" or "no"))
                throw new ApiProblemException(422, "INVALID_INPUT", "قيمة تفضيل التبديل غير صالحة.");
            emp.SwapAvailability = input.SwapAvailability;
        }

        if (input.IsActive.HasValue)
            emp.IsActive = input.IsActive.Value;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "employee",
            SubjectId = emp.Id,
            Action = "employee_updated",
            AfterJson = JsonSerializer.Serialize(new { emp.DisplayName, emp.PrimaryLocationId, emp.SwapAvailability, emp.IsActive }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });

        await db.SaveChangesAsync(ct);
        return await GetEmployeeAsync(actor, emp.Id, ct);
    }

    public async Task<EmployeeDetailDto> UpsertQualificationAsync(
        Account actor,
        Guid employeeId,
        UpsertQualificationDto input,
        string traceId,
        CancellationToken ct)
    {
        RequireAdmin(actor);
        var emp = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && e.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الموظف غير موجود.");

        var locExists = await db.Locations.AnyAsync(
            l => l.Id == input.LocationId && l.FacilityId == actor.FacilityId, ct);
        if (!locExists)
            throw new ApiProblemException(422, "INVALID_LOCATION", "النقطة غير موجودة.");

        if (input.ValidTo.HasValue && input.ValidTo.Value <= input.ValidFrom)
            throw new ApiProblemException(422, "INVALID_INPUT", "تاريخ انتهاء الأهلية يجب أن يكون بعد تاريخ بدايتها.");

        // Check impact on upcoming published shifts before ending or removing qualification
        if (input.Remove || input.ValidTo.HasValue)
        {
            var impact = await ComputeImpactAsync(emp, new ImpactPreviewRequestDto(
                QualificationLocationId: input.LocationId,
                QualificationValidTo: input.ValidTo,
                RemoveQualification: input.Remove), ct);
            if (impact.BlocksChange)
            {
                throw new ApiProblemException(
                    422,
                    "QUALIFICATION_BLOCKS_PUBLISHED_SHIFTS",
                    $"لا يمكن إنهاء أو حذف الأهلية لوجود {impact.ImpactedAssignments.Count} وردية منشورة قادمة على هذه النقطة؛ يرجى إعادة إسنادها أولًا.");
            }
        }

        var existing = await db.EmployeeQualifications
            .FirstOrDefaultAsync(q => q.EmployeeId == emp.Id && q.LocationId == input.LocationId, ct);

        if (input.Remove)
        {
            if (existing is not null)
                db.EmployeeQualifications.Remove(existing);
        }
        else if (existing is null)
        {
            db.EmployeeQualifications.Add(new EmployeeQualification
            {
                EmployeeId = emp.Id,
                LocationId = input.LocationId,
                ValidFrom = input.ValidFrom.ToUniversalTime(),
                ValidTo = input.ValidTo?.ToUniversalTime(),
            });
        }
        else
        {
            existing.ValidFrom = input.ValidFrom.ToUniversalTime();
            existing.ValidTo = input.ValidTo?.ToUniversalTime();
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "employee_qualification",
            SubjectId = emp.Id,
            Action = input.Remove ? "qualification_removed" : "qualification_upserted",
            AfterJson = JsonSerializer.Serialize(input, JsonOpts),
            CorrelationId = traceId,
            At = clock.UtcNow,
        });

        await db.SaveChangesAsync(ct);
        return await GetEmployeeAsync(actor, emp.Id, ct);
    }

    private async Task<ImpactPreviewDto> ComputeImpactAsync(
        Employee emp,
        ImpactPreviewRequestDto input,
        CancellationToken ct)
    {
        var now = clock.UtcNow;
        var upcomingIntervals = await db.EmployeeIntervals.AsNoTracking()
            .Where(i => i.EmployeeId == emp.Id && i.SupersededAt == null && i.Kind == "work" && i.EndAt > now && i.AssignmentId != null)
            .ToListAsync(ct);

        var asgIds = upcomingIntervals.Select(i => i.AssignmentId!.Value).Distinct().ToList();
        var assignments = asgIds.Count == 0
            ? []
            : await db.Assignments.AsNoTracking()
                .Where(a => asgIds.Contains(a.Id) && a.CancelledAt == null)
                .ToListAsync(ct);

        var periodIds = assignments.Select(a => a.PeriodId).Distinct().ToList();
        var periodsById = periodIds.Count == 0
            ? new Dictionary<Guid, SchedulePeriod>()
            : await db.SchedulePeriods.AsNoTracking()
                .Where(p => periodIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, ct);

        var locsById = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == emp.FacilityId)
            .ToDictionaryAsync(l => l.Id, ct);

        var impacted = new List<ImpactedAssignmentDto>();
        foreach (var a in assignments)
        {
            if (!periodsById.TryGetValue(a.PeriodId, out var period)) continue;
            var isAffected = false;
            if (input.DeactivateEmployee == true)
            {
                isAffected = true;
            }
            else if (input.QualificationLocationId.HasValue && a.LocationId == input.QualificationLocationId.Value)
            {
                if (input.RemoveQualification)
                    isAffected = true;
                else if (input.QualificationValidTo.HasValue && a.EndAt > input.QualificationValidTo.Value.ToUniversalTime())
                    isAffected = true;
            }

            if (isAffected)
            {
                impacted.Add(new ImpactedAssignmentDto(
                    a.Id,
                    a.PeriodId,
                    period.Status,
                    a.LocationId,
                    a.LocationNameSnapshot ?? locsById[a.LocationId].Name,
                    a.WorkDate.ToString("yyyy-MM-dd"),
                    a.StartAt,
                    a.EndAt));
            }
        }

        var openSwaps = await db.SwapRequests.AsNoTracking()
            .Where(s =>
                s.FacilityId == emp.FacilityId &&
                (s.Status == "pending_counterpart" || s.Status == "pending_supervisor") &&
                (s.RequesterEmployeeId == emp.Id || s.CounterpartEmployeeId == emp.Id))
            .Select(s => s.Id)
            .ToListAsync(ct);

        var blocks = impacted.Any(x => x.PeriodStatus == "published");
        var msgs = new List<string>();
        if (blocks)
            msgs.Add($"يوجد {impacted.Count(x => x.PeriodStatus == "published")} تكليف منشور قادم سيتأثر ويجب إعادة إسناده قبل الحفظ.");
        if (openSwaps.Count > 0)
            msgs.Add($"يوجد {openSwaps.Count} طلب تبديل مفتوح مرتبط بهذا الموظف.");

        return new ImpactPreviewDto(emp.Id, blocks, impacted, openSwaps, msgs);
    }

    // -------------------------------------------------------------------------
    // Accounts & Roles & Session Revocation
    // -------------------------------------------------------------------------
    public async Task<AccountsListDto> ListAccountsAsync(Account actor, CancellationToken ct)
    {
        RequireAdmin(actor);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.FacilityId == actor.FacilityId)
            .OrderBy(a => a.Role)
            .ThenBy(a => a.DisplayName)
            .ToListAsync(ct);

        var scopes = await db.AccountScopes.AsNoTracking().ToListAsync(ct);
        var scopeByAcc = scopes.GroupBy(s => s.AccountId).ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(x => x.LocationId).ToList());

        return new AccountsListDto(accounts.Select(a => new AccountDetailDto(
            a.Id,
            a.EmployeeId,
            a.PhoneE164,
            a.DisplayName,
            a.Role,
            a.IsActive,
            scopeByAcc.TryGetValue(a.Id, out var sc) ? sc : Array.Empty<Guid>())).ToList());
    }

    public async Task<AccountDetailDto> CreateAccountAsync(
        Account actor,
        CreateAccountDto input,
        string traceId,
        CancellationToken ct)
    {
        RequireAdmin(actor);

        var phone = input.PhoneE164?.Trim() ?? string.Empty;
        if (!PhoneRegex.IsMatch(phone))
            throw new ApiProblemException(422, "INVALID_PHONE", "صيغة رقم الهاتف غير صالحة (E.164).");
        if (input.Role is not ("employee" or "supervisor" or "admin"))
            throw new ApiProblemException(422, "INVALID_ROLE", "الدور غير صالح.");
        if (string.IsNullOrWhiteSpace(input.DisplayName))
            throw new ApiProblemException(422, "INVALID_INPUT", "اسم الحساب مطلوب.");

        if (await db.Accounts.AnyAsync(a => a.PhoneE164 == phone, ct))
            throw new ApiProblemException(409, "DUPLICATE_PHONE", "رقم الهاتف مسجل بالفعل لحساب آخر.");

        if (input.EmployeeId.HasValue)
        {
            var empExists = await db.Employees.AnyAsync(e => e.Id == input.EmployeeId.Value && e.FacilityId == actor.FacilityId, ct);
            if (!empExists)
                throw new ApiProblemException(422, "INVALID_EMPLOYEE", "الموظف المرتبط غير موجود.");
        }

        var now = clock.UtcNow;
        var acc = new Account
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            EmployeeId = input.EmployeeId,
            PhoneE164 = phone,
            DisplayName = input.DisplayName.Trim(),
            Role = input.Role,
            IsActive = true,
        };
        db.Accounts.Add(acc);
        await db.SaveChangesAsync(ct);

        var scopeIds = (input.ScopeLocationIds ?? []).Distinct().ToList();
        foreach (var locId in scopeIds)
            db.AccountScopes.Add(new AccountScope { AccountId = acc.Id, LocationId = locId });

        db.ViewerRevisions.Add(new ViewerRevision { AccountId = acc.Id, Revision = 1, UpdatedAt = now });
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "account",
            SubjectId = acc.Id,
            Action = "account_created",
            AfterJson = JsonSerializer.Serialize(new { acc.Role, acc.EmployeeId, scopeIds }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });
        await db.SaveChangesAsync(ct);

        return new AccountDetailDto(acc.Id, acc.EmployeeId, acc.PhoneE164, acc.DisplayName, acc.Role, acc.IsActive, scopeIds);
    }

    public async Task<AccountDetailDto> UpdateAccountAsync(
        Account actor,
        Guid accountId,
        UpdateAccountDto input,
        string traceId,
        CancellationToken ct)
    {
        RequireAdmin(actor);
        var acc = await db.Accounts
            .FirstOrDefaultAsync(a => a.Id == accountId && a.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الحساب غير موجود.");

        // Protect last active admin from deactivation or demotion
        var willLoseAdmin = acc.Role == "admin" && acc.IsActive &&
                            (input.IsActive == false || (input.Role is not null && input.Role != "admin"));
        if (willLoseAdmin)
        {
            var activeAdmins = await db.Accounts.CountAsync(
                a => a.FacilityId == actor.FacilityId && a.Role == "admin" && a.IsActive && a.Id != acc.Id, ct);
            if (activeAdmins == 0)
                throw new ApiProblemException(422, "LAST_ADMIN_PROTECTED", "لا يمكن تعطيل آخر مدير نشط أو خفض دوره.");
        }

        var revokeSessions = false;
        if (input.PhoneE164 is not null)
        {
            var phone = input.PhoneE164.Trim();
            if (!PhoneRegex.IsMatch(phone))
                throw new ApiProblemException(422, "INVALID_PHONE", "صيغة رقم الهاتف غير صالحة.");
            if (phone != acc.PhoneE164)
            {
                if (await db.Accounts.AnyAsync(a => a.PhoneE164 == phone && a.Id != acc.Id, ct))
                    throw new ApiProblemException(409, "DUPLICATE_PHONE", "رقم الهاتف مسجل لحساب آخر.");
                acc.PhoneE164 = phone;
                revokeSessions = true;
            }
        }

        if (!string.IsNullOrWhiteSpace(input.DisplayName))
            acc.DisplayName = input.DisplayName.Trim();

        if (input.Role is not null && input.Role != acc.Role)
        {
            if (input.Role is not ("employee" or "supervisor" or "admin"))
                throw new ApiProblemException(422, "INVALID_ROLE", "الدور غير صالح.");
            acc.Role = input.Role;
            revokeSessions = true;
        }

        if (input.IsActive.HasValue && input.IsActive.Value != acc.IsActive)
        {
            acc.IsActive = input.IsActive.Value;
            if (!acc.IsActive) revokeSessions = true;
        }

        List<Guid> finalScopes;
        if (input.ScopeLocationIds is not null)
        {
            var oldScopes = await db.AccountScopes.Where(s => s.AccountId == acc.Id).ToListAsync(ct);
            db.AccountScopes.RemoveRange(oldScopes);
            finalScopes = input.ScopeLocationIds.Distinct().ToList();
            foreach (var locId in finalScopes)
                db.AccountScopes.Add(new AccountScope { AccountId = acc.Id, LocationId = locId });
            revokeSessions = true;
        }
        else
        {
            finalScopes = await db.AccountScopes.AsNoTracking()
                .Where(s => s.AccountId == acc.Id)
                .Select(s => s.LocationId)
                .ToListAsync(ct);
        }

        var now = clock.UtcNow;
        if (revokeSessions)
        {
            var activeSessions = await db.UserSessions
                .Where(s => s.AccountId == acc.Id && s.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var s in activeSessions) s.RevokedAt = now;
        }

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "account",
            SubjectId = acc.Id,
            Action = "account_updated",
            AfterJson = JsonSerializer.Serialize(new { acc.Role, acc.IsActive, finalScopes, revokedSessions = revokeSessions }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });

        await db.SaveChangesAsync(ct);
        return new AccountDetailDto(acc.Id, acc.EmployeeId, acc.PhoneE164, acc.DisplayName, acc.Role, acc.IsActive, finalScopes);
    }

    public async Task RevokeAccountSessionsAsync(Account actor, Guid accountId, string traceId, CancellationToken ct)
    {
        RequireAdmin(actor);
        var acc = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId && a.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "الحساب غير موجود.");

        var now = clock.UtcNow;
        var sessions = await db.UserSessions
            .Where(s => s.AccountId == acc.Id && s.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var s in sessions) s.RevokedAt = now;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "account",
            SubjectId = acc.Id,
            Action = "sessions_revoked",
            AfterJson = JsonSerializer.Serialize(new { count = sessions.Count }, JsonOpts),
            CorrelationId = traceId,
            At = now,
        });
        await db.SaveChangesAsync(ct);
    }

    // -------------------------------------------------------------------------
    // Locations & Shift Templates
    // -------------------------------------------------------------------------
    public async Task<LocationsListDto> ListLocationsAsync(Account actor, CancellationToken ct)
    {
        var locs = await db.Locations.AsNoTracking()
            .Where(l => l.FacilityId == actor.FacilityId)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Name)
            .ToListAsync(ct);

        return new LocationsListDto(locs.Select(l => new LocationDetailDto(
            l.Id, l.Name, l.SortOrder, l.DefaultRequiredPerShift, l.IsActive)).ToList());
    }

    public async Task<LocationDetailDto> CreateLocationAsync(Account actor, CreateLocationDto input, string traceId, CancellationToken ct)
    {
        RequireAdmin(actor);
        var name = input.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name) || input.DefaultRequiredPerShift < 0)
            throw new ApiProblemException(422, "INVALID_INPUT", "بيانات النقطة غير صالحة.");

        var loc = new Location
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            Name = name,
            SortOrder = input.SortOrder,
            DefaultRequiredPerShift = input.DefaultRequiredPerShift,
            IsActive = true,
        };
        db.Locations.Add(loc);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "location",
            SubjectId = loc.Id,
            Action = "location_created",
            AfterJson = JsonSerializer.Serialize(loc, JsonOpts),
            CorrelationId = traceId,
            At = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return new LocationDetailDto(loc.Id, loc.Name, loc.SortOrder, loc.DefaultRequiredPerShift, loc.IsActive);
    }

    public async Task<LocationDetailDto> UpdateLocationAsync(Account actor, Guid locationId, UpdateLocationDto input, string traceId, CancellationToken ct)
    {
        RequireAdmin(actor);
        var loc = await db.Locations
            .FirstOrDefaultAsync(l => l.Id == locationId && l.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "النقطة غير موجودة.");

        // Updating Name / DefaultRequiredPerShift / IsActive applies to FUTURE selections only;
        // existing assignments keep location_name_snapshot and existing coverage_windows are untouched!
        if (!string.IsNullOrWhiteSpace(input.Name)) loc.Name = input.Name.Trim();
        if (input.SortOrder.HasValue) loc.SortOrder = input.SortOrder.Value;
        if (input.DefaultRequiredPerShift.HasValue)
        {
            if (input.DefaultRequiredPerShift.Value < 0)
                throw new ApiProblemException(422, "INVALID_INPUT", "الاحتياج الافتراضي لا يمكن أن يكون سالبًا.");
            loc.DefaultRequiredPerShift = input.DefaultRequiredPerShift.Value;
        }
        if (input.IsActive.HasValue) loc.IsActive = input.IsActive.Value;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "location",
            SubjectId = loc.Id,
            Action = "location_updated",
            AfterJson = JsonSerializer.Serialize(loc, JsonOpts),
            CorrelationId = traceId,
            At = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return new LocationDetailDto(loc.Id, loc.Name, loc.SortOrder, loc.DefaultRequiredPerShift, loc.IsActive);
    }

    public async Task<ShiftTemplatesListDto> ListShiftTemplatesAsync(Account actor, CancellationToken ct)
    {
        var list = await db.ShiftTemplates.AsNoTracking()
            .Where(t => t.FacilityId == actor.FacilityId)
            .OrderBy(t => t.StartHour)
            .ThenBy(t => t.StartMinute)
            .ToListAsync(ct);

        return new ShiftTemplatesListDto(list.Select(t => new ShiftTemplateDetailDto(
            t.Id, t.Label, t.StartHour, t.StartMinute, t.EndHour, t.EndMinute, t.EndDayOffset, t.IsActive)).ToList());
    }

    public async Task<ShiftTemplateDetailDto> CreateShiftTemplateAsync(Account actor, CreateShiftTemplateDto input, string traceId, CancellationToken ct)
    {
        RequireAdmin(actor);
        if (string.IsNullOrWhiteSpace(input.Label))
            throw new ApiProblemException(422, "INVALID_INPUT", "اسم قالب الوردية مطلوب.");

        var tpl = new ShiftTemplate
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            Label = input.Label.Trim(),
            StartHour = input.StartHour,
            StartMinute = input.StartMinute,
            EndHour = input.EndHour,
            EndMinute = input.EndMinute,
            EndDayOffset = input.EndDayOffset,
            IsActive = true,
        };
        db.ShiftTemplates.Add(tpl);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "shift_template",
            SubjectId = tpl.Id,
            Action = "template_created",
            AfterJson = JsonSerializer.Serialize(tpl, JsonOpts),
            CorrelationId = traceId,
            At = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return new ShiftTemplateDetailDto(tpl.Id, tpl.Label, tpl.StartHour, tpl.StartMinute, tpl.EndHour, tpl.EndMinute, tpl.EndDayOffset, tpl.IsActive);
    }

    public async Task<ShiftTemplateDetailDto> UpdateShiftTemplateAsync(Account actor, Guid templateId, UpdateShiftTemplateDto input, string traceId, CancellationToken ct)
    {
        RequireAdmin(actor);
        var tpl = await db.ShiftTemplates
            .FirstOrDefaultAsync(t => t.Id == templateId && t.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "NOT_FOUND", "قالب الوردية غير موجود.");

        // Applies only to future assignments; never mutates existing assignments!
        if (!string.IsNullOrWhiteSpace(input.Label)) tpl.Label = input.Label.Trim();
        if (input.StartHour.HasValue) tpl.StartHour = input.StartHour.Value;
        if (input.StartMinute.HasValue) tpl.StartMinute = input.StartMinute.Value;
        if (input.EndHour.HasValue) tpl.EndHour = input.EndHour.Value;
        if (input.EndMinute.HasValue) tpl.EndMinute = input.EndMinute.Value;
        if (input.EndDayOffset.HasValue) tpl.EndDayOffset = input.EndDayOffset.Value;
        if (input.IsActive.HasValue) tpl.IsActive = input.IsActive.Value;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "shift_template",
            SubjectId = tpl.Id,
            Action = "template_updated",
            AfterJson = JsonSerializer.Serialize(tpl, JsonOpts),
            CorrelationId = traceId,
            At = clock.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        return new ShiftTemplateDetailDto(tpl.Id, tpl.Label, tpl.StartHour, tpl.StartMinute, tpl.EndHour, tpl.EndMinute, tpl.EndDayOffset, tpl.IsActive);
    }

    private static EmployeeDetailDto BuildEmployeeDto(
        Employee e,
        Account? acc,
        IReadOnlyList<EmployeeQualification> quals,
        IReadOnlyDictionary<Guid, Location> locationsById)
    {
        var primaryName = locationsById.TryGetValue(e.PrimaryLocationId, out var pl) ? pl.Name : string.Empty;
        var qDtos = quals.Select(q => new EmployeeQualificationDto(
            q.LocationId,
            locationsById.TryGetValue(q.LocationId, out var ql) ? ql.Name : string.Empty,
            q.ValidFrom,
            q.ValidTo)).ToList();

        return new EmployeeDetailDto(
            e.Id,
            e.Code,
            e.DisplayName,
            e.PrimaryLocationId,
            primaryName,
            e.SwapAvailability,
            e.IsActive,
            acc?.Id,
            acc?.PhoneE164,
            acc?.Role,
            qDtos);
    }
}
