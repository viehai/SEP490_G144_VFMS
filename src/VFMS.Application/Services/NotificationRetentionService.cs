using VFMS.Application.Interfaces;

namespace VFMS.Application.Services;

public sealed class NotificationRetentionService(INotificationRetentionRepository repository, TimeProvider clock)
    : INotificationRetentionService
{
    public const int RetentionDays = 90;

    // shortcut: notifications have no pin flag yet, so every read record past 90 days is archived; add the pin check when a pin is introduced.
    public Task<int> ArchiveAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return repository.ArchiveReadBeforeAsync(now.AddDays(-RetentionDays), now, ct);
    }
}
