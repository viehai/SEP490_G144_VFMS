using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VFMS.Application.Interfaces;

namespace VFMS.Infrastructure.Workers;

// Gym local time is UTC+7 (LockerService.LocalOffset). Daily notices run once per local day after this hour.
public sealed class LockerWorker(IServiceScopeFactory scopes, ILogger<LockerWorker> logger) : BackgroundService
{
    private const int DailyNoticeHour = 6;
    private static readonly TimeSpan LocalOffset = TimeSpan.FromHours(7);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        DateOnly? noticedOn = null;
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<ILockerService>();
                // Holds, pickup deadlines and clearances stay on the 15-second tick.
                await service.Expire(ct);
                var local = DateTime.UtcNow.Add(LocalOffset);
                if (local.Hour >= DailyNoticeHour && noticedOn != DateOnly.FromDateTime(local))
                {
                    await service.RunDailyNotices(ct);
                    noticedOn = DateOnly.FromDateTime(local);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Locker background job will retry. Error type: {ErrorType}", ex.GetType().Name);
            }
        }
    }
}
