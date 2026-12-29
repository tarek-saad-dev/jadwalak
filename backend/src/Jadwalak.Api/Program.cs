using System.Threading.RateLimiting;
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
builder.Services.AddSingleton<IB2FaultInjector, NoOpB2FaultInjector>();
builder.Services.AddSingleton<IB3FaultInjector, NoOpB3FaultInjector>();
builder.Services.AddSingleton<IB4FaultInjector, NoOpB4FaultInjector>();
builder.Services.AddSingleton<IB5FaultInjector, NoOpB5FaultInjector>();
builder.Services.AddSingleton<INotificationDeliveryAdapter, LocalTestDeliveryAdapter>();
builder.Services.AddSingleton<DevOtpMailbox>();
builder.Services.AddSingleton<IOtpDeliveryAdapter>(sp => sp.GetRequiredService<DevOtpMailbox>());
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<SwapAndScheduleService>();
builder.Services.AddScoped<TeamAndSetupService>();
builder.Services.AddScoped<PeriodManagementService>();
builder.Services.AddScoped<LeaveAndQuotaService>();
builder.Services.AddScoped<AttendanceAndIncidentService>();
builder.Services.AddScoped<AnnouncementService>();
builder.Services.AddScoped<ExcelImportService>();
builder.Services.AddScoped<ReportsAndExportService>();
builder.Services.AddScoped<DeliveryEngineService>();
builder.Services.AddHostedService<B1BackgroundWorker>();
builder.Services.AddOpenApi();
builder.Services.AddRateLimiter(opt =>
{
    opt.RejectionStatusCode = 429;
    var limit = builder.Environment.IsProduction() ? 15 : 1000;
    opt.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));
});

var allowedOriginsRaw = builder.Configuration["AllowedOrigins"]
    ?? Environment.GetEnvironmentVariable("JADWALAK_ALLOWED_ORIGINS");
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p =>
{
    if (!string.IsNullOrWhiteSpace(allowedOriginsRaw))
    {
        var origins = allowedOriginsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
    }
    else if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
    {
        p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    }
    else
    {
        // Production without explicit AllowedOrigins defaults to same-origin only (Nginx reverse proxy)
        p.WithOrigins("https://localhost").AllowAnyHeader().AllowAnyMethod();
    }
}));

var app = builder.Build();

// Explicit CLI modes: --migrate, --seed, and --create-admin (NEVER resets DB automatically on startup!)
if (args.Contains("--migrate") || args.Contains("--seed") || args.Contains("--create-admin"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
    var clock = scope.ServiceProvider.GetRequiredService<IClock>();

    await B1SchemaMigrator.ApplyMigrationsAsync(db);
    Console.WriteLine("Migrations applied cleanly.");

    if (args.Contains("--create-admin"))
    {
        string? ArgVal(string flag)
        {
            var idx = Array.IndexOf(args, flag);
            return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
        }
        var phone = ArgVal("--phone") ?? throw new InvalidOperationException("Missing --phone +20...");
        var pass = ArgVal("--password") ?? throw new InvalidOperationException("Missing --password ...");
        var name = ArgVal("--name") ?? "مدير النظام";

        var fac = await db.Facilities.FirstOrDefaultAsync();
        if (fac == null)
        {
            fac = new Facility { Id = Guid.NewGuid(), Name = "مجمع حمامات السباحة", TimeZone = "Africa/Cairo", LockTick = 1 };
            db.Facilities.Add(fac);
            await db.SaveChangesAsync();
        }
        var existing = await db.Accounts.FirstOrDefaultAsync(a => a.PhoneE164 == phone);
        if (existing != null)
        {
            existing.PasswordHash = AuthService.HashPassword(pass);
            existing.Role = "admin";
            existing.IsActive = true;
            existing.DisplayName = name;
            await db.SaveChangesAsync();
            Console.WriteLine($"Updated admin account for {phone}.");
        }
        else
        {
            var accId = Guid.NewGuid();
            db.Accounts.Add(new Account
            {
                Id = accId,
                FacilityId = fac.Id,
                PhoneE164 = phone,
                DisplayName = name,
                Role = "admin",
                IsActive = true,
                PasswordHash = AuthService.HashPassword(pass),
            });
            db.ViewerRevisions.Add(new ViewerRevision { AccountId = accId, Revision = 1, UpdatedAt = clock.UtcNow });
            await db.SaveChangesAsync();
            Console.WriteLine($"Created production admin account for {phone}.");
        }
    }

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
app.UseRateLimiter();

app.MapGet("/health", async (JadwalakDbContext db, CancellationToken ct) =>
{
    var canConnect = await db.Database.CanConnectAsync(ct);
    return canConnect
        ? Results.Ok(new { status = "ok", database = "ok", version = "1.0.0" })
        : Results.Problem("Database unavailable", statusCode: 503);
});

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

// 1b. POST /v1/auth/login (Direct phone + password login — no OTP required for pilot)
v1.MapPost("/auth/login", async (PasswordLoginDto body, AuthService auth, CancellationToken ct) =>
    Results.Ok(await auth.LoginWithPasswordAsync(body, ct)))
    .RequireRateLimiting("auth")
    .WithName("login")
    .Produces<SessionDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(422)
    .Produces<ProblemDto>(429);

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
    return Results.Ok(new IdentityDto(
        AccountId: account.Id,
        DisplayName: account.DisplayName,
        Role: account.Role,
        Zone: facility.TimeZone,
        EmployeeId: account.EmployeeId));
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

// ============================================================================
// B2 ENDPOINTS — Team, Accounts, Qualifications, Locations, Shift Templates,
// Periods, Batch Changes (Preview + Apply), Publish, Lock, Candidates, Coverage
// ============================================================================

static Guid? TryReadIdempotencyKey(HttpContext ctx)
{
    var raw = ctx.Request.Headers["Idempotency-Key"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(raw)) return null;
    if (!Guid.TryParse(raw, out var key))
        throw new ApiProblemException(400, "INVALID_INPUT", "ترويسة Idempotency-Key يجب أن تكون بصيغة UUID صحيحة.");
    return key;
}

// B2-1. Employees
v1.MapGet("/employees", async (HttpContext ctx, string? search, Guid? locationId, bool? activeOnly, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListEmployeesAsync(account, search, locationId, activeOnly, ct));
})
    .WithName("listEmployees")
    .Produces<EmployeesListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/employees", async (HttpContext ctx, CreateEmployeeDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateEmployeeAsync(account, body, ctx.TraceIdentifier, ct));
})
    .WithName("createEmployee")
    .Produces<EmployeeDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/employees/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetEmployeeAsync(account, id, ct));
})
    .WithName("getEmployee")
    .Produces<EmployeeDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPatch("/employees/{id:guid}", async (HttpContext ctx, Guid id, UpdateEmployeeDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpdateEmployeeAsync(account, id, body, ctx.TraceIdentifier, ct));
})
    .WithName("updateEmployee")
    .Produces<EmployeeDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

v1.MapPost("/employees/{id:guid}/impact", async (HttpContext ctx, Guid id, ImpactPreviewRequestDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PreviewEmployeeImpactAsync(account, id, body, ct));
})
    .WithName("previewEmployeeImpact")
    .Produces<ImpactPreviewDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPut("/employees/{id:guid}/qualifications", async (HttpContext ctx, Guid id, UpsertQualificationDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpsertQualificationAsync(account, id, body, ctx.TraceIdentifier, ct));
})
    .WithName("upsertQualification")
    .Produces<EmployeeDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

// B2-2. Accounts
v1.MapGet("/accounts", async (HttpContext ctx, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListAccountsAsync(account, ct));
})
    .WithName("listAccounts")
    .Produces<AccountsListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/accounts", async (HttpContext ctx, CreateAccountDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateAccountAsync(account, body, ctx.TraceIdentifier, ct));
})
    .WithName("createAccount")
    .Produces<AccountDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPatch("/accounts/{id:guid}", async (HttpContext ctx, Guid id, UpdateAccountDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpdateAccountAsync(account, id, body, ctx.TraceIdentifier, ct));
})
    .WithName("updateAccount")
    .Produces<AccountDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/accounts/{id:guid}/revoke-sessions", async (HttpContext ctx, Guid id, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    await svc.RevokeAccountSessionsAsync(account, id, ctx.TraceIdentifier, ct);
    return Results.NoContent();
})
    .WithName("revokeAccountSessions")
    .Produces(204)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// B2-3. Locations & Shift Templates
v1.MapGet("/locations", async (HttpContext ctx, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListLocationsAsync(account, ct));
})
    .WithName("listLocations")
    .Produces<LocationsListDto>(200)
    .Produces<ProblemDto>(401);

v1.MapPost("/locations", async (HttpContext ctx, CreateLocationDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateLocationAsync(account, body, ctx.TraceIdentifier, ct));
})
    .WithName("createLocation")
    .Produces<LocationDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(422);

v1.MapPatch("/locations/{id:guid}", async (HttpContext ctx, Guid id, UpdateLocationDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpdateLocationAsync(account, id, body, ctx.TraceIdentifier, ct));
})
    .WithName("updateLocation")
    .Produces<LocationDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

v1.MapGet("/shift-templates", async (HttpContext ctx, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListShiftTemplatesAsync(account, ct));
})
    .WithName("listShiftTemplates")
    .Produces<ShiftTemplatesListDto>(200)
    .Produces<ProblemDto>(401);

v1.MapPost("/shift-templates", async (HttpContext ctx, CreateShiftTemplateDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateShiftTemplateAsync(account, body, ctx.TraceIdentifier, ct));
})
    .WithName("createShiftTemplate")
    .Produces<ShiftTemplateDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(422);

v1.MapPatch("/shift-templates/{id:guid}", async (HttpContext ctx, Guid id, UpdateShiftTemplateDto body, AuthService auth, TeamAndSetupService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpdateShiftTemplateAsync(account, id, body, ctx.TraceIdentifier, ct));
})
    .WithName("updateShiftTemplate")
    .Produces<ShiftTemplateDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

// B2-4. Periods, Changes, Publish, Lock, Candidates, Coverage
v1.MapGet("/periods", async (HttpContext ctx, string? status, DateOnly? from, DateOnly? to, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListPeriodsAsync(account, status, from, to, ct));
})
    .WithName("listPeriods")
    .Produces<PeriodsListDto>(200)
    .Produces<ProblemDto>(401);

v1.MapPost("/periods", async (HttpContext ctx, CreatePeriodDto body, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreatePeriodAsync(account, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("createPeriod")
    .Produces<PeriodSummaryDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/periods/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetPeriodDetailAsync(account, id, ct));
})
    .WithName("getPeriod")
    .Produces<PeriodDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/periods/{id:guid}/changes", async (HttpContext ctx, Guid id, PeriodChangesRequestDto body, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var key = TryReadIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ApplyPeriodChangesAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("applyPeriodChanges")
    .Produces<PeriodChangeResultDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/periods/{id:guid}/publish", async (HttpContext ctx, Guid id, PublishPeriodRequestDto body, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PublishPeriodAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("publishPeriod")
    .Produces<PeriodSummaryDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/periods/{id:guid}/lock", async (HttpContext ctx, Guid id, LockPeriodRequestDto body, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.LockPeriodAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("lockPeriod")
    .Produces<PeriodSummaryDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/periods/{id:guid}/candidates", async (HttpContext ctx, Guid id, Guid locationId, DateTimeOffset startAt, DateTimeOffset endAt, Guid? excludeAssignmentId, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetPeriodCandidatesAsync(account, id, locationId, startAt, endAt, excludeAssignmentId, ct));
})
    .WithName("getPeriodCandidates")
    .Produces<PeriodCandidatesResponseDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

v1.MapGet("/coverage", async (HttpContext ctx, Guid periodId, DateOnly? date, Guid? locationId, AuthService auth, PeriodManagementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetCoverageReportAsync(account, periodId, date, locationId, ct));
})
    .WithName("getCoverage")
    .Produces<CoverageReportDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// ============================================================================
// B3 ENDPOINTS (12) — Daily Quotas, Leave Calendar, Leave Lifecycle,
// Impact Preview, Atomic Replacement Decision, Cancel & Approved Reversals
// ============================================================================

v1.MapGet("/quotas", async (HttpContext ctx, DateOnly? from, DateOnly? to, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListQuotasAsync(account, from, to, ct));
})
    .WithName("listQuotas")
    .Produces<QuotasListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/quotas", async (HttpContext ctx, CreateQuotaDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateQuotaAsync(account, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("createQuota")
    .Produces<QuotaDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPut("/quotas/{id:guid}", async (HttpContext ctx, Guid id, UpdateQuotaDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.UpdateQuotaAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("updateQuota")
    .Produces<QuotaDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/me/leave-calendar", async (HttpContext ctx, DateOnly from, DateOnly to, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetMyLeaveCalendarAsync(account, from, to, ct));
})
    .WithName("myLeaveCalendar")
    .Produces<LeaveCalendarDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(422);

v1.MapPost("/leaves", async (HttpContext ctx, CreateLeaveDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateLeaveAsync(account, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("createLeave")
    .Produces<LeaveRequestDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/leaves", async (HttpContext ctx, string scope, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListLeavesAsync(account, scope, ct));
})
    .WithName("listLeaves")
    .Produces<LeaveRequestsListDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapGet("/leaves/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetLeaveAsync(account, id, ct));
})
    .WithName("getLeave")
    .Produces<LeaveRequestDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/leaves/{id:guid}/preview", async (HttpContext ctx, Guid id, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PreviewLeaveAsync(account, id, ct));
})
    .WithName("previewLeave")
    .Produces<LeavePreviewDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/leaves/{id:guid}/decision", async (HttpContext ctx, Guid id, DecideLeaveDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.DecideLeaveAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("decideLeave")
    .Produces<LeaveRequestDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/leaves/{id:guid}/cancel", async (HttpContext ctx, Guid id, CancelLeaveDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CancelLeaveAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("cancelLeave")
    .Produces<LeaveRequestDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409);

v1.MapPost("/leaves/{id:guid}/reversal", async (HttpContext ctx, Guid id, RequestReversalDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.RequestReversalAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("requestLeaveReversal")
    .Produces<LeaveReversalDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/leave-reversals", async (HttpContext ctx, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListLeaveReversalsAsync(account, ct));
})
    .WithName("listLeaveReversals")
    .Produces<LeaveReversalsListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/leave-reversals/{id:guid}/decision", async (HttpContext ctx, Guid id, DecideReversalDto body, AuthService auth, LeaveAndQuotaService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.DecideReversalAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("decideLeaveReversal")
    .Produces<LeaveReversalDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

// ============================================================================
// B4 ENDPOINTS (16) — Attendance, Corrections, Operational Coverage Incidents,
// Replacements & Arrival Confirmation, Targeted Announcements & Read Receipts
// ============================================================================

v1.MapGet("/attendance", async (HttpContext ctx, DateOnly date, Guid? locationId, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetAttendanceDayAsync(account, date, locationId, ct));
})
    .WithName("listAttendance")
    .Produces<AttendanceDayReportDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPut("/attendance/{intervalId:guid}", async (HttpContext ctx, Guid intervalId, RecordAttendanceDto body, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.RecordAttendanceAsync(account, intervalId, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("recordAttendance")
    .Produces<AttendanceMutationResultDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/attendance/{intervalId:guid}/corrections", async (HttpContext ctx, Guid intervalId, CorrectAttendanceDto body, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CorrectAttendanceAsync(account, intervalId, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("correctAttendance")
    .Produces<AttendanceMutationResultDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/incidents", async (HttpContext ctx, DateOnly? date, string? status, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListIncidentsAsync(account, date, status, ct));
})
    .WithName("listIncidents")
    .Produces<IncidentsListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapGet("/incidents/{id:guid}/candidates", async (HttpContext ctx, Guid id, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetIncidentCandidatesAsync(account, id, ct));
})
    .WithName("getIncidentCandidates")
    .Produces<IncidentCandidatesResponseDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/incidents/{id:guid}/preview", async (HttpContext ctx, Guid id, IncidentAssignRequestDto body, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PreviewIncidentAssignmentAsync(account, id, body, ct));
})
    .WithName("previewIncidentAssignment")
    .Produces<IncidentAssignPreviewDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/incidents/{id:guid}/assign", async (HttpContext ctx, Guid id, IncidentAssignRequestDto body, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.AssignIncidentReplacementAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("assignIncidentReplacement")
    .Produces<IncidentDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/incidents/{id:guid}/escalate", async (HttpContext ctx, Guid id, IncidentEscalateDto body, AuthService auth, AttendanceAndIncidentService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.EscalateIncidentAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("escalateIncident")
    .Produces<IncidentDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409);

v1.MapGet("/announcements", async (HttpContext ctx, bool? includeArchived, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ListAnnouncementsAsync(account, includeArchived == true, ct));
})
    .WithName("listAnnouncements")
    .Produces<AnnouncementsListDto>(200)
    .Produces<ProblemDto>(401);

v1.MapPost("/announcements/preview", async (HttpContext ctx, AnnouncementAudienceFilterDto body, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PreviewAudienceAsync(account, body, ct));
})
    .WithName("previewAnnouncementAudience")
    .Produces<AnnouncementAudiencePreviewDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(422);

v1.MapPost("/announcements", async (HttpContext ctx, CreateAnnouncementDto body, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateAnnouncementAsync(account, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("createAnnouncement")
    .Produces<AnnouncementDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/announcements/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetAnnouncementAsync(account, id, ct));
})
    .WithName("getAnnouncement")
    .Produces<AnnouncementDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/announcements/{id:guid}/read", async (HttpContext ctx, Guid id, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    _ = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    await svc.MarkReadAsync(account, id, ct);
    return Results.NoContent();
})
    .WithName("readAnnouncement")
    .Produces(204)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/announcements/{id:guid}/corrections", async (HttpContext ctx, Guid id, CreateAnnouncementCorrectionDto body, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateCorrectionAsync(account, id, body, key, ctx.TraceIdentifier, ct));
})
    .WithName("createAnnouncementCorrection")
    .Produces<AnnouncementDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(422);

v1.MapPost("/announcements/{id:guid}/pin", async (HttpContext ctx, Guid id, PinAnnouncementDto body, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PinAnnouncementAsync(account, id, body, ct));
})
    .WithName("pinAnnouncement")
    .Produces<AnnouncementDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPost("/announcements/{id:guid}/archive", async (HttpContext ctx, Guid id, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.ArchiveAnnouncementAsync(account, id, ct));
})
    .WithName("archiveAnnouncement")
    .Produces<AnnouncementDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapGet("/announcements/{id:guid}/recipients", async (HttpContext ctx, Guid id, AuthService auth, AnnouncementService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetRecipientsAsync(account, id, ct));
})
    .WithName("getAnnouncementRecipients")
    .Produces<AnnouncementRecipientsDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// ============================================================================
// B5A — Real XLSX Import (5 operations)
// ============================================================================

v1.MapPost("/imports", async (HttpContext ctx, CreateImportRequestDto body, AuthService auth, ExcelImportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreatePreviewBatchAsync(account, body, ct));
})
    .WithName("createImport")
    .Produces<ImportBatchDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapGet("/imports/{id:guid}", async (HttpContext ctx, Guid id, AuthService auth, ExcelImportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetBatchAsync(account, id, ct));
})
    .WithName("getImport")
    .Produces<ImportBatchDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapPatch("/imports/{id:guid}/resolutions", async (HttpContext ctx, Guid id, PatchImportResolutionsDto body, AuthService auth, ExcelImportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.PatchResolutionsAsync(account, id, body, ct));
})
    .WithName("patchImportResolutions")
    .Produces<ImportBatchDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/imports/{id:guid}/commit", async (HttpContext ctx, Guid id, CommitImportDto body, AuthService auth, ExcelImportService svc, CancellationToken ct) =>
{
    var key = RequireIdempotencyKey(ctx);
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CommitBatchAsync(account, id, body, key, ct));
})
    .WithName("commitImport")
    .Produces<ImportBatchDetailDto>(200)
    .Produces<ProblemDto>(400)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409)
    .Produces<ProblemDto>(422);

v1.MapPost("/imports/{id:guid}/cancel", async (HttpContext ctx, Guid id, AuthService auth, ExcelImportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CancelBatchAsync(account, id, ct));
})
    .WithName("cancelImport")
    .Produces<ImportBatchDetailDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404)
    .Produces<ProblemDto>(409);

// ============================================================================
// B5B — Operational Reports, Real XLSX Export & Reconciliation (5 operations)
// ============================================================================

v1.MapGet("/reports/summary", async (
    HttpContext ctx,
    string? from,
    string? to,
    Guid? locationId,
    Guid? employeeId,
    Guid? periodId,
    AuthService auth,
    ReportsAndExportService svc,
    IClock clock,
    CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    var todayCairo = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, CoverageEngine.CairoTimeZone).DateTime);
    var fromDate = !string.IsNullOrWhiteSpace(from) && DateOnly.TryParse(from, out var f) ? f : todayCairo.AddDays(-15);
    var toDate = !string.IsNullOrWhiteSpace(to) && DateOnly.TryParse(to, out var t) ? t : todayCairo.AddDays(30);
    return Results.Ok(await svc.GetSummaryAsync(account, fromDate, toDate, locationId, employeeId, periodId, ct));
})
    .WithName("getReportSummary")
    .Produces<ReportSummaryDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapGet("/reports/details", async (
    HttpContext ctx,
    string? from,
    string? to,
    string? category,
    Guid? locationId,
    Guid? employeeId,
    int? page,
    int? pageSize,
    AuthService auth,
    ReportsAndExportService svc,
    IClock clock,
    CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    var todayCairo = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.UtcNow, CoverageEngine.CairoTimeZone).DateTime);
    var fromDate = !string.IsNullOrWhiteSpace(from) && DateOnly.TryParse(from, out var f) ? f : todayCairo.AddDays(-15);
    var toDate = !string.IsNullOrWhiteSpace(to) && DateOnly.TryParse(to, out var t) ? t : todayCairo.AddDays(30);
    return Results.Ok(await svc.GetDetailsAsync(account, fromDate, toDate, category, locationId, employeeId, page ?? 1, pageSize ?? 50, ct));
})
    .WithName("getReportDetails")
    .Produces<ReportDetailsPageDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

v1.MapPost("/exports", async (HttpContext ctx, CreateExportRequestDto body, AuthService auth, ReportsAndExportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.CreateExportAsync(account, body, ct));
})
    .WithName("createExport")
    .Produces<ExportJobDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapGet("/exports/{id:guid}/file", async (HttpContext ctx, Guid id, AuthService auth, ReportsAndExportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    var (bytes, fileName) = await svc.DownloadExportFileAsync(account, id, ct);
    return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
})
    .WithName("downloadExportFile")
    .Produces(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

v1.MapGet("/exports/{id:guid}/reconciliation", async (HttpContext ctx, Guid id, AuthService auth, ReportsAndExportService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetReconciliationAsync(account, id, ct));
})
    .WithName("getExportReconciliation")
    .Produces<ExportReconciliationDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403)
    .Produces<ProblemDto>(404);

// ============================================================================
// B5C — Local Outbox Delivery Engine Status (1 operation)
// ============================================================================

v1.MapGet("/notifications/delivery-status", async (HttpContext ctx, AuthService auth, DeliveryEngineService svc, CancellationToken ct) =>
{
    var (account, _, _) = await auth.AuthenticateBearerAsync(ctx.Request.Headers.Authorization, ct);
    return Results.Ok(await svc.GetDeliveryStatusAsync(account, ct));
})
    .WithName("getDeliveryStatus")
    .Produces<DeliveryStatusListDto>(200)
    .Produces<ProblemDto>(401)
    .Produces<ProblemDto>(403);

app.Run();

public partial class Program;
