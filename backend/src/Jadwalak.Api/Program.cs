using Jadwalak.Api.Background;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Jadwalak.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? Environment.GetEnvironmentVariable("JADWALAK_DB_CONNECTION")
    ?? "Host=127.0.0.1;Port=5432;Database=jadwalak_dev;Username=jadwalak_app;Password=jadwalak_local_dev";

builder.Services.AddDbContext<JadwalakDbContext>(opt => opt.UseNpgsql(connStr));
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<ISwapFaultInjector, NoOpSwapFaultInjector>();
builder.Services.AddSingleton<DevOtpMailbox>();
builder.Services.AddSingleton<IOtpDeliveryAdapter>(sp => sp.GetRequiredService<DevOtpMailbox>());
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<SwapAndScheduleService>();
builder.Services.AddHostedService<B1BackgroundWorker>();
builder.Services.AddOpenApi();
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

// Explicit CLI modes: --migrate and --seed (NEVER resets DB automatically on startup!)
if (args.Contains("--migrate") || args.Contains("--seed"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
    var clock = scope.ServiceProvider.GetRequiredService<IClock>();

    await B1SchemaMigrator.ApplyMigrationsAsync(db);
    Console.WriteLine("Migrations applied cleanly.");

    if (args.Contains("--seed"))
    {
        var todayCairo = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, CoverageEngine.CairoTimeZone).DateTime);
        var scenarioDate = args.Contains("--fixed-date")
            ? new DateOnly(2026, 12, 31)
            : todayCairo.AddDays(3);
        var seeded = await B1Seeder.SeedIfEmptyAsync(db, scenarioDate, clock.UtcNow);
        Console.WriteLine(seeded
            ? $"Seeded B1 reference dataset for workDate={scenarioDate:yyyy-MM-dd}."
            : "Database already seeded; skipped without resetting.");
    }
    return;
}

app.UseCors();

// Unified Problem error handler matching Jadwalak-B1.openapi.yaml
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (ApiProblemException ex)
    {
        ctx.Response.StatusCode = ex.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new ProblemDto(ex.Code, ex.MessageAr, ctx.TraceIdentifier, ex.CurrentVersion));
    }
    catch (DbUpdateException)
    {
        ctx.Response.StatusCode = 409;
        await ctx.Response.WriteAsJsonAsync(new ProblemDto(
            "DB_CONFLICT",
            "تعارض في حفظ البيانات بالقاعدة. يرجى التحديث وإعادة المحاولة.",
            ctx.TraceIdentifier));
    }
    catch (Exception)
    {
        ctx.Response.StatusCode = 500;
        await ctx.Response.WriteAsJsonAsync(new ProblemDto(
            "INTERNAL_ERROR",
            "حدث خطأ غير متوقع في الخادم. تم التراجع عن العملية بالكامل.",
            ctx.TraceIdentifier));
    }
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

static Guid RequireIdempotencyKey(HttpContext ctx)
{
    var raw = ctx.Request.Headers["Idempotency-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(raw) || !Guid.TryParse(raw, out var key))
        throw new ApiProblemException(400, "INVALID_INPUT", "ترويسة Idempotency-Key مطلوبة بصيغة UUID صحيحة.");
    return key;
}

var v1 = app.MapGroup("/v1");

// 1. POST /v1/auth/challenges
v1.MapPost("/auth/challenges", async (ChallengeInDto body, AuthService auth, CancellationToken ct) =>
    Results.Ok(await auth.CreateChallengeAsync(body, ct)))
    .WithName("challenge")
    .Produces<ChallengeDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(429);

// 2. POST /v1/auth/verify
v1.MapPost("/auth/verify", async (VerifyDto body, AuthService auth, CancellationToken ct) =>
    Results.Ok(await auth.VerifyChallengeAsync(body, ct)))
    .WithName("verify")
    .Produces<SessionDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401);

// 3. POST /v1/auth/logout
v1.MapPost("/auth/logout", async (HttpContext ctx, AuthService auth, CancellationToken ct) =>
{
    _ = RequireIdempotencyKey(ctx);
    var (_, session, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    await auth.LogoutAsync(session, ct);
    return Results.NoContent();
})
    .WithName("logout")
    .Produces(204)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401);

// 4. GET /v1/me
v1.MapGet("/me", async (HttpContext ctx, AuthService auth, CancellationToken ct) =>
{
    var (account, _, facility) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(new IdentityDto(account.Id, account.EmployeeId, account.DisplayName, account.Role, facility.TimeZone));
})
    .WithName("me")
    .Produces<IdentityDto>(200)
    .Produces<ProblemDto>(401);

// 5. GET /v1/me/schedule?from=&to=
v1.MapGet("/me/schedule", async (HttpContext ctx, DateOnly from, DateOnly to, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, facility) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetMyScheduleAsync(account, facility, from, to, ct));
})
    .WithName("mySchedule")
    .Produces<ScheduleDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401);

// 6. GET /v1/me/revision
v1.MapGet("/me/revision", async (HttpContext ctx, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetRevisionAsync(account.Id, ct));
})
    .WithName("revision")
    .Produces<RevisionDto>(200)
    .Produces<ProblemDto>(401);

// 7. GET /v1/assignments/{id}/swap-candidates
v1.MapGet("/assignments/{id:guid}/swap-candidates", async (HttpContext ctx, Guid id, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetSwapCandidatesAsync(account, id, ct));
})
    .WithName("candidates")
    .Produces<CandidatesDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// 8. POST /v1/swaps
v1.MapPost("/swaps", async (HttpContext ctx, NewSwapDto body, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.RequestSwapAsync(account, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("requestSwap")
    .Produces<SwapDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

// 9. GET /v1/swaps?scope=&cursor=&limit=
v1.MapGet("/swaps", async (HttpContext ctx, string scope, string? cursor, int? limit, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListSwapsAsync(account, scope, cursor, limit ?? 20, ct));
})
    .WithName("listSwaps")
    .Produces<SwapsDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

// 10. GET /v1/swaps/{id}
v1.MapGet("/swaps/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetSwapAsync(account, id, ct));
})
    .WithName("getSwap")
    .Produces<SwapDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// 11. POST /v1/swaps/{id}/reply
v1.MapPost("/swaps/{id:guid}/reply", async (HttpContext ctx, Guid id, ReplyDto body, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ReplySwapAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("replySwap")
    .Produces<SwapDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409);

// 12. POST /v1/swaps/{id}/decision
v1.MapPost("/swaps/{id:guid}/decision", async (HttpContext ctx, Guid id, DecisionDto body, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.DecideSwapAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("decideSwap")
    .Produces<SwapDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

// 13. POST /v1/swaps/{id}/cancel
v1.MapPost("/swaps/{id:guid}/cancel", async (HttpContext ctx, Guid id, CancelDto body, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CancelSwapAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("cancelSwap")
    .Produces<SwapDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409);

// 14. GET /v1/notifications
v1.MapGet("/notifications", async (HttpContext ctx, string? cursor, int? limit, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListNotificationsAsync(account, cursor, limit ?? 20, ct));
})
    .WithName("alerts")
    .Produces<AlertsDto>(200)
    .Produces<ProblemDto>(401);

// 15. POST /v1/notifications/{id}/read
v1.MapPost("/notifications/{id:guid}/read", async (HttpContext ctx, Guid id, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    _ = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    await svc.MarkNotificationReadAsync(account, id, ct);
    return Results.NoContent();
})
    .WithName("readAlert")
    .Produces(204)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(404);

// 16. GET /v1/roster?date=YYYY-MM-DD
v1.MapGet("/roster", async (HttpContext ctx, DateOnly date, AuthService auth, SwapAndScheduleService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetRosterAsync(account, date, ct));
})
    .WithName("roster")
    .Produces<RosterDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

app.Run();

public partial class Program;
