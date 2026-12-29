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
                var deliverySvc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();

                await swapSvc.ExpireOverdueSwapsAsync(stoppingToken);
                await deliverySvc.RunScheduledRemindersAsync(stoppingToken);
                await deliverySvc.ProcessDueOutboxBatchAsync($"worker-{Environment.ProcessId}", 25, stoppingToken);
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
