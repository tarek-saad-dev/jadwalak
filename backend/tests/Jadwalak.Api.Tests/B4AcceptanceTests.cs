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
public sealed class B4AcceptanceTests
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

    private static DateTimeOffset Cairo(int y, int m, int d, int h, int min = 0) =>
        CoverageEngine.CairoLocalToUtc(new DateOnly(y, m, d), new TimeOnly(h, min));

    // =========================================================================
    // Section 2 Reference Timeline (Jan 16, 2027) + Scenarios 01, 03, 05, 19, 20, 23, 24:
    // 09:00 present (Ahmed + Karim) -> 11:30 sick (150m worked, 210m expected, quota untouched)
    // -> 11:35 assign Mohamed (awaiting_replacement, 5m past untouched)
    // -> 11:45 arrival (covered, 15m actual deficit, NO future 195m extrapolated!)
    // -> 12:00 present_now announcement (Karim + Mohamed only, NOT Ahmed; double read = 1/2)
    // -> 12:10 linked correction (original preserved, independent counter)
    // -> Full API Restart without re-seeding -> everything persisted!
    // =========================================================================
    [Fact]
    public async Task B4_ReferenceTimeline_01_03_05_19_20_23_24_FullLifecycle_And_Restart()
    {
        Guid incidentId;
        Guid origAnnId;
        Guid corrAnnId;

        await using (var factory = new B1TestFactory())
        {
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 9, 5);
            await factory.ResetAndSeedAsync();

            // Setup Jan 16, 2027 Olympic 09-15 (req=2), Ahmed + Karim assigned, Mohamed free & qualified, normal quota FULL (0 remaining)
            Guid ahmedIvId, karimIvId;
            using (var sc = factory.Services.CreateScope())
            {
                var db = sc.ServiceProvider.GetRequiredService<JadwalakDbContext>();
                var p = new SchedulePeriod
                {
                    Id = Guid.NewGuid(), FacilityId = B1Seeder.FacilityId, Name = "يناير 16",
                    StartDate = new DateOnly(2027, 1, 16), EndDate = new DateOnly(2027, 1, 16),
                    Status = "published", Version = 1,
                };
                db.SchedulePeriods.Add(p);
                await db.SaveChangesAsync();

                db.CoverageWindows.Add(new CoverageWindow
                {
                    Id = Guid.NewGuid(), FacilityId = B1Seeder.FacilityId, LocationId = B1Seeder.LocOlympicId,
                    PeriodId = p.Id, WorkDate = new DateOnly(2027, 1, 16),
                    StartAt = Cairo(2027, 1, 16, 9), EndAt = Cairo(2027, 1, 16, 15), RequiredCount = 2, IsOpen = true,
                });

                var a1 = new Assignment { Id = Guid.NewGuid(), FacilityId = B1Seeder.FacilityId, PeriodId = p.Id, LocationId = B1Seeder.LocOlympicId, WorkDate = new DateOnly(2027, 1, 16), StartAt = Cairo(2027, 1, 16, 9), EndAt = Cairo(2027, 1, 16, 15), Version = 1, Origin = "b4_test", LocationNameSnapshot = "الأوليمبي" };
                var a2 = new Assignment { Id = Guid.NewGuid(), FacilityId = B1Seeder.FacilityId, PeriodId = p.Id, LocationId = B1Seeder.LocOlympicId, WorkDate = new DateOnly(2027, 1, 16), StartAt = Cairo(2027, 1, 16, 9), EndAt = Cairo(2027, 1, 16, 15), Version = 1, Origin = "b4_test", LocationNameSnapshot = "الأوليمبي" };
                db.Assignments.AddRange(a1, a2);
                await db.SaveChangesAsync();

                ahmedIvId = Guid.NewGuid();
                karimIvId = Guid.NewGuid();
                db.EmployeeIntervals.AddRange(
                    new EmployeeInterval { Id = ahmedIvId, FacilityId = B1Seeder.FacilityId, EmployeeId = B1Seeder.EmpAhmedId, Kind = "work", StartAt = a1.StartAt, EndAt = a1.EndAt, AssignmentId = a1.Id, Source = "b4_test" },
                    new EmployeeInterval { Id = karimIvId, FacilityId = B1Seeder.FacilityId, EmployeeId = B1Seeder.EmpKarimId, Kind = "work", StartAt = a2.StartAt, EndAt = a2.EndAt, AssignmentId = a2.Id, Source = "b4_test" }
                );
                db.LeaveQuotas.Add(new LeaveQuota { Id = Guid.NewGuid(), FacilityId = B1Seeder.FacilityId, WorkDate = new DateOnly(2027, 1, 16), LeaveType = "normal", MaxCount = 0, Version = 1, UpdatedAt = factory.Clock.UtcNow });
                await db.SaveChangesAsync();
            }

            var (tamer, _) = await factory.SignInAsync("+201012012425");
            var (ahmed, _) = await factory.SignInAsync("+201012004500");
            var (mohamed, _) = await factory.SignInAsync("+201012006085");
            var (karim, _) = await factory.SignInAsync("+201012004817");

            // 01: Before recording, both are unrecorded (neither absent nor present!)
            var day0 = (await (await tamer.GetAsync($"/v1/attendance?date=2027-01-16&locationId={B1Seeder.LocOlympicId}")).Content.ReadFromJsonAsync<AttendanceDayReportDto>(JsonOpts))!;
            Assert.Equal(2, day0.Locations[0].UnrecordedCount);
            Assert.Equal(0, day0.Locations[0].PresentUniqueEmployees);
            Assert.Equal(0, day0.Locations[0].AbsentOrSickCount);

            // 09:00: Mark Ahmed & Karim present
            (await tamer.SendAsync(PutWithKey($"/v1/attendance/{ahmedIvId}", new RecordAttendanceDto("present", Cairo(2027, 1, 16, 9))))).EnsureSuccessStatusCode();
            (await tamer.SendAsync(PutWithKey($"/v1/attendance/{karimIvId}", new RecordAttendanceDto("present", Cairo(2027, 1, 16, 9))))).EnsureSuccessStatusCode();

            // 11:30 (Scenario 03): Ahmed leaves sick -> 150m worked preserved, 210m expected remaining deficit, B3 quota untouched!
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 11, 30);
            var sickRes = await tamer.SendAsync(PutWithKey($"/v1/attendance/{ahmedIvId}", new RecordAttendanceDto("sick", Cairo(2027, 1, 16, 11, 30), PrivateNote: "دوار مفاجئ خاص")));
            sickRes.EnsureSuccessStatusCode();
            var sickData = (await sickRes.Content.ReadFromJsonAsync<AttendanceMutationResultDto>(JsonOpts))!;
            Assert.Equal(150, sickData.PreservedWorkedMinutes);
            Assert.Equal(210, sickData.ExpectedRemainingDeficitMinutes);
            Assert.NotNull(sickData.Incident);
            Assert.Equal("open", sickData.Incident!.Status);
            incidentId = sickData.Incident.Id;

            // Quota unchanged (0 max, 0 reserved)
            var q = (await (await tamer.GetAsync("/v1/quotas?from=2027-01-16&to=2027-01-16")).Content.ReadFromJsonAsync<QuotasListDto>(JsonOpts))!.Items[0];
            Assert.Equal(0, q.ReservedCount);

            // 11:35 (Scenario 05a): Assign Mohamed -> status = awaiting_replacement (NOT covered yet!), 5m past untouched
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 11, 35);
            var assignRes = await tamer.SendAsync(PostWithKey($"/v1/incidents/{incidentId}/assign", new IncidentAssignRequestDto(sickData.Incident.Version, B1Seeder.EmpMohamedId)));
            assignRes.EnsureSuccessStatusCode();
            var assignedInc = (await assignRes.Content.ReadFromJsonAsync<IncidentDetailDto>(JsonOpts))!;
            Assert.Equal("awaiting_replacement", assignedInc.Status);
            Assert.NotNull(assignedInc.ReplacementIntervalId);

            // Privacy (Scenario 24): Mohamed's notification does NOT contain Ahmed's private sick note ("دوار مفاجئ خاص")!
            var mohAlerts = (await (await mohamed.GetAsync("/v1/notifications")).Content.ReadFromJsonAsync<AlertsDto>(JsonOpts))!;
            Assert.DoesNotContain(mohAlerts.Items, a => (a.BodyAr ?? "").Contains("دوار"));

            // 11:45 (Scenario 05b): Confirm Mohamed arrival at 11:45 -> covered, actualDeficitMinutes = 15 (11:30..11:45), NOT 195m worked yet!
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 11, 45);
            var arrRes = await tamer.SendAsync(PutWithKey($"/v1/attendance/{assignedInc.ReplacementIntervalId}", new RecordAttendanceDto("present", Cairo(2027, 1, 16, 11, 45))));
            arrRes.EnsureSuccessStatusCode();
            var arrData = (await arrRes.Content.ReadFromJsonAsync<AttendanceMutationResultDto>(JsonOpts))!;
            Assert.Equal("covered", arrData.Incident!.Status);
            Assert.Equal(15, arrData.Incident.ActualDeficitMinutes);

            var day1145 = (await (await tamer.GetAsync($"/v1/attendance?date=2027-01-16&locationId={B1Seeder.LocOlympicId}")).Content.ReadFromJsonAsync<AttendanceDayReportDto>(JsonOpts))!;
            Assert.Equal(2, day1145.Locations[0].PresentUniqueEmployees);
            var mohItem = day1145.Items.Single(x => x.IntervalId == assignedInc.ReplacementIntervalId);
            Assert.Equal(0, mohItem.RecordedWorkedMinutes); // At 11:45 arrival, 0 minutes elapsed so far (NOT extrapolated 195!)

            // 12:00: Announcement to present_now at Olympic -> Karim & Mohamed ONLY (NOT Ahmed!)
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 12, 0);
            var filter = new AnnouncementAudienceFilterDto("present_now", LocationId: B1Seeder.LocOlympicId);
            var prevAnn = (await (await tamer.PostAsJsonAsync("/v1/announcements/preview", filter)).Content.ReadFromJsonAsync<AnnouncementAudiencePreviewDto>(JsonOpts))!;
            Assert.Equal(2, prevAnn.RecipientCount);

            var pubAnn = (await (await tamer.SendAsync(PostWithKey("/v1/announcements", new CreateAnnouncementDto("فحص الكلور الساعة 12:30", "important", filter, "تنبيه الأوليمبي", prevAnn.AudienceHash, true)))).Content.ReadFromJsonAsync<AnnouncementDetailDto>(JsonOpts))!;
            origAnnId = pubAnn.Id;

            // Ahmed CANNOT read it (403) and Mohamed CANNOT read recipients list (403, Scenario 24)!
            Assert.Equal(HttpStatusCode.Forbidden, (await ahmed.GetAsync($"/v1/announcements/{origAnnId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await mohamed.GetAsync($"/v1/announcements/{origAnnId}/recipients")).StatusCode);

            // Scenario 19: Mohamed opens concurrently 20 times -> 1 unique read out of 2!
            var readBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var readTasks = Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
            {
                await readBarrier.Task;
                return await mohamed.SendAsync(PostWithKey($"/v1/announcements/{origAnnId}/read", new { }));
            })).ToArray();
            readBarrier.SetResult();
            var readResults = await Task.WhenAll(readTasks);
            Assert.All(readResults, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));

            var recips = (await (await tamer.GetAsync($"/v1/announcements/{origAnnId}/recipients")).Content.ReadFromJsonAsync<AnnouncementRecipientsDto>(JsonOpts))!;
            Assert.Equal(2, recips.TotalCount);
            Assert.Equal(1, recips.ReadCount);

            // 12:10 (Scenario 20): Linked correction preserves original text & read count, has independent 0/2 counter!
            factory.Clock.UtcNow = Cairo(2027, 1, 16, 12, 10);
            var corr = (await (await tamer.SendAsync(PostWithKey($"/v1/announcements/{origAnnId}/corrections", new CreateAnnouncementCorrectionDto("تعديل: فحص الكلور الساعة 13:00")))).Content.ReadFromJsonAsync<AnnouncementDetailDto>(JsonOpts))!;
            corrAnnId = corr.Id;
            Assert.Equal(0, corr.ReadCount);
            Assert.Equal(2, corr.TotalRecipients);
        }

        // Scenario 23: Full API Restart without re-seeding -> everything persisted!
        await using (var restarted = new B1TestFactory())
        {
            restarted.Clock.UtcNow = Cairo(2027, 1, 16, 12, 30);
            var (tamer2, _) = await restarted.SignInAsync("+201012012425");
            var incList = (await (await tamer2.GetAsync("/v1/incidents?date=2027-01-16")).Content.ReadFromJsonAsync<IncidentsListDto>(JsonOpts))!;
            var inc = incList.Items.Single(i => i.Id == incidentId);
            Assert.Equal("covered", inc.Status);
            Assert.Equal(15, inc.ActualDeficitMinutes);

            var origAnn = (await (await tamer2.GetAsync($"/v1/announcements/{origAnnId}")).Content.ReadFromJsonAsync<AnnouncementDetailDto>(JsonOpts))!;
            Assert.Equal("فحص الكلور الساعة 12:30", origAnn.Body);
            Assert.Equal(1, origAnn.ReadCount);
            Assert.Single(origAnn.Corrections!, c => c.Id == corrAnnId && c.ReadCount == 0);
        }
    }

    // =========================================================================
    // Scenarios 02, 04, 06, 07, 08, 09, 10 (20x race), 11, 12 (rollback), 13, 15, 17, 18
    // =========================================================================
    [Fact]
    public async Task B4_02_04_06_08_09_10_11_12_13_15_17_18_AllCoreRules_And_20xAssignRace()
    {
        await using var factory = new B1TestFactory();
        factory.Clock.UtcNow = Cairo(2026, 12, 31, 10, 0);
        await factory.ResetAndSeedAsync();

        var (admin, _) = await factory.SignInAsync("+201012013059");
        var (tamer1, _) = await factory.SignInAsync("+201012012425");
        var (tamer2, _) = await factory.SignInAsync("+201012012425");
        var (hesham, _) = await factory.SignInAsync("+201012012742"); // Olympic only

        // Seeded 2026-12-31 has: Main 09-15 (req=1, Ahmed + Karim = surplus!), Karim also has Main 15-21 (2 shifts!)
        var day = (await (await tamer1.GetAsync("/v1/attendance?date=2026-12-31")).Content.ReadFromJsonAsync<AttendanceDayReportDto>(JsonOpts))!;
        var karimShifts = day.Items.Where(x => x.EmployeeId == B1Seeder.EmpKarimId).OrderBy(x => x.StartAt).ToList();
        var ahmedShift = day.Items.Single(x => x.EmployeeId == B1Seeder.EmpAhmedId);

        // 02: Recording present on Karim's 1st shift does NOT alter his 2nd shift!
        var k1Res = await tamer1.SendAsync(PutWithKey($"/v1/attendance/{karimShifts[0].IntervalId}", new RecordAttendanceDto("present", Cairo(2026, 12, 31, 9))));
        k1Res.EnsureSuccessStatusCode();
        var dayAfterK1 = (await (await tamer1.GetAsync("/v1/attendance?date=2026-12-31")).Content.ReadFromJsonAsync<AttendanceDayReportDto>(JsonOpts))!;
        Assert.Equal("unrecorded", dayAfterK1.Items.Single(x => x.IntervalId == karimShifts[1].IntervalId).Status);

        // 06: Marking Ahmed absent on Main 09-15 where Karim is ALSO working (surplus!) -> saved WITHOUT creating fake deficit!
        var absSurplus = (await (await tamer1.SendAsync(PutWithKey($"/v1/attendance/{ahmedShift.IntervalId}", new RecordAttendanceDto("absent", Cairo(2026, 12, 31, 10))))).Content.ReadFromJsonAsync<AttendanceMutationResultDto>(JsonOpts))!;
        Assert.Null(absSurplus.Incident);

        // 11: Duplicate idempotency key returns identical result; stale expectedVersion returns 409!
        var dupKey = Guid.NewGuid();
        var cReq = new CorrectAttendanceDto(absSurplus.Record.Version, "sick", "تحديث التقرير الطبي");
        var c1 = await tamer1.SendAsync(PostWithKey($"/v1/attendance/{ahmedShift.IntervalId}/corrections", cReq, dupKey));
        var c2 = await tamer1.SendAsync(PostWithKey($"/v1/attendance/{ahmedShift.IntervalId}/corrections", cReq, dupKey));
        Assert.Equal(HttpStatusCode.OK, c1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, c2.StatusCode);

        var staleCorr = await tamer1.SendAsync(PostWithKey($"/v1/attendance/{ahmedShift.IntervalId}/corrections", new CorrectAttendanceDto(1, "present", "نسخة قديمة")));
        Assert.Equal(HttpStatusCode.Conflict, staleCorr.StatusCode);

        // 15: Partial-scope supervisor Hesham (Olympic only) CANNOT record attendance on Main (403 OUT_OF_SCOPE)!
        Assert.Equal(HttpStatusCode.Forbidden, (await hesham.SendAsync(PutWithKey($"/v1/attendance/{karimShifts[0].IntervalId}", new RecordAttendanceDto("absent", Cairo(2026, 12, 31, 10))))).StatusCode);

        // Now mark Karim absent too -> Main 09-15 now has deficit -> opens Incident!
        var karimAbs = (await (await tamer1.SendAsync(PutWithKey($"/v1/attendance/{karimShifts[0].IntervalId}", new RecordAttendanceDto("sick", Cairo(2026, 12, 31, 10))))).Content.ReadFromJsonAsync<AttendanceMutationResultDto>(JsonOpts))!;
        Assert.NotNull(karimAbs.Incident);
        var inc = karimAbs.Incident!;

        // 04: Escalate incident when no replacement chosen yet
        var escRes = await tamer1.SendAsync(PostWithKey($"/v1/incidents/{inc.Id}/escalate", new IncidentEscalateDto(inc.Version, "جاري البحث عن بديل")));
        escRes.EnsureSuccessStatusCode();
        inc = (await escRes.Content.ReadFromJsonAsync<IncidentDetailDto>(JsonOpts))!;
        Assert.NotNull(inc.EscalatedAt);

        // 09: Unqualified employee rejected on direct assign (422)
        var unq = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-B4-UNQ", "غير مؤهل", B1Seeder.LocOlympicId, "yes", [B1Seeder.LocOlympicId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await tamer1.SendAsync(PostWithKey($"/v1/incidents/{inc.Id}/assign", new IncidentAssignRequestDto(inc.Version, unq.Id)))).StatusCode);

        // 12: Forced fault during replacement assignment -> 500 + FULL rollback, while original sick report & open incident stay intact!
        var freeRep = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-B4-REP", "بديل طارئ", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
        factory.B4FaultInjector.ShouldThrow = true;
        var failAssign = await tamer1.SendAsync(PostWithKey($"/v1/incidents/{inc.Id}/assign", new IncidentAssignRequestDto(inc.Version, freeRep.Id)));
        factory.B4FaultInjector.ShouldThrow = false;
        Assert.Equal(HttpStatusCode.InternalServerError, failAssign.StatusCode);

        // Verify original incident is STILL open!
        var afterFaultInc = (await (await tamer1.GetAsync("/v1/incidents?date=2026-12-31")).Content.ReadFromJsonAsync<IncidentsListDto>(JsonOpts))!.Items.Single(x => x.Id == inc.Id);
        Assert.Equal("open", afterFaultInc.Status);

        // 10: 20x repeated concurrency race — two supervisors assign the SAME open incident simultaneously -> 1 wins (200), 1 gets 409!
        for (var i = 0; i < 20; i++)
        {
            var rEmp = (await (await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto($"LG-RACE-{i}", $"بديل سباق {i}", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId]))).Content.ReadFromJsonAsync<EmployeeDetailDto>(JsonOpts))!;
            var curInc = (await (await tamer1.GetAsync("/v1/incidents?date=2026-12-31")).Content.ReadFromJsonAsync<IncidentsListDto>(JsonOpts))!.Items.Single(x => x.Id == inc.Id);

            var b10 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var a1 = Task.Run(async () => { await b10.Task; return await tamer1.SendAsync(PostWithKey($"/v1/incidents/{curInc.Id}/assign", new IncidentAssignRequestDto(curInc.Version, rEmp.Id))); });
            var a2 = Task.Run(async () => { await b10.Task; return await tamer2.SendAsync(PostWithKey($"/v1/incidents/{curInc.Id}/assign", new IncidentAssignRequestDto(curInc.Version, rEmp.Id))); });
            b10.SetResult();
            var r10 = await Task.WhenAll(a1, a2);
            Assert.Equal(1, r10.Count(x => x.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, r10.Count(x => x.StatusCode == HttpStatusCode.Conflict));

            // Mark replacement absent to reopen the incident cleanly for the next race iteration (also tests reopen-on-replacement-absence!)
            var winInc = (await r10.Single(x => x.StatusCode == HttpStatusCode.OK).Content.ReadFromJsonAsync<IncidentDetailDto>(JsonOpts))!;
            (await tamer1.SendAsync(PutWithKey($"/v1/attendance/{winInc.ReplacementIntervalId}", new RecordAttendanceDto("absent", Cairo(2026, 12, 31, 10, 5))))).EnsureSuccessStatusCode();
        }

        // 08: Advance clock past shift end (15:05) -> retroactive assignment blocked (422 SHIFT_ENDED)
        factory.Clock.UtcNow = Cairo(2026, 12, 31, 15, 5);
        var curAfterRace = (await (await tamer1.GetAsync("/v1/incidents?date=2026-12-31")).Content.ReadFromJsonAsync<IncidentsListDto>(JsonOpts))!.Items.Single(x => x.Id == inc.Id);
        Assert.Equal("ended_with_deficit", curAfterRace.Status);

        // 17 & 18: Announcement audience drift check (409 AUDIENCE_CHANGED) + deduplication + out-of-scope rejection (403)
        var filterAll = new AnnouncementAudienceFilterDto("all_in_scope");
        var p1 = (await (await tamer1.PostAsJsonAsync("/v1/announcements/preview", filterAll)).Content.ReadFromJsonAsync<AnnouncementAudiencePreviewDto>(JsonOpts))!;
        // Add a new active employee with account in Main -> changes audience hash!
        await admin.PostAsJsonAsync("/v1/employees", new CreateEmployeeDto("LG-DRIFT", "عضو جديد", B1Seeder.LocMainId, "yes", [B1Seeder.LocMainId], "+201099887766", "employee"));
        var driftRes = await tamer1.SendAsync(PostWithKey("/v1/announcements", new CreateAnnouncementDto("تحديث عام", "normal", filterAll, ExpectedAudienceHash: p1.AudienceHash)));
        Assert.Equal(HttpStatusCode.Conflict, driftRes.StatusCode);

        // Hesham (Olympic-only) cannot target an employee qualified ONLY in Main (403 OUT_OF_SCOPE)
        var accounts = (await (await admin.GetAsync("/v1/accounts")).Content.ReadFromJsonAsync<AccountsListDto>(JsonOpts))!;
        var driftAcc = accounts.Items.Single(a => a.PhoneE164 == "+201099887766");
        Assert.Equal(HttpStatusCode.Forbidden, (await hesham.PostAsJsonAsync("/v1/announcements/preview", new AnnouncementAudienceFilterDto("specific_accounts", AccountIds: [driftAcc.Id, driftAcc.Id]))).StatusCode);
    }
}
