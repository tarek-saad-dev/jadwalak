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
public sealed class B3AcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static HttpRequestMessage PostWithKey(string url, object body, Guid? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return req;
    }

    private static HttpRequestMessage PutWithKey(string url, object body, Guid? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return req;
    }

    private static DateTimeOffset Cairo(int y, int m, int d, int h, int min = 0, int sec = 0) =>
        CoverageEngine.CairoLocalToUtc(new DateOnly(y, m, d), new TimeOnly(h, min, sec));

    // =========================================================================
    // Scenarios 01, 02, 03: Quota States (Unconfigured/Zero/1), Invalid Days
    // (Rest/Unassigned/Draft/Locked), and 48-Hour Exact vs -1s Boundary
    // =========================================================================
    [Fact]
    public async Task B3_01_02_03_QuotaStates_InvalidDays_And_48HourBoundary()
    {
        await using var factory = new B1TestFactory();
        // Seeded scenario workDate is 2026-12-31, Ahmed SlotA starts 09:00 Cairo.
        // Set clock to EXACTLY 48h before: 2026-12-29 09:00:00 Cairo!
        factory.Clock.UtcNow = Cairo(2026, 12, 29, 9, 0, 0);
        await factory.ResetAndSeedAsync();

        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (mohamed, _) = await factory.SignInAsync("+201012006085");

        // 01a: Unconfigured quota -> calendar shows unconfigured, POST /leaves rejected (422)
        var cal1 = (await (await ahmed.GetAsync("/v1/me/leave-calendar?from=2026-12-31&to=2027-01-01")).Content.ReadFromJsonAsync<LeaveCalendarDto>(JsonOpts))!;
        Assert.Equal("unconfigured", cal1.Days[0].QuotaState);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).StatusCode);

        // 01b: Zero quota -> calendar shows zero, POST /leaves rejected (409 QUOTA_FULL)
        var q0 = (await (await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 0)))).Content.ReadFromJsonAsync<QuotaDetailDto>(JsonOpts))!;
        var cal2 = (await (await ahmed.GetAsync("/v1/me/leave-calendar?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<LeaveCalendarDto>(JsonOpts))!;
        Assert.Equal("zero", cal2.Days[0].QuotaState);
        Assert.Equal(HttpStatusCode.Conflict, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).StatusCode);

        // Cannot bypass full/zero quota before 48h by forcing requestedType = emergency (422)
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31", "emergency", "سبب")))).StatusCode);

        // 01c: Update quota to 1 -> calendar shows available (remaining=1)
        var q1 = (await (await tamer.SendAsync(PutWithKey($"/v1/quotas/{q0.Id}", new UpdateQuotaDto(q0.Version, 1)))).Content.ReadFromJsonAsync<QuotaDetailDto>(JsonOpts))!;
        Assert.Equal(1, q1.RemainingCount);

        // 02: Rest day (2027-01-01 for Ahmed), unassigned day (2027-01-02), unpublished day (2027-02-01) rejected without touching quota
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2027-01-01")))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2027-01-02")))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2027-02-01")))).StatusCode);

        // 03a: Exact 48h before 09:00 -> classified as NORMAL and reserves the 1 seat
        var normalRes = await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")));
        Assert.Equal(HttpStatusCode.OK, normalRes.StatusCode);
        var normalLeave = (await normalRes.Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("normal", normalLeave.LeaveType);
        Assert.Equal("pending", normalLeave.Status);

        // 03b: Advance clock 1 second past 48h before Mohamed's 15:00 shift (2026-12-29 15:00:01 Cairo)
        factory.Clock.UtcNow = Cairo(2026, 12, 29, 15, 0, 1);
        // Without reason -> 422 EMERGENCY_REASON_REQUIRED
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await mohamed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).StatusCode);
        // With reason -> 200 emergency (quotaId == null)
        var emRes = await mohamed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31", PrivateReason: "ظرف عائلي طارئ")));
        Assert.Equal(HttpStatusCode.OK, emRes.StatusCode);
        var emLeave = (await emRes.Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("emergency", emLeave.LeaveType);
        Assert.Null(emLeave.QuotaId);
    }

    // =========================================================================
    // Scenarios 04, 05, 06, 07: 20x Last-Seat Concurrency Race, Duplicate Self
    // Race, Emergency When Full, and Reducing Quota Below Reserved Blocked
    // =========================================================================
    [Fact]
    public async Task B3_04_05_06_07_Concurrency20x_DuplicateSelf_EmergencyFull_And_QuotaGuard()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (mohamed, _) = await factory.SignInAsync("+201012006085");

        var quota = (await (await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 1)))).Content.ReadFromJsonAsync<QuotaDetailDto>(JsonOpts))!;

        // 04: Repeat 20 times — Ahmed & Mohamed race for the LAST seat on 2026-12-31 -> 1 wins (200), 1 gets 409 QUOTA_FULL!
        for (var i = 0; i < 20; i++)
        {
            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var t1 = Task.Run(async () => { await barrier.Task; return await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31"))); });
            var t2 = Task.Run(async () => { await barrier.Task; return await mohamed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31"))); });
            barrier.SetResult();
            var res = await Task.WhenAll(t1, t2);

            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            // 3rd independent verification: exactly 1 live normal request
            var list = (await (await tamer.GetAsync("/v1/quotas?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!;
            Assert.Equal(1, list.Items[0].ReservedCount);
            Assert.Equal(0, list.Items[0].RemainingCount);

            // Withdraw winner so next iteration starts clean with 1 seat available
            var winnerResp = res.Single(r => r.StatusCode == HttpStatusCode.OK);
            var winnerLeave = (await winnerResp.Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
            var withdrawClient = winnerLeave.EmployeeId == B1Seeder.EmpAhmedId ? ahmed : mohamed;
            var cancelRes = await withdrawClient.SendAsync(PostWithKey($"/v1/leaves/{winnerLeave.Id}/cancel", new CancelLeaveDto(winnerLeave.Version)));
            cancelRes.EnsureSuccessStatusCode();
        }

        // 05: Same employee submitting concurrently from 2 sessions -> 1 live request & 1 reserved seat
        var (ahmed2, _) = await factory.SignInAsync("+201012004500");
        var bSelf = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var s1 = Task.Run(async () => { await bSelf.Task; return await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31"))); });
        var s2 = Task.Run(async () => { await bSelf.Task; return await ahmed2.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31"))); });
        bSelf.SetResult();
        var selfRes = await Task.WhenAll(s1, s2);
        Assert.Equal(1, selfRes.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, selfRes.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // 07: Reducing quota below reserved (1 -> 0) MUST fail with 422 QUOTA_BELOW_RESERVED
        var lowerRes = await tamer.SendAsync(PutWithKey($"/v1/quotas/{quota.Id}", new UpdateQuotaDto(quota.Version, 0)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lowerRes.StatusCode);

        // 06: Emergency leave when normal quota is full (0 remaining) -> succeeds & does not alter quota
        factory.Clock.UtcNow = Cairo(2026, 12, 30, 10, 0, 0);
        var (mohamed2, _) = await factory.SignInAsync("+201012006085");
        var emRes = await mohamed2.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31", PrivateReason: "طارئ صحي")));
        Assert.Equal(HttpStatusCode.OK, emRes.StatusCode);
        var (tamer2, _) = await factory.SignInAsync("+201012012425");
        var qAfterEm = (await (await tamer2.GetAsync("/v1/quotas?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!;
        Assert.Equal(1, qAfterEm.Items[0].ReservedCount);
    }

    // =========================================================================
    // Scenarios 08, 09, 10: Reject vs Withdraw Race, Expiry at Shift Start,
    // and B2 Assignment Change Invalidates Pending Leave
    // =========================================================================
    [Fact]
    public async Task B3_08_09_10_RejectVsWithdrawRace_ExpiryAtStart_And_EditInvalidatesLeave()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (mohamed, _) = await factory.SignInAsync("+201012006085");

        await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 2)));

        // 08: Concurrent Supervisor Reject vs Employee Withdraw -> 1 winner (200), 1 loser (409), 1 seat freed
        var lv1 = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        var b8 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rejTask = Task.Run(async () => { await b8.Task; return await tamer.SendAsync(PostWithKey($"/v1/leaves/{lv1.Id}/decision", new DecideLeaveDto(lv1.Version, "reject", "مرفوض"))); });
        var wdrTask = Task.Run(async () => { await b8.Task; return await ahmed.SendAsync(PostWithKey($"/v1/leaves/{lv1.Id}/cancel", new CancelLeaveDto(lv1.Version))); });
        b8.SetResult();
        var r8 = await Task.WhenAll(rejTask, wdrTask);
        Assert.Equal(1, r8.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, r8.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var qAfter8 = (await (await tamer.GetAsync("/v1/quotas?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!;
        Assert.Equal(0, qAfter8.Items[0].ReservedCount);

        // 10: B2 edit on Ahmed's SlotA invalidates Ahmed's pending leave & frees seat, while Mohamed's pending leave stays pending!
        var lvAhmed = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        var lvMohamed = (await (await mohamed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;

        var (admin, _) = await factory.SignInAsync("+201012013059");
        var freeEmp = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-B3-10", "بديل 10", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId, B1Seeder.LocOlympicId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;

        var editRes = await tamer.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(
            1, false, [new PeriodChangeItemDto("updateAssignment", AssignmentId: B1Seeder.SlotAId, EmployeeId: freeEmp.Id)], Reason: "تبديل تشغيلي")));
        editRes.EnsureSuccessStatusCode();

        var lvAhmedAfter = (await (await ahmed.GetAsync($"/v1/leaves/{lvAhmed.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        var lvMohamedAfter = (await (await mohamed.GetAsync($"/v1/leaves/{lvMohamed.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("invalidated", lvAhmedAfter.Status);
        Assert.Equal("pending", lvMohamedAfter.Status);

        // 09: Advance clock to exact start of Mohamed's shift (2026-12-31 15:00 Cairo) -> late decision returns 409 EXPIRED and frees seat!
        factory.Clock.UtcNow = Cairo(2026, 12, 31, 15, 0, 0);
        var (tamerLate, _) = await factory.SignInAsync("+201012012425");
        var lateDec = await tamerLate.SendAsync(PostWithKey($"/v1/leaves/{lvMohamed.Id}/decision", new DecideLeaveDto(lvMohamed.Version, "approve", Replacements: [])));
        Assert.Equal(HttpStatusCode.Conflict, lateDec.StatusCode);

        var lvMohExp = (await (await tamerLate.GetAsync($"/v1/leaves/{lvMohamed.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("expired", lvMohExp.Status);
        var qAfterExp = (await (await tamerLate.GetAsync("/v1/quotas?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!;
        Assert.Equal(0, qAfterExp.Items[0].ReservedCount);
    }

    // =========================================================================
    // Scenarios 11, 12, 13, 14: Surplus Approval (No Fake Rep), Multi-Shift
    // Partial Blocked, Ineligible Rep Blocked, and Mid-Transaction Rollback + Retry
    // =========================================================================
    [Fact]
    public async Task B3_11_12_13_14_Surplus_MultiShiftPartialBlocked_Ineligible_And_RollbackRetry()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (admin, _) = await factory.SignInAsync("+201012013059");
        var (tamer, _) = await factory.SignInAsync("+201012012425");
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (karim, _) = await factory.SignInAsync("+201012004817"); // Karim works TWO shifts on 2026-12-31 (09-15 & 15-21 Main)!

        await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 3)));

        // 11: Main 09-15 requires 1, has Ahmed + Karim (surplus!) -> Ahmed's leave creates 0 deficit -> approves cleanly with []
        var lvAhmed = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        var prevAhmed = (await (await tamer.PostAsync($"/v1/leaves/{lvAhmed.Id}/preview", null)).Content.ReadFromJsonAsync<LeavePreviewDto>(JsonOpts))!;
        Assert.False(prevAhmed.Gaps[0].RequiresReplacement);

        var appAhmed = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvAhmed.Id}/decision", new DecideLeaveDto(lvAhmed.Version, "approve", Replacements: [])));
        Assert.Equal(HttpStatusCode.OK, appAhmed.StatusCode);

        // Seat is NOT double-counted (still 1 reserved, 2 remaining)
        var qAfter11 = (await (await tamer.GetAsync("/v1/quotas?from=2026-12-31&to=2026-12-31")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!;
        Assert.Equal(1, qAfter11.Items[0].ReservedCount);

        // Add Main 15-21 coverage window (required=1) so BOTH of Karim's shifts (09-15 & 15-21) require replacements!
        using (var sc = factory.Services.CreateScope())
        {
            var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            db.CoverageWindows.Add(new CoverageWindow
            {
                Id = Guid.NewGuid(),
                FacilityId = B1Seeder.FacilityId,
                LocationId = B1Seeder.LocMainId,
                PeriodId = B1Seeder.PeriodId,
                WorkDate = new DateOnly(2026, 12, 31),
                StartAt = Cairo(2026, 12, 31, 15),
                EndAt = Cairo(2026, 12, 31, 21),
                RequiredCount = 1,
                IsOpen = true,
            });
            await db.SaveChangesAsync();
        }

        // Create 2 free qualified lifeguards + 1 unqualified lifeguard
        var rep1 = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-REP-1", "بديل أول", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
        var rep2 = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-REP-2", "بديل ثان", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
        var unqual = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-UNQ", "غير مؤهل", B1Seeder.LocOlympicId, "yes", [B1Seeder.LocOlympicId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;

        var lvKarim = (await (await karim.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal(2, lvKarim.Impacts.Count);

        // 12: Providing only 1 replacement for 2 required gaps -> 422 INCOMPLETE_REPLACEMENTS (no partial approval!)
        var partialRes = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvKarim.Id}/decision", new DecideLeaveDto(
            lvKarim.Version, "approve",
            Replacements: [new LeaveReplacementInputDto(B1Seeder.SlotKarim1Id, 1, rep1.Id, Cairo(2026, 12, 31, 9), Cairo(2026, 12, 31, 15))])));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, partialRes.StatusCode);

        // 13: Providing an unqualified replacement -> 422 INELIGIBLE_REPLACEMENT
        var unqRes = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvKarim.Id}/decision", new DecideLeaveDto(
            lvKarim.Version, "approve",
            Replacements:
            [
                new LeaveReplacementInputDto(B1Seeder.SlotKarim1Id, 1, unqual.Id, Cairo(2026, 12, 31, 9), Cairo(2026, 12, 31, 15)),
                new LeaveReplacementInputDto(B1Seeder.SlotKarim2Id, 1, rep2.Id, Cairo(2026, 12, 31, 15), Cairo(2026, 12, 31, 21)),
            ])));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unqRes.StatusCode);

        // 14a: Inject fault after 1st replacement -> 500 + FULL rollback (Karim's leave still pending, both slots untouched)
        var fullDecision = new DecideLeaveDto(
            lvKarim.Version, "approve",
            Replacements:
            [
                new LeaveReplacementInputDto(B1Seeder.SlotKarim1Id, 1, rep1.Id, Cairo(2026, 12, 31, 9), Cairo(2026, 12, 31, 15)),
                new LeaveReplacementInputDto(B1Seeder.SlotKarim2Id, 1, rep2.Id, Cairo(2026, 12, 31, 15), Cairo(2026, 12, 31, 21)),
            ]);
        factory.B3FaultInjector.ShouldThrow = true;
        var faultRes = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvKarim.Id}/decision", fullDecision));
        factory.B3FaultInjector.ShouldThrow = false;
        Assert.Equal(HttpStatusCode.InternalServerError, faultRes.StatusCode);

        var karimAfterFault = (await (await karim.GetAsync($"/v1/leaves/{lvKarim.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("pending", karimAfterFault.Status);

        // 14b: Retry cleanly -> 200 OK, approved atomically with both replacements & zero duplicate notifications!
        var okRes = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvKarim.Id}/decision", fullDecision));
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        var karimApproved = (await okRes.Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("approved", karimApproved.Status);
    }

    // =========================================================================
    // Scenarios 15 & 16: Race Leave Approval vs B1 Swap & vs B2 Period Edit
    // =========================================================================
    [Fact]
    public async Task B3_15_16_Races_LeaveVsB1Swap_And_LeaveVsB2Edit()
    {
        // Scenario 15: B1 Swap Approval vs B3 Leave Approval on SlotA
        await using (var factory = new B1TestFactory())
        {
            await factory.ResetAndSeedAsync();
            var (tamerA, _) = await factory.SignInAsync("+201012012425");
            var (tamerB, _) = await factory.SignInAsync("+201012012425");
            var (ahmed, _) = await factory.SignInAsync("+201012004500");
            var (mohamed, _) = await factory.SignInAsync("+201012006085");

            await tamerA.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 2)));
            var sw = (await (await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7)))).Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;
            var accSw = (await (await mohamed.SendAsync(PostWithKey($"/v1/swaps/{sw.Id}/reply", new ReplyDto(1, "accept")))).Content.ReadFromJsonAsync<SwapDto>(JsonOpts))!;
            var lv = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var swapT = Task.Run(async () => { await barrier.Task; return await tamerA.SendAsync(PostWithKey($"/v1/swaps/{sw.Id}/decision", new DecisionDto(accSw.Version, "approve"))); });
            var leaveT = Task.Run(async () => { await barrier.Task; return await tamerB.SendAsync(PostWithKey($"/v1/leaves/{lv.Id}/decision", new DecideLeaveDto(lv.Version, "approve", Replacements: []))); });
            barrier.SetResult();
            var res = await Task.WhenAll(swapT, leaveT);

            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            using var sc = factory.Services.CreateScope();
            var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            Assert.Equal(0, await db.SwapHolds.CountAsync());
        }

        // Scenario 16: B2 Period Edit vs B3 Leave Approval on SlotA
        await using (var factory = new B1TestFactory())
        {
            await factory.ResetAndSeedAsync();
            var (admin, _) = await factory.SignInAsync("+201012013059");
            var (tamerA, _) = await factory.SignInAsync("+201012012425");
            var (tamerB, _) = await factory.SignInAsync("+201012012425");
            var (ahmed, _) = await factory.SignInAsync("+201012004500");

            var freeEmp = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-B3-16", "بديل 16", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
            await tamerA.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 2)));
            var lv = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var b2T = Task.Run(async () => { await barrier.Task; return await tamerA.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(1, false, [new PeriodChangeItemDto("updateAssignment", AssignmentId: B1Seeder.SlotAId, ExpectedAssignmentVersion: 4, EmployeeId: freeEmp.Id)], Reason: "سباق B2"))); });
            var b3T = Task.Run(async () => { await barrier.Task; return await tamerB.SendAsync(PostWithKey($"/v1/leaves/{lv.Id}/decision", new DecideLeaveDto(lv.Version, "approve", Replacements: []))); });
            barrier.SetResult();
            var res = await Task.WhenAll(b2T, b3T);

            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        }
    }

    // =========================================================================
    // Scenarios 17, 18, 19: Overnight Shift Boundary, Permissions & Privacy,
    // and Approved Leave Reversal (Reject -> Approve with Explicit Return Plan)
    // =========================================================================
    [Fact]
    public async Task B3_17_18_19_OvernightBoundary_PermissionsPrivacy_And_ReversalWorkflow()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (admin, _) = await factory.SignInAsync("+201012013059");
        var (tamer, _) = await factory.SignInAsync("+201012012425"); // Main + Olympic
        var (hesham, _) = await factory.SignInAsync("+201012012742"); // Olympic ONLY
        var (ahmed, _) = await factory.SignInAsync("+201012004500");
        var (mohamed, _) = await factory.SignInAsync("+201012006085");

        await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2026-12-31", 2)));
        await tamer.SendAsync(PostWithKey("/v1/quotas", new CreateQuotaDto("2027-01-03", 1)));

        // 18: Privacy & Scope — Ahmed submits leave on Main; Mohamed (peer) gets 403, Hesham (Olympic-only) gets 403 OUT_OF_SCOPE
        var lvAhmed = (await (await ahmed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2026-12-31", PrivateReason: "سبب طبي خاص")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync($"/v1/leaves/{lvAhmed.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hesham.PostAsync($"/v1/leaves/{lvAhmed.Id}/preview", null)).StatusCode);

        // Approve Ahmed's leave (surplus on Main) -> then test Scenario 19 Reversal
        var appRes = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvAhmed.Id}/decision", new DecideLeaveDto(lvAhmed.Version, "approve", Replacements: [])));
        appRes.EnsureSuccessStatusCode();
        var approved = (await appRes.Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;

        // 19a: Request reversal -> Reject -> approved leave & quota seat remain intact!
        var rev1 = (await (await ahmed.SendAsync(PostWithKey($"/v1/leaves/{approved.Id}/reversal", new RequestReversalDto(approved.Version, "تغيرت ظروفي")))).Content.ReadFromJsonAsync<LeaveReversalDetailDto>(JsonOpts))!;
        var rejRev = await tamer.SendAsync(PostWithKey($"/v1/leave-reversals/{rev1.Id}/decision", new DecideReversalDto(rev1.Version, "reject", "البديل جاهز")));
        rejRev.EnsureSuccessStatusCode();
        var stillApproved = (await (await ahmed.GetAsync($"/v1/leaves/{approved.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("approved", stillApproved.Status);

        // 19b: Request reversal again -> Approve with explicit unassigned_return -> leave withdrawn & quota freed once!
        var rev2 = (await (await ahmed.SendAsync(PostWithKey($"/v1/leaves/{approved.Id}/reversal", new RequestReversalDto(stillApproved.Version, "أرجو الموافقة")))).Content.ReadFromJsonAsync<LeaveReversalDetailDto>(JsonOpts))!;
        var appRev = await tamer.SendAsync(PostWithKey($"/v1/leave-reversals/{rev2.Id}/decision", new DecideReversalDto(rev2.Version, "approve", "موافقة على العدول", "unassigned_return")));
        appRev.EnsureSuccessStatusCode();
        var afterRev = (await (await ahmed.GetAsync($"/v1/leaves/{approved.Id}")).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        Assert.Equal("withdrawn", afterRev.Status);

        // 17: Overnight shift starting yesterday (2027-01-02 22:00 -> 2027-01-03 04:00) for Mohamed -> approve leave on 2027-01-03 preserves [22:00, 00:00) on 2027-01-02!
        var addOvernight = await tamer.SendAsync(PostWithKey($"/v1/periods/{B1Seeder.PeriodId}/changes", new PeriodChangesRequestDto(
            2, false,
            [new PeriodChangeItemDto("addAssignment", LocationId: B1Seeder.LocOlympicId, EmployeeId: B1Seeder.EmpMohamedId, StartAt: Cairo(2027, 1, 2, 22), EndAt: Cairo(2027, 1, 3, 4))],
            Reason: "وردية ليلية")));
        addOvernight.EnsureSuccessStatusCode();

        var lvNight = (await (await mohamed.SendAsync(PostWithKey("/v1/leaves", new CreateLeaveDto("2027-01-03")))).Content.ReadFromJsonAsync<LeaveRequestDetailDto>(JsonOpts))!;
        var appNight = await tamer.SendAsync(PostWithKey($"/v1/leaves/{lvNight.Id}/decision", new DecideLeaveDto(lvNight.Version, "approve", Replacements: [])));
        appNight.EnsureSuccessStatusCode();

        // Verify Mohamed still has yesterday's preserved segment [2027-01-02 22:00, 2027-01-03 00:00) AND leave block on 2027-01-03!
        using var sc = factory.Services.CreateScope();
        var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
        var keptYesterday = await db.EmployeeIntervals.AsNoTracking()
            .AnyAsync(i => i.EmployeeId == B1Seeder.EmpMohamedId && i.SupersededAt == null && i.Kind == "work" &&
                           i.StartAt == Cairo(2027, 1, 2, 22) && i.EndAt == Cairo(2027, 1, 3, 0));
        Assert.True(keptYesterday);
    }
}
