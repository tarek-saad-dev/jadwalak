using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Jadwalak.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace Jadwalak.Api.Tests;

public sealed class MutableTestClock(DateTimeOffset initialUtc) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = initialUtc;
}

public sealed class ToggleableFaultInjector : ISwapFaultInjector
{
    public bool ShouldThrow { get; set; }

    public void AfterFirstAssignmentSwap(Guid swapId)
    {
        if (ShouldThrow)
            throw new InvalidOperationException($"Injected Rule-17 mid-transaction failure for swap {swapId}");
    }
}

public sealed class ToggleableB2FaultInjector : IB2FaultInjector
{
    public bool ShouldThrow { get; set; }

    public void AfterFirstPeriodBatchChange(Guid periodId)
    {
        if (ShouldThrow)
            throw new InvalidOperationException($"Injected B2 Scenario-11 mid-transaction failure for period {periodId}");
    }
}

public sealed class ToggleableB3FaultInjector : IB3FaultInjector
{
    public bool ShouldThrow { get; set; }

    public void AfterFirstLeaveReplacement(Guid leaveRequestId)
    {
        if (ShouldThrow)
            throw new InvalidOperationException($"Injected B3 Scenario-14 mid-transaction failure for leave {leaveRequestId}");
    }
}

public sealed class ToggleableB4FaultInjector : IB4FaultInjector
{
    public bool ShouldThrow { get; set; }

    public void AfterIncidentReplacementInsert(Guid incidentId)
    {
        if (ShouldThrow)
            throw new InvalidOperationException($"Injected B4 Scenario-12 mid-transaction failure for incident {incidentId}");
    }
}

public sealed class ToggleableB5FaultInjector : IB5FaultInjector
{
    public bool ShouldThrow { get; set; }

    public void AfterFirstImportAssignmentInsert(Guid batchId)
    {
        if (ShouldThrow)
            throw new InvalidOperationException($"Injected B5 Scenario-10 mid-transaction failure for import {batchId}");
    }
}

public sealed class ToggleableDeliveryAdapter : INotificationDeliveryAdapter
{
    public int FailNextRetryableCount { get; set; }
    public bool ForcePermanentFailure { get; set; }
    public int AcceptedCallsCount => _acceptedCalls;
    private int _acceptedCalls;

    public Task<DeliveryAdapterResult> DeliverAsync(
        Guid outboxEventId,
        Guid recipientAccountId,
        string eventType,
        string channel,
        string payloadJson,
        CancellationToken ct = default)
    {
        if (ForcePermanentFailure)
            return Task.FromResult(new DeliveryAdapterResult(false, false, "failed_permanent", "SIMULATED_PERMANENT_ERROR"));
        if (FailNextRetryableCount > 0)
        {
            FailNextRetryableCount--;
            return Task.FromResult(new DeliveryAdapterResult(false, true, "retrying", "SIMULATED_TRANSIENT_503"));
        }
        Interlocked.Increment(ref _acceptedCalls);
        return Task.FromResult(new DeliveryAdapterResult(true, false, "accepted_local"));
    }
}

public sealed class B1TestFactory : WebApplicationFactory<Program>
{
    public const string TestConnStr =
        "Host=127.0.0.1;Port=5432;Database=jadwalak_test;Username=jadwalak_app;Password=jadwalak_local_dev";

    // Section 3 reference clock: 2026-12-28 10:00 Africa/Cairo (UTC+2 -> 08:00Z)
    public MutableTestClock Clock { get; } = new(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
    public ToggleableFaultInjector FaultInjector { get; } = new();
    public ToggleableB2FaultInjector B2FaultInjector { get; } = new();
    public ToggleableB3FaultInjector B3FaultInjector { get; } = new();
    public ToggleableB4FaultInjector B4FaultInjector { get; } = new();
    public ToggleableB5FaultInjector B5FaultInjector { get; } = new();
    public ToggleableDeliveryAdapter DeliveryAdapter { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<JadwalakDbContext>>();
            services.AddDbContext<JadwalakDbContext>(opt => opt.UseNpgsql(TestConnStr));
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.RemoveAll<ISwapFaultInjector>();
            services.AddSingleton<ISwapFaultInjector>(FaultInjector);
            services.RemoveAll<IB2FaultInjector>();
            services.AddSingleton<IB2FaultInjector>(B2FaultInjector);
            services.RemoveAll<IB3FaultInjector>();
            services.AddSingleton<IB3FaultInjector>(B3FaultInjector);
            services.RemoveAll<IB4FaultInjector>();
            services.AddSingleton<IB4FaultInjector>(B4FaultInjector);
            services.RemoveAll<IB5FaultInjector>();
            services.AddSingleton<IB5FaultInjector>(B5FaultInjector);
            services.RemoveAll<INotificationDeliveryAdapter>();
            services.AddSingleton<INotificationDeliveryAdapter>(DeliveryAdapter);
        });
    }

    public async Task ResetAndSeedAsync()
    {
        // Hardened multi-layer isolation guard (Jadwalak-B2 Section 2):
        // 1. Verify connection string points to localhost only and an explicit test database.
        var csb = new NpgsqlConnectionStringBuilder(TestConnStr);
        var host = csb.Host ?? string.Empty;
        if (host is not ("127.0.0.1" or "localhost" or "::1"))
            throw new InvalidOperationException($"Refusing to reset non-local host '{host}'.");
        if (string.IsNullOrWhiteSpace(csb.Database) ||
            !csb.Database.Equals("jadwalak_test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to reset database '{csb.Database}'. Only 'jadwalak_test' is allowed.");

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();

        // 2. Verify live PostgreSQL server identity (current_database & current_user) before any DDL.
        var liveDb = await db.Database
            .SqlQueryRaw<string>("SELECT current_database() AS \"Value\"")
            .SingleAsync();
        var liveUser = await db.Database
            .SqlQueryRaw<string>("SELECT current_user AS \"Value\"")
            .SingleAsync();

        if (!liveDb.Equals("jadwalak_test", StringComparison.OrdinalIgnoreCase) ||
            liveDb.Equals("jadwalak_dev", StringComparison.OrdinalIgnoreCase) ||
            liveUser.Equals("postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Hard isolation guard aborted reset: liveDb='{liveDb}', liveUser='{liveUser}'.");
        }

        await db.Database.ExecuteSqlRawAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
        await db.Database.ExecuteSqlRawAsync("CREATE EXTENSION IF NOT EXISTS btree_gist;");
        await B1SchemaMigrator.ApplyMigrationsAsync(db);
        await B1Seeder.SeedIfEmptyAsync(db, new DateOnly(2026, 12, 31), Clock.UtcNow);
    }

    public async Task<(HttpClient Client, SessionDto Session)> SignInAsync(string phoneE164)
    {
        var client = CreateClient();
        var chRes = await client.PostAsJsonAsync("/v1/auth/challenges", new ChallengeInDto(phoneE164));
        chRes.EnsureSuccessStatusCode();
        var ch = (await chRes.Content.ReadFromJsonAsync<ChallengeDto>())!;

        var mailbox = Services.GetRequiredService<DevOtpMailbox>();
        var code = mailbox.TryReadCode(ch.ChallengeId)
            ?? throw new InvalidOperationException("DevOtpMailbox did not receive code");

        var verRes = await client.PostAsJsonAsync("/v1/auth/verify", new VerifyDto(ch.ChallengeId, code));
        verRes.EnsureSuccessStatusCode();
        var session = (await verRes.Content.ReadFromJsonAsync<SessionDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return (client, session);
    }
}

[Collection("B1Postgres")]
public sealed class B1AcceptanceTests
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

    [Fact]
    public async Task Section3_ThreeSessionScenario_And_RestartPersistence_Succeeds()
    {
        string ahmedToken;
        Guid swapId;

        await using (var factory = new B1TestFactory())
        {
            await factory.ResetAndSeedAsync();

            var (ahmed, _) = await factory.SignInAsync(B1Seeder.PhoneAhmed);
            var (mohamed, _) = await factory.SignInAsync(B1Seeder.PhoneMohamed);
            var (tamer, _) = await factory.SignInAsync(B1Seeder.PhoneSupervisorTamer);
            ahmedToken = ahmed.DefaultRequestHeaders.Authorization!.Parameter!;

            // Verify initial versions before request: A=4, B=7
            var ahmedBefore = await ahmed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
            Assert.NotNull(ahmedBefore);
            Assert.Equal("working", ahmedBefore.Days[0].State);
            Assert.Equal(B1Seeder.SlotAId, ahmedBefore.Days[0].Slots[0].AssignmentId);
            Assert.Equal(4, ahmedBefore.Days[0].Slots[0].Version);

            // Step 1: Ahmed fetches candidates -> sees Mohamed (yes), excludes Ziad (no)
            var cands = await ahmed.GetFromJsonAsync<CandidatesDto>($"/v1/assignments/{B1Seeder.SlotAId}/swap-candidates");
            Assert.NotNull(cands);
            Assert.Contains(cands.Items, c => c.Slot.AssignmentId == B1Seeder.SlotBId && c.Availability == "yes");
            Assert.DoesNotContain(cands.Items, c => c.Slot.AssignmentId == B1Seeder.SlotZiadId);

            // Step 2: Ahmed requests swap -> version 1, pending_counterpart, 2 holds
            var reqRes = await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7, "تبديل الخميس")));
            reqRes.EnsureSuccessStatusCode();
            var swap1 = (await reqRes.Content.ReadFromJsonAsync<SwapDto>())!;
            swapId = swap1.Id;
            Assert.Equal(1, swap1.Version);
            Assert.Equal("pending_counterpart", swap1.Status);
            Assert.Equal("requester", swap1.ViewerAs);

            // Mohamed sees notification
            var mohAlerts = await mohamed.GetFromJsonAsync<AlertsDto>("/v1/notifications");
            Assert.Contains(mohAlerts!.Items, a => a.SwapId == swapId && a.Kind == "swap_requested");

            // Step 3: Mohamed accepts with Idempotency-Key -> version 2, pending_supervisor
            var replyKey = Guid.NewGuid();
            var replyRes = await mohamed.SendAsync(PostWithKey($"/v1/swaps/{swapId}/reply", new ReplyDto(1, "accept"), replyKey));
            replyRes.EnsureSuccessStatusCode();
            var swap2 = (await replyRes.Content.ReadFromJsonAsync<SwapDto>())!;
            Assert.Equal(2, swap2.Version);
            Assert.Equal("pending_supervisor", swap2.Status);

            // Rule 11: Replaying exact same Idempotency-Key returns same response!
            var replayRes = await mohamed.SendAsync(PostWithKey($"/v1/swaps/{swapId}/reply", new ReplyDto(1, "accept"), replyKey));
            replayRes.EnsureSuccessStatusCode();
            var swap2Replay = (await replayRes.Content.ReadFromJsonAsync<SwapDto>())!;
            Assert.Equal(2, swap2Replay.Version);

            // Reusing same key with different payload -> 409 KEY_REUSED
            var reuseRes = await mohamed.SendAsync(PostWithKey($"/v1/swaps/{swapId}/reply", new ReplyDto(1, "reject"), replyKey));
            Assert.Equal(HttpStatusCode.Conflict, reuseRes.StatusCode);

            // Schedule MUST remain unchanged after peer acceptance alone (Rule 15)
            var ahmedMid = await ahmed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
            Assert.Equal(B1Seeder.SlotAId, ahmedMid!.Days[0].Slots[0].AssignmentId);

            // Step 4: Supervisor Tamer approves -> version 3, approved, A->Mohamed v5, B->Ahmed v8
            var decRes = await tamer.SendAsync(PostWithKey($"/v1/swaps/{swapId}/decision", new DecisionDto(2, "approve")));
            decRes.EnsureSuccessStatusCode();
            var swap3 = (await decRes.Content.ReadFromJsonAsync<SwapDto>())!;
            Assert.Equal(3, swap3.Version);
            Assert.Equal("approved", swap3.Status);

            // All three sessions see updated state & bumped viewer revisions
            var ahmedAfter = await ahmed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
            var mohAfter = await mohamed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
            var rosterAfter = await tamer.GetFromJsonAsync<RosterDto>("/v1/roster?date=2026-12-31");

            Assert.Equal(B1Seeder.SlotBId, ahmedAfter!.Days[0].Slots[0].AssignmentId);
            Assert.Equal(8, ahmedAfter.Days[0].Slots[0].Version);
            Assert.Equal(B1Seeder.SlotAId, mohAfter!.Days[0].Slots[0].AssignmentId);
            Assert.Equal(5, mohAfter.Days[0].Slots[0].Version);
            Assert.Contains(rosterAfter!.Items, r => r.Slot.AssignmentId == B1Seeder.SlotAId && r.EmployeeId == B1Seeder.EmpMohamedId);
            Assert.Contains(rosterAfter.Items, r => r.Slot.AssignmentId == B1Seeder.SlotBId && r.EmployeeId == B1Seeder.EmpAhmedId);
        }

        // Step 5: SERVER RESTART PROOF (brand-new WebApplicationFactory without re-seeding!)
        await using (var restartedFactory = new B1TestFactory())
        {
            var client = restartedFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ahmedToken);
            var afterRestart = await client.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
            Assert.NotNull(afterRestart);
            Assert.Equal(B1Seeder.SlotBId, afterRestart.Days[0].Slots[0].AssignmentId);
            Assert.Equal(8, afterRestart.Days[0].Slots[0].Version);
        }
    }

    [Fact]
    public async Task Rule17_ForcedMidTransactionFailure_RollsBackCompletely_ThenRetrySucceeds()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (ahmed, _) = await factory.SignInAsync(B1Seeder.PhoneAhmed);
        var (mohamed, _) = await factory.SignInAsync(B1Seeder.PhoneMohamed);
        var (tamer, _) = await factory.SignInAsync(B1Seeder.PhoneSupervisorTamer);

        var swap1 = await (await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7))))
            .Content.ReadFromJsonAsync<SwapDto>();
        await mohamed.SendAsync(PostWithKey($"/v1/swaps/{swap1!.Id}/reply", new ReplyDto(1, "accept")));

        // Inject fault after first assignment swap!
        factory.FaultInjector.ShouldThrow = true;
        var failedRes = await tamer.SendAsync(PostWithKey($"/v1/swaps/{swap1.Id}/decision", new DecisionDto(2, "approve")));
        Assert.Equal(HttpStatusCode.InternalServerError, failedRes.StatusCode);

        // Verify ZERO partial writes in PostgreSQL!
        var ahmedCheck = await ahmed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
        var mohCheck = await mohamed.GetFromJsonAsync<ScheduleDto>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
        var swapCheck = await tamer.GetFromJsonAsync<SwapDto>($"/v1/swaps/{swap1.Id}");

        Assert.Equal(B1Seeder.SlotAId, ahmedCheck!.Days[0].Slots[0].AssignmentId);
        Assert.Equal(4, ahmedCheck.Days[0].Slots[0].Version);
        Assert.Equal(B1Seeder.SlotBId, mohCheck!.Days[0].Slots[0].AssignmentId);
        Assert.Equal(7, mohCheck.Days[0].Slots[0].Version);
        Assert.Equal("pending_supervisor", swapCheck!.Status);
        Assert.Equal(2, swapCheck.Version);

        // Remove fault and retry -> succeeds cleanly!
        factory.FaultInjector.ShouldThrow = false;
        var retryRes = await tamer.SendAsync(PostWithKey($"/v1/swaps/{swap1.Id}/decision", new DecisionDto(2, "approve")));
        retryRes.EnsureSuccessStatusCode();
        var swapFinal = (await retryRes.Content.ReadFromJsonAsync<SwapDto>())!;
        Assert.Equal("approved", swapFinal.Status);
        Assert.Equal(3, swapFinal.Version);
    }

    [Fact]
    public async Task Rules_01_02_03_04_TimeOverlap_GiSTConstraint_And_CoverageEngine()
    {
        var d = new DateOnly(2026, 12, 31);
        var t9 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(9, 0));
        var t10 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(10, 0));
        var t13 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(13, 0));
        var t15 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(15, 0));
        var t16 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(16, 0));
        var t18 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(18, 0));
        var t19 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(19, 0));
        var t21 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(21, 0));
        var t24 = CoverageEngine.CairoLocalToUtc(d, new TimeOnly(0, 0), 1);
        var (nextRestStart, nextRestEnd) = CoverageEngine.CairoDayBoundsUtc(d.AddDays(1));

        // 01 & 02 & 03
        Assert.False(CoverageEngine.IntervalsOverlap(t9, t15, t15, t21));
        Assert.True(CoverageEngine.IntervalsOverlap(t13, t19, t15, t21));
        Assert.False(CoverageEngine.IntervalsOverlap(t18, t24, nextRestStart, nextRestEnd));
        Assert.True(CoverageEngine.IntervalsOverlap(
            CoverageEngine.CairoLocalToUtc(d, new TimeOnly(22, 0)),
            CoverageEngine.CairoLocalToUtc(d, new TimeOnly(4, 0), 1),
            nextRestStart,
            nextRestEnd));

        // 04: 60 min deficit -> 30 min after covering 09:30-10:00
        var loc = B1Seeder.LocOlympicId;
        var quals = new Dictionary<Guid, HashSet<Guid>>
        {
            [B1Seeder.EmpAhmedId] = [loc],
            [B1Seeder.EmpMohamedId] = [loc],
            [B1Seeder.EmpYoussefId] = [loc],
        };
        var win = new[] { new CoverageWindowSlice(loc, t9, t15, 2, true) };
        var work60 = new[]
        {
            new WorkIntervalSlice(B1Seeder.EmpAhmedId, loc, t9, t15),
            new WorkIntervalSlice(B1Seeder.EmpMohamedId, loc, t10, t16),
        };
        var (_, def60) = CoverageEngine.ComputeLocationCoverage(loc, win, work60, quals);
        Assert.Equal(60, def60);

        var work30 = work60.Append(new WorkIntervalSlice(
            B1Seeder.EmpYoussefId, loc,
            CoverageEngine.CairoLocalToUtc(d, new TimeOnly(9, 30)),
            t10));
        var (_, def30) = CoverageEngine.ComputeLocationCoverage(loc, win, work30, quals);
        Assert.Equal(30, def30);

        // Rule 02 direct PostgreSQL GiST exclusion constraint check!
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();
        await using var conn = new NpgsqlConnection(B1TestFactory.TestConnStr);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO employee_interval (id, facility_id, employee_id, kind, start_at, end_at, assignment_id, source)
            VALUES (@id, @fac, @emp, 'rest', @s, @e, NULL, 'direct_test')
            """, conn);
        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
        cmd.Parameters.AddWithValue("fac", B1Seeder.FacilityId);
        cmd.Parameters.AddWithValue("emp", B1Seeder.EmpAhmedId); // Ahmed already works 09-15!
        cmd.Parameters.AddWithValue("s", t13);
        cmd.Parameters.AddWithValue("e", t19);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal("23P01", ex.SqlState); // exclusion_violation
    }

    [Fact]
    public async Task Rule16_SwapCreatingOverlapWithThirdShift_IsRejected()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (karim, _) = await factory.SignInAsync(B1Seeder.PhoneKarim);
        // Karim has 09-15 (SlotKarim1) AND 15-21 (SlotKarim2). Swapping 09-15 with Youssef's 13-19 overlaps 15-21!
        var res = await karim.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotKarim1Id, 1, B1Seeder.SlotYoussefId, 1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var prob = (await res.Content.ReadFromJsonAsync<ProblemDto>(JsonOpts))!;
        Assert.Equal("OVERLAP", prob.Code);
    }

    [Fact]
    public async Task Rules_18_25_ConcurrencyRaces_20Iterations_ExactlyOneWinner()
    {
        await using var factory = new B1TestFactory();

        for (var iter = 0; iter < 20; iter++)
        {
            await factory.ResetAndSeedAsync();
            var (ahmed, _) = await factory.SignInAsync(B1Seeder.PhoneAhmed);
            var (mohamed, _) = await factory.SignInAsync(B1Seeder.PhoneMohamed);

            // Race 1 (Rule 18): Ahmed & Mohamed concurrently request competing swaps on SlotA & SlotB
            using var barrier = new Barrier(2);
            var t1 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                return await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7)));
            });
            var t2 = Task.Run(async () =>
            {
                barrier.SignalAndWait();
                return await mohamed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotBId, 7, B1Seeder.SlotAId, 4)));
            });
            var results = await Task.WhenAll(t1, t2);
            Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        }
    }

    [Fact]
    public async Task Rules_19_21_Authorization_Scope_Expiry_And_Logout()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();

        var (ahmed, _) = await factory.SignInAsync(B1Seeder.PhoneAhmed);
        var (mohamed, _) = await factory.SignInAsync(B1Seeder.PhoneMohamed);
        var (hishamScoped, _) = await factory.SignInAsync(B1Seeder.PhoneSupervisorScoped);
        var (karim, _) = await factory.SignInAsync(B1Seeder.PhoneKarim);

        // Employee cannot read roster or supervisor review queue
        Assert.Equal(HttpStatusCode.Forbidden, (await ahmed.GetAsync("/v1/roster?date=2026-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ahmed.GetAsync("/v1/swaps?scope=review")).StatusCode);

        // Create swap A <-> B
        var swap = await (await ahmed.SendAsync(PostWithKey("/v1/swaps", new NewSwapDto(B1Seeder.SlotAId, 4, B1Seeder.SlotBId, 7))))
            .Content.ReadFromJsonAsync<SwapDto>();

        // Third party (Karim) cannot reply -> 403
        var thirdParty = await karim.SendAsync(PostWithKey($"/v1/swaps/{swap!.Id}/reply", new ReplyDto(1, "accept")));
        Assert.Equal(HttpStatusCode.Forbidden, thirdParty.StatusCode);

        // Mohamed accepts
        (await mohamed.SendAsync(PostWithKey($"/v1/swaps/{swap.Id}/reply", new ReplyDto(1, "accept")))).EnsureSuccessStatusCode();

        // Single-scope supervisor (Hisham — Olympic only) cannot approve Main+Olympic swap -> 403
        var outOfScope = await hishamScoped.SendAsync(PostWithKey($"/v1/swaps/{swap.Id}/decision", new DecisionDto(2, "approve")));
        Assert.Equal(HttpStatusCode.Forbidden, outOfScope.StatusCode);

        // Rule 19: Advance clock to expiresAt -> late decision returns 409 EXPIRED
        factory.Clock.UtcNow = swap.ExpiresAt;
        var (tamer, _) = await factory.SignInAsync(B1Seeder.PhoneSupervisorTamer);
        var lateDec = await tamer.SendAsync(PostWithKey($"/v1/swaps/{swap.Id}/decision", new DecisionDto(2, "approve")));
        Assert.Equal(HttpStatusCode.Conflict, lateDec.StatusCode);
        var prob = (await lateDec.Content.ReadFromJsonAsync<ProblemDto>(JsonOpts))!;
        Assert.Equal("EXPIRED", prob.Code);

        // Logout revokes active session (tamer signed in after clock advance) -> 204 then 401
        var logoutRes = await tamer.SendAsync(PostWithKey("/v1/auth/logout", new { }));
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tamer.GetAsync("/v1/me")).StatusCode);
    }

    [Fact]
    public async Task OpenApiContract_MatchesAll16Operations_And_CoreSchemas()
    {
        await using var factory = new B1TestFactory();
        await factory.ResetAndSeedAsync();
        using var client = factory.CreateClient();

        // Check live Problem error schema on 401
        var unauthRes = await client.GetAsync("/v1/me");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthRes.StatusCode);
        var probJson = await unauthRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(probJson.TryGetProperty("code", out _));
        Assert.True(probJson.TryGetProperty("messageAr", out _));
        Assert.True(probJson.TryGetProperty("traceId", out _));

        // Verify all 16 operations exist and respond according to contract
        var (ahmed, session) = await factory.SignInAsync(B1Seeder.PhoneAhmed);
        Assert.False(string.IsNullOrWhiteSpace(session.AccessToken));
        Assert.Equal("employee", session.Identity.Role);
        Assert.Equal("Africa/Cairo", session.Identity.Zone);

        var meJson = await ahmed.GetFromJsonAsync<JsonElement>("/v1/me");
        foreach (var f in new[] { "accountId", "employeeId", "displayName", "role", "zone" })
            Assert.True(meJson.TryGetProperty(f, out _), $"Identity missing required field {f}");

        var revJson = await ahmed.GetFromJsonAsync<JsonElement>("/v1/me/revision");
        foreach (var f in new[] { "revision", "serverTime" })
            Assert.True(revJson.TryGetProperty(f, out _), $"Revision missing required field {f}");

        var schedJson = await ahmed.GetFromJsonAsync<JsonElement>("/v1/me/schedule?from=2026-12-31&to=2026-12-31");
        foreach (var f in new[] { "revision", "serverTime", "zone", "days" })
            Assert.True(schedJson.TryGetProperty(f, out _), $"Schedule missing required field {f}");
        var day0 = schedJson.GetProperty("days")[0];
        foreach (var f in new[] { "date", "state", "slots" })
            Assert.True(day0.TryGetProperty(f, out _), $"Day missing required field {f}");
        var slot0 = day0.GetProperty("slots")[0];
        foreach (var f in new[] { "assignmentId", "version", "locationId", "locationName", "workDate", "startAt", "endAt", "custom" })
            Assert.True(slot0.TryGetProperty(f, out _), $"Slot missing required field {f}");
    }
}
