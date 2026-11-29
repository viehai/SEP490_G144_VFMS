using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VFMS.Application.Interfaces;

namespace VFMS.Infrastructure.Workers;

/// <summary>Lets the deadline worker know a class was published, so it re-reads the next registration deadline.</summary>
public sealed class YogaDeadlineSignal : IYogaDeadlineSignal
{
    private readonly SemaphoreSlim _changed = new(0, 1);

    public void Changed()
    {
        if (_changed.CurrentCount == 0)
            try { _changed.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Waits until <paramref name="delay"/> passes or a class is published, whichever comes first.</summary>
    public Task WaitAsync(TimeSpan delay, CancellationToken ct) => _changed.WaitAsync(delay, ct);
}

/// <summary>
/// GBR-81: cancels a published yoga class whose registration closes below its minimum number of members.
/// No polling: it sleeps until the next registration deadline (or until a class is published) and checks then.
/// On start it also catches up on deadlines that passed while the app was down.
/// </summary>
public sealed class YogaClassDeadlineWorker(
    IServiceScopeFactory scopes, YogaDeadlineSignal signal, TimeProvider clock, ILogger<YogaClassDeadlineWorker> logger) : BackgroundService
{
    /// <summary>Longest single sleep; Task.Delay can't wait more than about 49 days, and a daily re-check is cheap.</summary>
    private static readonly TimeSpan MaxSleep = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryAfterError = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var sleep = MaxSleep;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var next = await scope.ServiceProvider.GetRequiredService<IYogaClassService>().CancelUnderfilledClassesAsync(ct);
                if (next is { } deadline)
                {
                    var untilDeadline = DateTime.SpecifyKind(deadline, DateTimeKind.Utc) - clock.GetUtcNow().UtcDateTime;
                    sleep = untilDeadline <= TimeSpan.Zero ? TimeSpan.Zero : untilDeadline < MaxSleep ? untilDeadline : MaxSleep;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Yoga class deadline check will retry. Error type: {ErrorType}", ex.GetType().Name);
                sleep = RetryAfterError;
            }

            try { await signal.WaitAsync(sleep, ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}
