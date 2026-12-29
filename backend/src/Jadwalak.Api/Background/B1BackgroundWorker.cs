using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Jadwalak.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Background;

/// <summary>
/// In-process background worker (Section 4 & Section 8):
/// - Expires overdue open swaps and releases holds.
/// - Drains pending outbox_event rows via dev delivery adapter without holding truth in memory.
/// </summary>
public sealed class B1BackgroundWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<B1BackgroundWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var swapSvc = scope.ServiceProvider.GetRequiredService<SwapAndScheduleService>();
                var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
                var clock = scope.ServiceProvider.GetRequiredService<IClock>();

                await swapSvc.ExpireOverdueSwapsAsync(stoppingToken);

                var due = await db.OutboxEvents
                    .Where(e => e.State == "pending" && e.NextAttemptAt <= clock.UtcNow)
                    .OrderBy(e => e.CreatedAt)
                    .Take(25)
                    .ToListAsync(stoppingToken);

                foreach (var ev in due)
                {
                    ev.Attempts += 1;
                    ev.State = "delivered"; // Dev adapter records delivery without external SMS
                }
                if (due.Count > 0)
                    await db.SaveChangesAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "B1 background worker iteration error");
            }
        }
    }
}
