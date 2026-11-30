using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VFMS.Domain.Entities;

namespace VFMS.API.Realtime;

/// <summary>
/// Pings clients after a save commits, so every write path (services and workers alike) updates open pages
/// without a reload. Nothing is sent when the save fails.
/// </summary>
public sealed class RealtimeChangeInterceptor(IHubContext<RealtimeHub> hub) : SaveChangesInterceptor
{
    private readonly HashSet<string> _recipients = [];
    private bool _announcementsChanged;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Collect(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Collect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        _ = PublishAsync();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await PublishAsync();
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _recipients.Clear();
        _announcementsChanged = false;
    }

    private void Collect(DbContext? context)
    {
        if (context is null) return;
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is Notification notification && entry.State is EntityState.Added or EntityState.Modified)
                _recipients.Add(notification.RecipientUserId);
            else if (entry.Entity is GymAnnouncement && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                _announcementsChanged = true;
        }
    }

    private async Task PublishAsync()
    {
        var recipients = _recipients.ToArray();
        var announcements = _announcementsChanged;
        _recipients.Clear();
        _announcementsChanged = false;
        try
        {
            if (recipients.Length > 0) await hub.Clients.Users(recipients).SendAsync("NotificationsChanged");
            if (announcements) await hub.Clients.All.SendAsync("AnnouncementsChanged");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The save already committed; a dropped ping only delays a refresh, so it must not fail the request.
        }
    }
}
