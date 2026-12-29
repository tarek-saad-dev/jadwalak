using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Data;

/// <summary>
/// Deterministic explicit-only seeder for the Section 3 Reference Scenario
/// and Section 10 B1 tests. NEVER resets data automatically on server startup.
/// </summary>
public static class B1Seeder
{
    // Fixed deterministic UUIDs matching Section 3 & Section 8 examples
    public static readonly Guid FacilityId = Guid.Parse("00000000-0000-4000-8000-000000000001");

    public static readonly Guid LocMainId = Guid.Parse("00000000-0000-4000-8000-000000000101");
    public static readonly Guid LocOlympicId = Guid.Parse("00000000-0000-4000-8000-000000000102");
    public static readonly Guid LocTrainingId = Guid.Parse("00000000-0000-4000-8000-000000000103");
    public static readonly Guid LocMickeyId = Guid.Parse("00000000-0000-4000-8000-000000000104");
    public static readonly Guid LocFamilyId = Guid.Parse("00000000-0000-4000-8000-000000000105");

    public static readonly Guid EmpAhmedId = Guid.Parse("00000000-0000-4000-8000-000000000201");
    public static readonly Guid EmpMohamedId = Guid.Parse("00000000-0000-4000-8000-000000000202");
    public static readonly Guid EmpKarimId = Guid.Parse("00000000-0000-4000-8000-000000000203");
    public static readonly Guid EmpZiadId = Guid.Parse("00000000-0000-4000-8000-000000000204");
    public static readonly Guid EmpYoussefId = Guid.Parse("00000000-0000-4000-8000-000000000205");

    public static readonly Guid AccAhmedId = Guid.Parse("00000000-0000-4000-8000-000000000301");
    public static readonly Guid AccMohamedId = Guid.Parse("00000000-0000-4000-8000-000000000302");
    public static readonly Guid AccSupervisorTamerId = Guid.Parse("00000000-0000-4000-8000-000000000303");
    public static readonly Guid AccSupervisorScopedId = Guid.Parse("00000000-0000-4000-8000-000000000304");
    public static readonly Guid AccKarimId = Guid.Parse("00000000-0000-4000-8000-000000000305");
    public static readonly Guid AccYoussefId = Guid.Parse("00000000-0000-4000-8000-000000000306");
    public static readonly Guid AccAdminId = Guid.Parse("00000000-0000-4000-8000-000000000307");

    // Exact Slot A (version 4) & Slot B (version 7) from Section 3 & Section 8!
    public static readonly Guid SlotAId = Guid.Parse("10000000-0000-4000-8000-000000000001");
    public static readonly Guid SlotBId = Guid.Parse("10000000-0000-4000-8000-000000000002");
    public static readonly Guid SlotKarim1Id = Guid.Parse("10000000-0000-4000-8000-000000000003");
    public static readonly Guid SlotKarim2Id = Guid.Parse("10000000-0000-4000-8000-000000000004");
    public static readonly Guid SlotZiadId = Guid.Parse("10000000-0000-4000-8000-000000000005");
    public static readonly Guid SlotYoussefId = Guid.Parse("10000000-0000-4000-8000-000000000006");

    public static readonly Guid PeriodId = Guid.Parse("00000000-0000-4000-8000-000000000401");

    public const string PhoneAhmed = "+201012004500";
    public const string PhoneMohamed = "+201012006085";
    public const string PhoneSupervisorTamer = "+201012012425";
    public const string PhoneSupervisorScoped = "+201012012742";
    public const string PhoneKarim = "+201012004817";
    public const string PhoneYoussef = "+201012005134";
    public const string PhoneAdmin = "+201012013059";

    /// <summary>
    /// Seeds once if facility does not exist. For dev mode, pass scenarioDate = today + 3 days
    /// (movable) or 2026-12-31 for the Section 3 deterministic test fixture.
    /// </summary>
    public static async Task<bool> SeedIfEmptyAsync(
        JadwalakDbContext db,
        DateOnly scenarioWorkDate,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        if (await db.Facilities.AnyAsync(ct)) return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        db.Facilities.Add(new Facility
        {
            Id = FacilityId,
            Name = "مجمع حمامات السباحة — جدولك",
            TimeZone = "Africa/Cairo",
            LockTick = 1,
        });
        await db.SaveChangesAsync(ct);

        db.PolicyVersions.Add(new PolicyVersion
        {
            Id = Guid.Parse("00000000-0000-4000-8000-000000000010"),
            FacilityId = FacilityId,
            EffectiveFrom = nowUtc.AddDays(-30),
            SwapExpiryHours = 24,
            MinRestHours = 0,
            TransitionMinutes = 0,
            ApprovedBy = "م. شريف عبد الله سالم",
        });

        var locations = new[]
        {
            new Location { Id = LocMainId, FacilityId = FacilityId, Name = "الرئيسي", SortOrder = 1, IsActive = true },
            new Location { Id = LocOlympicId, FacilityId = FacilityId, Name = "الأوليمبي", SortOrder = 2, IsActive = true },
            new Location { Id = LocTrainingId, FacilityId = FacilityId, Name = "التدريبي", SortOrder = 3, IsActive = true },
            new Location { Id = LocMickeyId, FacilityId = FacilityId, Name = "الصيفية «الميكي»", SortOrder = 4, IsActive = true },
            new Location { Id = LocFamilyId, FacilityId = FacilityId, Name = "الفاميلي", SortOrder = 5, IsActive = true },
        };
        db.Locations.AddRange(locations);

        var tpl93 = new ShiftTemplate { Id = Guid.Parse("00000000-0000-4000-8000-000000000501"), FacilityId = FacilityId, Label = "٩ – ٣", StartHour = 9, StartMinute = 0, EndHour = 15, EndMinute = 0, EndDayOffset = 0 };
        var tpl17 = new ShiftTemplate { Id = Guid.Parse("00000000-0000-4000-8000-000000000502"), FacilityId = FacilityId, Label = "١ – ٧", StartHour = 13, StartMinute = 0, EndHour = 19, EndMinute = 0, EndDayOffset = 0 };
        var tpl39 = new ShiftTemplate { Id = Guid.Parse("00000000-0000-4000-8000-000000000503"), FacilityId = FacilityId, Label = "٣ – ٩", StartHour = 15, StartMinute = 0, EndHour = 21, EndMinute = 0, EndDayOffset = 0 };
        var tpl612 = new ShiftTemplate { Id = Guid.Parse("00000000-0000-4000-8000-000000000504"), FacilityId = FacilityId, Label = "٦ – ١٢", StartHour = 18, StartMinute = 0, EndHour = 0, EndMinute = 0, EndDayOffset = 1 };
        db.ShiftTemplates.AddRange(tpl93, tpl17, tpl39, tpl612);
        await db.SaveChangesAsync(ct);

        db.Employees.AddRange(
            new Employee { Id = EmpAhmedId, FacilityId = FacilityId, Code = "LG-001", DisplayName = "أحمد محمود الشناوي", PrimaryLocationId = LocMainId, SwapAvailability = "yes", IsActive = true },
            new Employee { Id = EmpMohamedId, FacilityId = FacilityId, Code = "LG-002", DisplayName = "محمد صلاح الدين علي", PrimaryLocationId = LocOlympicId, SwapAvailability = "yes", IsActive = true },
            new Employee { Id = EmpKarimId, FacilityId = FacilityId, Code = "LG-003", DisplayName = "كريم حسن عبد الرحمن", PrimaryLocationId = LocMainId, SwapAvailability = "unknown", IsActive = true },
            new Employee { Id = EmpZiadId, FacilityId = FacilityId, Code = "LG-004", DisplayName = "زياد وائل عبد الفتاح", PrimaryLocationId = LocOlympicId, SwapAvailability = "no", IsActive = true },
            new Employee { Id = EmpYoussefId, FacilityId = FacilityId, Code = "LG-005", DisplayName = "يوسف طارق السعيد", PrimaryLocationId = LocMainId, SwapAvailability = "yes", IsActive = true }
        );
        await db.SaveChangesAsync(ct);

        var validFrom = nowUtc.AddYears(-1);
        void Qual(Guid empId, params Guid[] locs)
        {
            foreach (var l in locs)
                db.EmployeeQualifications.Add(new EmployeeQualification { EmployeeId = empId, LocationId = l, ValidFrom = validFrom });
        }
        Qual(EmpAhmedId, LocMainId, LocOlympicId, LocFamilyId);
        Qual(EmpMohamedId, LocMainId, LocOlympicId, LocMickeyId);
        Qual(EmpKarimId, LocMainId, LocOlympicId);
        Qual(EmpZiadId, LocMainId, LocOlympicId);
        Qual(EmpYoussefId, LocMainId, LocOlympicId);

        var accounts = new[]
        {
            new Account { Id = AccAhmedId, FacilityId = FacilityId, EmployeeId = EmpAhmedId, PhoneE164 = PhoneAhmed, DisplayName = "أحمد محمود الشناوي", Role = "employee", IsActive = true },
            new Account { Id = AccMohamedId, FacilityId = FacilityId, EmployeeId = EmpMohamedId, PhoneE164 = PhoneMohamed, DisplayName = "محمد صلاح الدين علي", Role = "employee", IsActive = true },
            new Account { Id = AccSupervisorTamerId, FacilityId = FacilityId, EmployeeId = null, PhoneE164 = PhoneSupervisorTamer, DisplayName = "تامر سامي النجار", Role = "supervisor", IsActive = true },
            new Account { Id = AccSupervisorScopedId, FacilityId = FacilityId, EmployeeId = null, PhoneE164 = PhoneSupervisorScoped, DisplayName = "هشام فؤاد المنشاوي", Role = "supervisor", IsActive = true },
            new Account { Id = AccKarimId, FacilityId = FacilityId, EmployeeId = EmpKarimId, PhoneE164 = PhoneKarim, DisplayName = "كريم حسن عبد الرحمن", Role = "employee", IsActive = true },
            new Account { Id = AccYoussefId, FacilityId = FacilityId, EmployeeId = EmpYoussefId, PhoneE164 = PhoneYoussef, DisplayName = "يوسف طارق السعيد", Role = "employee", IsActive = true },
            new Account { Id = AccAdminId, FacilityId = FacilityId, EmployeeId = null, PhoneE164 = PhoneAdmin, DisplayName = "م. شريف عبد الله سالم", Role = "admin", IsActive = true },
        };
        db.Accounts.AddRange(accounts);
        await db.SaveChangesAsync(ct);

        foreach (var acc in accounts)
        {
            db.ViewerRevisions.Add(new ViewerRevision { AccountId = acc.Id, Revision = 1, UpdatedAt = nowUtc });
        }

        // Tamer & Admin have full 5-location scope; Hisham has ONLY Olympic scope (for out-of-scope test!)
        foreach (var l in locations)
        {
            db.AccountScopes.Add(new AccountScope { AccountId = AccSupervisorTamerId, LocationId = l.Id });
            db.AccountScopes.Add(new AccountScope { AccountId = AccAdminId, LocationId = l.Id });
        }
        db.AccountScopes.Add(new AccountScope { AccountId = AccSupervisorScopedId, LocationId = LocOlympicId });

        var periodStart = scenarioWorkDate.AddDays(-3);
        var periodEnd = scenarioWorkDate.AddDays(11);
        db.SchedulePeriods.Add(new SchedulePeriod
        {
            Id = PeriodId,
            FacilityId = FacilityId,
            Name = $"فترة التشغيل ({periodStart:yyyy-MM-dd} – {periodEnd:yyyy-MM-dd})",
            StartDate = periodStart,
            EndDate = periodEnd,
            Status = "published",
            Version = 1,
        });
        await db.SaveChangesAsync(ct);

        // Section 3 coverage windows on scenarioWorkDate (requiredCount = 1 for Main 09-15 and Olympic 15-21)
        var s9 = CoverageEngine.CairoLocalToUtc(scenarioWorkDate, new TimeOnly(9, 0));
        var s13 = CoverageEngine.CairoLocalToUtc(scenarioWorkDate, new TimeOnly(13, 0));
        var s15 = CoverageEngine.CairoLocalToUtc(scenarioWorkDate, new TimeOnly(15, 0));
        var s19 = CoverageEngine.CairoLocalToUtc(scenarioWorkDate, new TimeOnly(19, 0));
        var s21 = CoverageEngine.CairoLocalToUtc(scenarioWorkDate, new TimeOnly(21, 0));

        db.CoverageWindows.AddRange(
            new CoverageWindow { Id = Guid.NewGuid(), FacilityId = FacilityId, LocationId = LocMainId, PeriodId = PeriodId, WorkDate = scenarioWorkDate, StartAt = s9, EndAt = s15, RequiredCount = 1, IsOpen = true },
            new CoverageWindow { Id = Guid.NewGuid(), FacilityId = FacilityId, LocationId = LocOlympicId, PeriodId = PeriodId, WorkDate = scenarioWorkDate, StartAt = s15, EndAt = s21, RequiredCount = 1, IsOpen = true }
        );

        // Slot A (Main 09-15, Ahmed, version 4) & Slot B (Olympic 15-21, Mohamed, version 7)
        db.Assignments.AddRange(
            new Assignment { Id = SlotAId, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocMainId, TemplateId = tpl93.Id, WorkDate = scenarioWorkDate, StartAt = s9, EndAt = s15, IsCustom = false, Version = 4, Origin = "seed", LocationNameSnapshot = "الرئيسي" },
            new Assignment { Id = SlotBId, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocOlympicId, TemplateId = tpl39.Id, WorkDate = scenarioWorkDate, StartAt = s15, EndAt = s21, IsCustom = false, Version = 7, Origin = "seed", LocationNameSnapshot = "الأوليمبي" },
            // Karim has 09-15 AND 15-21 (for Rule 16: swapping 09-15 with Youssef's 13-19 creates overlap with 15-21!)
            new Assignment { Id = SlotKarim1Id, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocMainId, TemplateId = tpl93.Id, WorkDate = scenarioWorkDate, StartAt = s9, EndAt = s15, IsCustom = false, Version = 1, Origin = "seed", LocationNameSnapshot = "الرئيسي" },
            new Assignment { Id = SlotKarim2Id, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocMainId, TemplateId = tpl39.Id, WorkDate = scenarioWorkDate, StartAt = s15, EndAt = s21, IsCustom = false, Version = 1, Origin = "seed", LocationNameSnapshot = "الرئيسي" },
            // Ziad (unavailable for swaps) on Olympic 09-15
            new Assignment { Id = SlotZiadId, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocOlympicId, TemplateId = tpl93.Id, WorkDate = scenarioWorkDate, StartAt = s9, EndAt = s15, IsCustom = false, Version = 1, Origin = "seed", LocationNameSnapshot = "الأوليمبي" },
            // Youssef on Olympic 13-19 (for Rule 16 overlap test with Karim!)
            new Assignment { Id = SlotYoussefId, FacilityId = FacilityId, PeriodId = PeriodId, LocationId = LocOlympicId, TemplateId = tpl17.Id, WorkDate = scenarioWorkDate, StartAt = s13, EndAt = s19, IsCustom = false, Version = 1, Origin = "seed", LocationNameSnapshot = "الأوليمبي" }
        );
        await db.SaveChangesAsync(ct);

        db.EmployeeIntervals.AddRange(
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpAhmedId, Kind = "work", StartAt = s9, EndAt = s15, AssignmentId = SlotAId, Source = "seed" },
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpMohamedId, Kind = "work", StartAt = s15, EndAt = s21, AssignmentId = SlotBId, Source = "seed" },
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpKarimId, Kind = "work", StartAt = s9, EndAt = s15, AssignmentId = SlotKarim1Id, Source = "seed" },
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpKarimId, Kind = "work", StartAt = s15, EndAt = s21, AssignmentId = SlotKarim2Id, Source = "seed" },
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpZiadId, Kind = "work", StartAt = s9, EndAt = s15, AssignmentId = SlotZiadId, Source = "seed" },
            new EmployeeInterval { Id = Guid.NewGuid(), FacilityId = FacilityId, EmployeeId = EmpYoussefId, Kind = "work", StartAt = s13, EndAt = s19, AssignmentId = SlotYoussefId, Source = "seed" }
        );

        // Rest day for Ahmed on scenarioWorkDate + 1 (to demonstrate distinct rest state in /me/schedule)
        var (restStart, restEnd) = CoverageEngine.CairoDayBoundsUtc(scenarioWorkDate.AddDays(1));
        db.EmployeeIntervals.Add(new EmployeeInterval
        {
            Id = Guid.NewGuid(),
            FacilityId = FacilityId,
            EmployeeId = EmpAhmedId,
            Kind = "rest",
            StartAt = restStart,
            EndAt = restEnd,
            AssignmentId = null,
            Source = "seed",
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
