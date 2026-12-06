using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VFMS.Application.Interfaces;

namespace VFMS.Infrastructure.Workers;

/// <summary>
/// Hourly job that cancels Gym Pickup supplement orders nobody collected within the gym's pickup hold,
/// so the stock they hold goes back on sale and the customer is told why.
/// </summary>
public sealed class SupplementPickupWorker(IServiceScopeFactory scopes, ILogger<SupplementPickupWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var cancelled = await scope.ServiceProvider.GetRequiredService<ISupplementOrderService>()
                    .ExpireUncollectedAsync(DateTime.UtcNow, stoppingToken);
                if (cancelled > 0)
                    log.LogInformation("Cancelled {Count} supplement orders that were not collected in time.", cancelled);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                log.LogWarning(exception, "Supplement pickup job failed; it will retry on the next run.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
