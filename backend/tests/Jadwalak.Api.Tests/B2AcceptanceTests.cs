using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jadwalak.Api.Tests;

[Collection("B1Postgres")]
public sealed class B2AcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static HttpRequestMessage PostWithKey(string url, object body, Guid? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return req;
    }

    private static HttpRequestMessage PatchJson(string url, object body) =>
        new(HttpMethod.Patch, url) { Content = JsonContent.Create(body) };

    private static HttpRequestMessage PutJson(string url, object body) =>
        new(HttpMethod.Put, url) { Content = JsonContent.Create(body) };

    private static async Task<(HttpClient Client, SessionDto Session)> CreateAndSignInAdminAsync(B1TestFactory factory, string phone = "+201099000001")
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            if (!await db.Accounts.AnyAsync(a => a.PhoneE164 == phone))
            {
                var adminId = Guid.NewGuid();
                db.Accounts.Add(new Account
                {
                    Id = adminId,
                    FacilityId = B1Seeder.FacilityId,
                    EmployeeId = null,
                    PhoneE164 = phone,
                    DisplayName = "المدير العام",
                    Role = "admin",
                    IsActive = true,
                });
                await db.SaveChangesAsync();
                db.ViewerRevisions.Add(new ViewerRevision
                {
                    AccountId = adminId,
                    Revision = 1,
                    UpdatedAt = factory.Clock.UtcNow,
                });
                await db.SaveChangesAsync();
            }
        }
        return await factory.SignInAsync(phone);
    }

    private static DateTimeOffset Cairo(int y, int m, int d, int h, int min = 0) =>
        CoverageEngine.CairoLocalToUtc(new DateOnly(y, m, d), new TimeOnly(h, min));

    // =========================================================================
    // Upgrade Migration (B1 -> B2) & Identity Optional employeeId JSON Check
    // =========================================================================
    [Fact]
    public async Task B2_00_UpgradeMigrationFromB1Data_And_IdentityOptionalEmployeeId()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        // Simulate upgrading an existing B1-only database (0001 + B1 rows -> 0002)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            await db.Database.ExecuteSqlRawAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
            await db.Database.ExecuteSqlRawAsync("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            await B1SchemaMigrator.ApplyMigration001OnlyAsync(db);

            // Insert a B1-era facility, location, and coverage window without B2 columns
            var facId = B1Seeder.FacilityId;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO facility(id, name, time_zone, lock_tick) VALUES ({facId}, 'نادي تجريبي', 'Africa/Cairo', 1);
                INSERT INTO location(id, facility_id, name, sort_order, is_active) VALUES ({B1Seeder.LocMainId}, {facId}, 'الرئيسي', 1, TRUE);
                INSERT INTO coverage_window(id, facility_id, location_id, start_at, end_at, required_count, is_open)
                VALUES ({Guid.NewGuid()}, {facId}, {B1Seeder.LocMainId}, {Cairo(2027, 1, 9, 9)}, {Cairo(2027, 1, 9, 15)}, 2, TRUE);
                """);

            // Now apply 0002 migration on top of existing B1 data
            await B1SchemaMigrator.ApplyMigration002Async(db);

            var migratedDate = await db.CoverageWindows.AsNoTracking().Select(w => w.WorkDate).SingleAsync();
            Assert.Equal(new DateOnly(2027, 1, 9), migratedDate);
        }

        // Now reset cleanly with full migrations + seed and test Identity JSON (linked vs unlinked admin)
        await factory.ResetAndSeedAsync();
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (admin, _) = await CreateAndSignInAdminAsync(factory);

        var ahmedJson = await (await ahmed.GetAsync("/v1/me")).Content.ReadAsStringAsync();
        var adminJson = await (await admin.GetAsync("/v1/me")).Content.ReadAsStringAsync();

        using var ahmedDoc = JsonDocument.Parse(ahmedJson);
        using var adminDoc = JsonDocument.Parse(adminJson);

        Assert.True(ahmedDoc.RootElement.TryGetProperty("employeeId", out _));
        Assert.False(adminDoc.RootElement.TryGetProperty("employeeId", out _));
    }

    // =========================================================================
    // Scenarios 01 & 02: Team Creation, Scope Isolation, Duplicate Code,
    // Last Admin Protection, Session Revocation, Forbidden Actions
    // =========================================================================
    [Fact]
    public async Task B2_01_02_TeamPermissions_Scope_DuplicateCode_And_ForbiddenActions()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (admin, adminSess) = await CreateAndSignInAdminAsync(factory);
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (tamer, _) = await factory.SignInAsync("+201012012425"); // Main + Olympic scope
        var (hesham, _) = await factory.SignInAsync("+201012012742"); // Olympic ONLY scope

        // 01: Admin creates new employee qualified ONLY in Main (not Olympic)
        var createRes = await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto(
            Code: "LG-901",
            DisplayName: "محمود سامي",
            PrimaryLocationId: B1Seeder.LocMainId,
            SwapAvailability: "yes",
            QualifiedLocationIds: [B1Seeder.LocMainId],
            PhoneE164: "+201099001111",
            Role: "employee"));
        Assert.Equal(HttpStatusCode.OK, createRes.StatusCode);

        // Duplicate code rejected (409)
        var dupCodeRes = await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto(
            Code: "LG-901",
            DisplayName: "اسم مختلف",
            PrimaryLocationId: B1Seeder.LocMainId));
        Assert.Equal(HttpStatusCode.Conflict, dupCodeRes.StatusCode);

        // Duplicate display name with DIFFERENT code allowed (200)
        var dupNameRes = await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto(
            Code: "LG-902",
            DisplayName: "محمود سامي",
            PrimaryLocationId: B1Seeder.LocMainId));
        Assert.Equal(HttpStatusCode.OK, dupNameRes.StatusCode);

        // Tamer (Main + Olympic) sees LG-901; Hesham (Olympic only) does NOT see LG-901!
        var tamerList = (await (await tamer.GetAsync("/v1/employees")).Content.ReadFromJsonAsync<EmployeesListDto>(JsonOpts))!;
        var heshamList = (await (await hesham.GetAsync("/v1/employees")).Content.ReadFromJsonAsync<EmployeesListDto>(JsonOpts))!;
        Assert.Contains(tamerList.Items, e => e.Code == "LG-901");
        Assert.DoesNotContain(heshamList.Items, e => e.Code == "LG-901");

        // Last active admin cannot be deactivated or demoted (422)
        // Ensure only 1 active admin exists before testing last-admin protection
        using (var sc = factory.Services.CreateScope())
        {
            var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var otherAdmins = await db.Accounts.Where(a => a.Role == "admin" && a.Id != adminSess.Identity.AccountId).ToListAsync();
            foreach (var oa in otherAdmins) oa.IsActive = false;
            await db.SaveChangesAsync();
        }
        var demoteRes = await admin.SendAsync(PatchJson($"/v1/accounts/{adminSess.Identity.AccountId}", new UpdateAccountDto(Role: "supervisor")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, demoteRes.StatusCode);

        // 02: Admin creates a draft period -> Employee cannot read it (403) and does not see it in /v1/periods
        var pRes = await admin.SendAsync(PostWithKey("/v1/periods", new CreatePeriodDto("فترة مسودة", "2027-02-01", "2027-02-15")));
        Assert.Equal(HttpStatusCode.OK, pRes.StatusCode);
        var draftPeriod = (await pRes.Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;

        var empPeriods = (await (await ahmed.GetAsync("/v1/periods")).Content.ReadFromJsonAsync<PeriodsListDto>(JsonOpts))!;
        Assert.DoesNotContain(empPeriods.Items, p => p.Id == draftPeriod.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await ahmed.GetAsync($"/v1/periods/{draftPeriod.Id}")).StatusCode);

        // Supervisor cannot create/change roles (403) or edit out-of-scope location (403)
        var supRoleAttempt = await tamer.SendAsync(PatchJson($"/v1/accounts/{adminSess.Identity.AccountId}", new UpdateAccountDto(Role: "employee")));
        Assert.Equal(HttpStatusCode.Forbidden, supRoleAttempt.StatusCode);

        var outOfScopeEdit = await hesham.SendAsync(PostWithKey($"/v1/periods/{draftPeriod.Id}/changes", new PeriodChangesRequestDto(
            ExpectedVersion: 1,
            PreviewOnly: false,
            Changes: [new PeriodChangeItemDto("upsertCoverageWindow", LocationId: B1Seeder.LocMainId, WorkDate: "2027-02-01", StartAt: Cairo(2027, 2, 1, 9), EndAt: Cairo(2027, 2, 1, 15), RequiredCount: 1, IsOpen: true)])));
        Assert.Equal(HttpStatusCode.Forbidden, outOfScopeEdit.StatusCode);

        // Revoking sessions immediately invalidates token
        var accounts = (await (await admin.GetAsync("/v1/accounts")).Content.ReadFromJsonAsync<AccountsListDto>(JsonOpts))!;
        var heshamAcc = accounts.Items.First(a => a.PhoneE164 == "+201012012742");
        var revRes = await admin.PostAsync($"/v1/accounts/{heshamAcc.Id}/revoke-sessions", null);
        Assert.Equal(HttpStatusCode.NoContent, revRes.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await hesham.GetAsync("/v1/me")).StatusCode);
    }

    // =========================================================================
    // Scenarios 03 & 04: Reference Scenario (Jan 5 -> Period Jan 9–23),
    // Olympic 09–10 60m Deficit Blocks Publish -> Preview Fix -> Save -> Publish
    // =========================================================================
    [Fact]
    public async Task B2_03_04_OlympicDeficitBlocksPublish_PreviewFixSavePublish()
    {
        await using var factory = new B1TestFactory();
        factory.Clock.UtcNow = Cairo(2027, 1, 5, 10);
        await factory.ResetAndSeedAsync();

        // Trim seeded B1 period to end on 2027-01-08 so reference period 2027-01-09..2027-01-23 is cleanly adjacent
        using (var sc = factory.Services.CreateScope())
        {
            var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var p = await db.SchedulePeriods.SingleAsync(x => x.Id == B1Seeder.PeriodId);
            p.EndDate = new DateOnly(2027, 1, 8);
            await db.SaveChangesAsync();
        }

        var (admin, _) = await CreateAndSignInAdminAsync(factory);
        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (hesham, _) = await factory.SignInAsync("+201012012742");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");

        // Create 15-day period: 2027-01-09 to 2027-01-23
        var pRes = await admin.SendAsync(PostWithKey("/v1/periods", new CreatePeriodDto("يناير 9–23", "2027-01-09", "2027-01-23")));
        pRes.EnsureSuccessStatusCode();
        var period = (await pRes.Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;

        // Configure coverage: Jan 9 Olympic open 09-15 required=2; all other active locations & days explicitly closed
        var allLocs = (await (await admin.GetAsync("/v1/locations")).Content.ReadFromJsonAsync<LocationsListDto>(JsonOpts))!.Items
            .Where(l => l.IsActive).Select(l => l.Id).ToList();
        // Give Tamer full facility scope so Tamer can publish the entire period
        var accounts = (await (await admin.GetAsync("/v1/accounts")).Content.ReadFromJsonAsync<AccountsListDto>(JsonOpts))!;
        var tamerAcc = accounts.Items.Single(a => a.PhoneE164 == "+201012012425");
        await admin.SendAsync(PatchJson($"/v1/accounts/{tamerAcc.Id}", new UpdateAccountDto(ScopeLocationIds: allLocs)));
        (tamer, _) = await factory.SignInAsync("+201012012425");

        var setupChanges = new List<PeriodChangeItemDto>();
        for (var d = new DateOnly(2027, 1, 9); d <= new DateOnly(2027, 1, 23); d = d.AddDays(1))
        {
            foreach (var locId in allLocs)
            {
                var isOlympicJan9 = d == new DateOnly(2027, 1, 9) && locId == B1Seeder.LocOlympicId;
                setupChanges.Add(new("upsertCoverageWindow",
                    LocationId: locId,
                    WorkDate: d.ToString("yyyy-MM-dd"),
                    StartAt: Cairo(d.Year, d.Month, d.Day, 9),
                    EndAt: Cairo(d.Year, d.Month, d.Day, 15),
                    RequiredCount: isOlympicJan9 ? 2 : 0,
                    IsOpen: isOlympicJan9));
            }
        }

        var winRes = await tamer.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", new PeriodChangesRequestDto(1, false, setupChanges)));
        winRes.EnsureSuccessStatusCode();
        var winResult = (await winRes.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        // Empty open window (09-15, req=2, 0 workers) computes FULL deficit = 2 * 360 = 720 person-minutes!
        Assert.Equal(720, winResult.CoverageAfter.TotalDeficitPersonMinutes);

        // Partial-scope supervisor (Hesham) cannot publish (403 INCOMPLETE_SCOPE)
        var partialPub = await hesham.SendAsync(PostWithKey($"/v1/periods/{period.Id}/publish", new PublishPeriodRequestDto(winResult.Version)));
        Assert.Equal(HttpStatusCode.Forbidden, partialPub.StatusCode);

        // Assign Ahmed 09-15 & Mohamed 10-15 on Olympic Jan 9 -> leaves 09:00-10:00 (60m deficit)
        var asgRes = await tamer.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", new PeriodChangesRequestDto(
            winResult.Version, false,
            [
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocOlympicId, EmployeeId: B1Seeder.EmpAhmedId, StartAt: Cairo(2027, 1, 9, 9), EndAt: Cairo(2027, 1, 9, 15)),
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocOlympicId, EmployeeId: B1Seeder.EmpMohamedId, StartAt: Cairo(2027, 1, 9, 10), EndAt: Cairo(2027, 1, 9, 15)),
            ])));
        asgRes.EnsureSuccessStatusCode();
        var asgResult = (await asgRes.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.Equal(60, asgResult.CoverageAfter.TotalDeficitPersonMinutes);
        Assert.False(asgResult.CanPublish);

        // 03: Publish MUST be rejected with 422 COVERAGE_DEFICIT mentioning 09:00-10:00 & 60
        var blockedPub = await tamer.SendAsync(PostWithKey($"/v1/periods/{period.Id}/publish", new PublishPeriodRequestDto(asgResult.Version)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedPub.StatusCode);
        var pubProblem = (await blockedPub.Content.ReadFromJsonAsync<ProblemDto>(JsonOpts))!;
        Assert.Equal("COVERAGE_DEFICIT", pubProblem.Code);
        Assert.Contains("60", pubProblem.MessageAr);
        Assert.Contains("09:00", pubProblem.MessageAr);

        // 04a: Preview adding Karim 09:00-10:00 -> ZERO DB mutation, version unchanged, 0 deficit
        var prevRes = await tamer.PostAsJsonAsync($"/v1/periods/{period.Id}/changes", new PeriodChangesRequestDto(
            asgResult.Version, PreviewOnly: true,
            Changes: [new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocOlympicId, EmployeeId: B1Seeder.EmpKarimId, StartAt: Cairo(2027, 1, 9, 9), EndAt: Cairo(2027, 1, 9, 10))]));
        prevRes.EnsureSuccessStatusCode();
        var preview = (await prevRes.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.False(preview.Applied);
        Assert.True(preview.CanApply);
        Assert.True(preview.CanPublish);
        Assert.Equal(0, preview.CoverageAfter.TotalDeficitPersonMinutes);
        Assert.Equal(asgResult.Version, preview.Version);

        // 04b: Apply fix & Publish
        var fixRes = await tamer.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", new PeriodChangesRequestDto(
            asgResult.Version, PreviewOnly: false,
            Changes: [new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocOlympicId, EmployeeId: B1Seeder.EmpKarimId, StartAt: Cairo(2027, 1, 9, 9), EndAt: Cairo(2027, 1, 9, 10))])));
        fixRes.EnsureSuccessStatusCode();
        var fixedResult = (await fixRes.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.Equal(0, fixedResult.CoverageAfter.TotalDeficitPersonMinutes);

        var revBefore = (await (await ahmed.GetAsync("/v1/me/revision")).Content.ReadFromJsonAsync<RevisionDto>(JsonOpts))!.Revision;

        var okPub = await tamer.SendAsync(PostWithKey($"/v1/periods/{period.Id}/publish", new PublishPeriodRequestDto(fixedResult.Version, AcknowledgeRestWarnings: true)));
        okPub.EnsureSuccessStatusCode();
        var published = (await okPub.Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;
        Assert.Equal("published", published.Status);

        // Ahmed's revision bumped, schedule visible, and exactly 1 period_published notification created
        var revAfter = (await (await ahmed.GetAsync("/v1/me/revision")).Content.ReadFromJsonAsync<RevisionDto>(JsonOpts))!.Revision;
        Assert.True(revAfter > revBefore);

        var ahmedSched = (await (await ahmed.GetAsync("/v1/me/schedule?from=2027-01-09&to=2027-01-09")).Content.ReadFromJsonAsync<ScheduleDto>(JsonOpts))!;
        Assert.Equal("working", ahmedSched.Days[0].State);
        Assert.Single(ahmedSched.Days[0].Slots);

        var alerts = (await (await ahmed.GetAsync("/v1/notifications")).Content.ReadFromJsonAsync<AlertsDto>(JsonOpts))!;
        Assert.Single(alerts.Items, a => a.Kind == "period_published" && a.PeriodId == period.Id);
    }

    // =========================================================================
    // Scenarios 05 & 06: Time/Overlap/Overnight/DST & Cross-Period Weekly Rest
    // =========================================================================
    [Fact]
    public async Task B2_05_06_TimeRules_Overnight_DST_And_CrossPeriodWeeklyRest()
    {
        await using var factory = new B1TestFactory();
        factory.Clock.UtcNow = Cairo(2027, 1, 5, 10);
        await factory.ResetAndSeedAsync();

        // Trim seeded B1 period to end on 2027-01-08 so 2027-01-09..2027-01-15 is non-overlapping
        using (var sc = factory.Services.CreateScope())
        {
            var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var p = await db.SchedulePeriods.SingleAsync(x => x.Id == B1Seeder.PeriodId);
            p.EndDate = new DateOnly(2027, 1, 8);
            await db.SaveChangesAsync();
        }

        var (admin, _) = await CreateAndSignInAdminAsync(factory);
        var (tamer, _) = await factory.SignInAsync("+201012012425");

        // DST invalid & ambiguous Cairo times rejected
        Assert.Throws<ApiProblemException>(() => CoverageEngine.CairoLocalToUtc(new DateOnly(2027, 4, 30), new TimeOnly(0, 30)));
        Assert.Throws<ApiProblemException>(() => CoverageEngine.CairoLocalToUtc(new DateOnly(2027, 10, 28), new TimeOnly(23, 30)));

        // Two adjacent periods splitting a Saturday-Friday week:
        // Period 1: Sat 2027-01-09 .. Tue 2027-01-12 (4 days)
        // Period 2: Wed 2027-01-13 .. Fri 2027-01-15 (3 days) -> together complete 7-day week!
        var p1 = (await (await admin.SendAsync(PostWithKey("/v1/periods", new CreatePeriodDto("أسبوع-أ", "2027-01-09", "2027-01-12")))).Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;

        // Incomplete week (only 4 days exist so far) -> status = incomplete_week (NOT no_rest!)
        var covIncomplete = (await (await tamer.GetAsync($"/v1/coverage?periodId={p1.Id}")).Content.ReadFromJsonAsync<CoverageReportDto>(JsonOpts))!;
        Assert.Contains(covIncomplete.Coverage.RestWarnings, w => w.EmployeeId == B1Seeder.EmpAhmedId && w.Status == "incomplete_week");
        Assert.DoesNotContain(covIncomplete.Coverage.RestWarnings, w => w.EmployeeId == B1Seeder.EmpAhmedId && w.Status == "no_rest");

        var p2 = (await (await admin.SendAsync(PostWithKey("/v1/periods", new CreatePeriodDto("أسبوع-ب", "2027-01-13", "2027-01-15")))).Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;

        // Now all 7 days exist -> 0 rest days gives no_rest warning
        var covNoRest = (await (await tamer.GetAsync($"/v1/coverage?periodId={p1.Id}")).Content.ReadFromJsonAsync<CoverageReportDto>(JsonOpts))!;
        Assert.Contains(covNoRest.Coverage.RestWarnings, w => w.EmployeeId == B1Seeder.EmpAhmedId && w.Status == "no_rest");

        // Add adjacent shifts (09-15 & 15-21) + overnight 18-00 on Jan 9 + rest on Jan 10 -> ALLOWED!
        var okChanges = await tamer.SendAsync(PostWithKey($"/v1/periods/{p1.Id}/changes", new PeriodChangesRequestDto(
            1, false,
            [
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocMainId, EmployeeId: B1Seeder.EmpMohamedId, StartAt: Cairo(2027, 1, 9, 9), EndAt: Cairo(2027, 1, 9, 15)),
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocMainId, EmployeeId: B1Seeder.EmpMohamedId, StartAt: Cairo(2027, 1, 9, 15), EndAt: Cairo(2027, 1, 9, 21)),
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocMainId, EmployeeId: B1Seeder.EmpAhmedId, StartAt: Cairo(2027, 1, 9, 18), EndAt: Cairo(2027, 1, 10, 0)),
                new PeriodChangeItemDto("addRest", EmployeeId: B1Seeder.EmpAhmedId, WorkDate: "2027-01-10"),
            ])));
        Assert.Equal(HttpStatusCode.OK, okChanges.StatusCode);
        var p1v2 = (await okChanges.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;

        // With 1 rest day in the cross-period week -> Ahmed has NO rest warning!
        Assert.DoesNotContain(p1v2.CoverageAfter.RestWarnings, w => w.EmployeeId == B1Seeder.EmpAhmedId);

        // Overnight 22-04 overlapping next-day rest (Jan 10) -> REJECTED (422)
        var badOvernight = await tamer.SendAsync(PostWithKey($"/v1/periods/{p1.Id}/changes", new PeriodChangesRequestDto(
            p1v2.Version, false,
            [
                new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocMainId, EmployeeId: B1Seeder.EmpAhmedId, StartAt: Cairo(2027, 1, 9, 22), EndAt: Cairo(2027, 1, 10, 4)),
            ])));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badOvernight.StatusCode);

        // Adding a 2nd rest day in Period 2 (Jan 14) -> triggers multiple_rest warning across periods!
        var secondRest = await tamer.SendAsync(PostWithKey($"/v1/periods/{p2.Id}/changes", new PeriodChangesRequestDto(
            1, false, [new PeriodChangeItemDto("addRest", EmployeeId: B1Seeder.EmpAhmedId, WorkDate: "2027-01-14")])));
        secondRest.EnsureSuccessStatusCode();
        var p2Res = (await secondRest.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.Contains(p2Res.CoverageAfter.RestWarnings, w => w.EmployeeId == B1Seeder.EmpAhmedId && w.Status == "multiple_rest");
    }

    // =========================================================================
    // Scenarios 07 & 08: Edit Published Requires Reason & Invalidates Only Affected Swap
    // =========================================================================
    [Fact]
    public async Task B2_07_08_EditPublishedRequiresReason_And_InvalidatesOnlyAffectedSwap()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (admin, _) = await CreateAndSignInAdminAsync(factory);
        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");

        // Create a free qualified employee so reassigning SlotA has zero overlap conflict
        var freeEmp = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto(
            "LG-FREE-07", "بديل حر", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId, B1Seeder.LocOlympicId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;

        // Open Swap 1: Ahmed (SlotA v4) <-> Mohamed (SlotB v7)
        var sw1Res = await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7)));
        sw1Res.EnsureSuccessStatusCode();
        var sw1 = (await sw1Res.Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;

        // 07a: Edit published period WITHOUT reason -> 422 REASON_REQUIRED
        var noReason = await tamer.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(
            ExpectedVersion: 1, PreviewOnly: false, Reason: null,
            Changes: [new PeriodChangeItemDto("updateAssignment", AssignmentId: B1Seeder.SlotAId, EmployeeId: freeEmp.Id)])));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);

        // 07b & 08: Edit SlotA WITH reason -> succeeds, keeps period published, invalidates Swap 1, releases holds!
        var withReason = await tamer.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(
            ExpectedVersion: 1, PreviewOnly: false, Reason: "تغطية تشغيلية طارئة",
            Changes: [new PeriodChangeItemDto("updateAssignment", AssignmentId: B1Seeder.SlotAId, EmployeeId: freeEmp.Id)])));
        withReason.EnsureSuccessStatusCode();
        var editRes = (await withReason.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.Contains(sw1.Id, editRes.AffectedSwapIds);

        // Verify Swap 1 is invalidated and its holds are released
        var sw1After = (await (await ahmed.GetAsync($"/v1/swaps/{sw1.Id}")).Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;
        Assert.Equal("invalidated", sw1After.Status);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
        Assert.Equal(0, await db.SwapHolds.CountAsync(h => h.SwapRequestId == sw1.Id));
        var period = await db.SchedulePeriods.AsNoTracking().SingleAsync(p => p.Id == B1Seeder.PeriodId);
        Assert.Equal("published", period.Status);
    }

    // =========================================================================
    // Scenarios 09, 10, 11: 20x Concurrency Race, Idempotency Replay & Batch Rollback
    // =========================================================================
    [Fact]
    public async Task B2_09_10_11_Concurrency20x_IdempotencyReplay_And_BatchRollback()
    {
        await using var factory = new B1TestFactory();
        factory.Clock.UtcNow = Cairo(2027, 1, 5, 10);
        await factory.ResetAndSeedAsync();

        var (admin, _) = await CreateAndSignInAdminAsync(factory);
        var (tamer1, _) = await factory.SignInAsync("+201012012425");
        var (tamer2, _) = await factory.SignInAsync("+201012012425");

        var period = (await (await admin.SendAsync(PostWithKey("/v1/periods", new CreatePeriodDto("سباق-20", "2027-03-01", "2027-03-25")))).Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;
        var expectedVer = period.Version;

        // 09: Repeat 20 times — two concurrent edits on SAME version with DIFFERENT keys -> 1 winner (200), 1 loser (409)
        for (var i = 0; i < 20; i++)
        {
            var day = new DateOnly(2027, 3, 1).AddDays(i);
            var req1 = new PeriodChangesRequestDto(expectedVer, false, [new PeriodChangeItemDto("upsertCoverageWindow", LocationId: B1Seeder.LocMainId, WorkDate: day.ToString("yyyy-MM-dd"), StartAt: Cairo(day.Year, day.Month, day.Day, 9), EndAt: Cairo(day.Year, day.Month, day.Day, 15), RequiredCount: 1, IsOpen: true)]);
            var req2 = new PeriodChangesRequestDto(expectedVer, false, [new PeriodChangeItemDto("upsertCoverageWindow", LocationId: B1Seeder.LocMainId, WorkDate: day.ToString("yyyy-MM-dd"), StartAt: Cairo(day.Year, day.Month, day.Day, 9), EndAt: Cairo(day.Year, day.Month, day.Day, 15), RequiredCount: 2, IsOpen: true)]);

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var t1 = Task.Run(async () => { await barrier.Task; return await tamer1.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", req1)); });
            var t2 = Task.Run(async () => { await barrier.Task; return await tamer2.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", req2)); });
            barrier.SetResult();
            var responses = await Task.WhenAll(t1, t2);

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            expectedVer += 1;
        }

        // Verify via 3rd independent read that version == 21
        var detail = (await (await admin.GetAsync($"/v1/periods/{period.Id}")).Content.ReadFromJsonAsync<PeriodDetailDto>(JsonOpts))!;
        Assert.Equal(expectedVer, detail.Period.Version);

        // 10: Idempotency replay with same key -> identical result; different payload -> 409 KEY_REUSED
        var idemKey = Guid.NewGuid();
        var idemBody = new PeriodChangesRequestDto(expectedVer, false, [new PeriodChangeItemDto("addRest", EmployeeId: B1Seeder.EmpAhmedId, WorkDate: "2027-03-22")]);
        var r1 = await tamer1.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", idemBody, idemKey));
        var r2 = await tamer1.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", idemBody, idemKey));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        var b1 = (await r1.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        var b2 = (await r2.Content.ReadFromJsonAsync<PeriodChangeResultDto>(JsonOpts))!;
        Assert.Equal(b1.Version, b2.Version);

        var diffBody = new PeriodChangesRequestDto(expectedVer, false, [new PeriodChangeItemDto("addRest", EmployeeId: B1Seeder.EmpMohamedId, WorkDate: "2027-03-23")]);
        var reused = await tamer1.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", diffBody, idemKey));
        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);

        // 11: Forced mid-transaction fault -> FULL rollback (version & assignments unchanged)
        expectedVer = b1.Version;
        factory.B2FaultInjector.ShouldThrow = true;
        var failRes = await tamer1.SendAsync(PostWithKey($"/v1/periods/{period.Id}/changes", new PeriodChangesRequestDto(
            expectedVer, false,
            [new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocMainId, EmployeeId: B1Seeder.EmpAhmedId, StartAt: Cairo(2027, 3, 24, 9), EndAt: Cairo(2027, 3, 24, 15))])));
        factory.B2FaultInjector.ShouldThrow = false;
        Assert.Equal(HttpStatusCode.InternalServerError, failRes.StatusCode);

        var afterFail = (await (await admin.GetAsync($"/v1/periods/{period.Id}")).Content.ReadFromJsonAsync<PeriodDetailDto>(JsonOpts))!;
        Assert.Equal(expectedVer, afterFail.Period.Version);
        Assert.Empty(afterFail.Assignments);
    }

    // =========================================================================
    // Scenario 12: Race between B1 Swap Approval & B2 Period Edit on Same Slot
    // =========================================================================
    [Fact]
    public async Task B2_12_Race_B1SwapApproval_Vs_B2PeriodEdit_ProducesOneConsistentOutcome()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (admin, _) = await CreateAndSignInAdminAsync(factory);
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (mohamed, _) = await factory.SignInAsync("+201012006085");
        var (tamerA, _) = await factory.SignInAsync("+201012012425");
        var (tamerB, _) = await factory.SignInAsync("+201012012425");

        var freeEmp = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto(
            "LG-FREE-12", "بديل سباق", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId, B1Seeder.LocOlympicId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;

        var sw = (await (await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7)))).Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;
        var accepted = (await (await mohamed.SendAsync(PostWithKey($"/v1/swaps/{sw.Id}/reply", new ReplyDto(1, "accept")))).Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var swapTask = Task.Run(async () =>
        {
            await barrier.Task;
            return await tamerA.SendAsync(PostWithKey($"/v1/swaps/{sw.Id}/decision", new DecisionDto(accepted.Version, "approve")));
        });
        var editTask = Task.Run(async () =>
        {
            await barrier.Task;
            return await tamerB.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(
                ExpectedVersion: 1, PreviewOnly: false, Reason: "تعديل متزامن",
                Changes: [new PeriodChangeItemDto("updateAssignment", AssignmentId: B1Seeder.SlotAId, ExpectedAssignmentVersion: 4, EmployeeId: freeEmp.Id)])));
        });
        barrier.SetResult();

        var res = await Task.WhenAll(swapTask, editTask);
        // Exactly ONE wins (200) and the other loses cleanly (409)!
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // Verify zero orphaned holds and exactly 1 active occupant on Slot A!
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
        Assert.Equal(0, await db.SwapHolds.CountAsync());
        Assert.Equal(1, await db.EmployeeIntervals.CountAsync(i => i.AssignmentId == B1Seeder.SlotAId && i.SupersededAt == null));
    }

    // =========================================================================
    // Scenarios 13, 14, 15: Qualification Impact, Period Lock & Restart Persistence
    // =========================================================================
    [Fact]
    public async Task B2_13_14_15_QualificationImpact_Lock_And_RestartPersistence()
    {
        Guid lockedPeriodId;
        await using (var factory = new B1TestFactory())
        {
            await factory.ResetAndSeedAsync();
            var (admin, _) = await CreateAndSignInAdminAsync(factory);

            // 13: Impact preview & block removing qualification / deactivating Ahmed while he has upcoming published SlotA
            var impactRes = await admin.PostAsJsonAsync($"/v1/employees/{B1Seeder.EmpAhmedId}/impact",
                new ImpactPreviewRequestDto(QualificationLocationId: B1Seeder.LocMainId, RemoveQualification: true));
            impactRes.EnsureSuccessStatusCode();
            var impact = (await impactRes.Content.ReadFromJsonAsync<ImpactPreviewDto>(JsonOpts))!;
            Assert.True(impact.BlocksChange);
            Assert.Contains(impact.ImpactedAssignments, a => a.AssignmentId == B1Seeder.SlotAId);

            var blockQual = await admin.SendAsync(PutJson($"/v1/employees/{B1Seeder.EmpAhmedId}/qualifications",
                new UpsertQualificationDto(B1Seeder.LocMainId, factory.Clock.UtcNow.AddDays(-10), Remove: true)));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, blockQual.StatusCode);

            var blockDeact = await admin.SendAsync(PatchJson($"/v1/employees/{B1Seeder.EmpAhmedId}",
                new UpdateEmployeeDto(IsActive: false)));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, blockDeact.StatusCode);

            // 14a: Early lock rejected (422 PERIOD_NOT_ENDED)
            var earlyLock = await admin.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/lock", new LockPeriodRequestDto(1)));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, earlyLock.StatusCode);

            // 14b: Advance clock past period end (2027-01-12 00:00 Cairo) -> re-sign-in (token expired after 12h) -> lock succeeds!
            factory.Clock.UtcNow = Cairo(2027, 1, 13, 10);
            var (adminAfterClock, _) = await factory.SignInAsync("+201099000001");
            var okLock = await adminAfterClock.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/lock", new LockPeriodRequestDto(1)));
            okLock.EnsureSuccessStatusCode();
            var locked = (await okLock.Content.ReadFromJsonAsync<PeriodSummaryDto>(JsonOpts))!;
            Assert.Equal("locked", locked.Status);
            lockedPeriodId = locked.Id;

            // Direct edit on locked period rejected (409 PERIOD_LOCKED)
            var directEdit = await adminAfterClock.SendAsync(PostWithKey($"/v1/periods/{lockedPeriodId}/changes", new PeriodChangesRequestDto(
                locked.Version, false, [new PeriodChangeItemDto("addRest", EmployeeId: B1Seeder.EmpAhmedId, WorkDate: "2026-12-31")], Reason: "محاولة")));
            Assert.Equal(HttpStatusCode.Conflict, directEdit.StatusCode);

            // Rename location after locking -> historical assignment snapshot name stays "الرئيسي"!
            var renameLoc = await adminAfterClock.SendAsync(PatchJson($"/v1/locations/{B1Seeder.LocMainId}", new UpdateLocationDto(Name: "المسبح الرئيسي الجديد")));
            renameLoc.EnsureSuccessStatusCode();
        }

        // 15: Full API restart (new factory, NO re-seed!) -> archive & historical snapshot preserved
        await using (var restarted = new B1TestFactory())
        {
            restarted.Clock.UtcNow = Cairo(2027, 1, 13, 12);
            var (admin2, _) = await restarted.SignInAsync("+201099000001");
            var archive = (await (await admin2.GetAsync($"/v1/periods/{lockedPeriodId}")).Content.ReadFromJsonAsync<PeriodDetailDto>(JsonOpts))!;
            Assert.Equal("locked", archive.Period.Status);
            var slotA = archive.Assignments.Single(a => a.AssignmentId == B1Seeder.SlotAId);
            Assert.Equal("الرئيسي", slotA.LocationName);
        }
    }
}
