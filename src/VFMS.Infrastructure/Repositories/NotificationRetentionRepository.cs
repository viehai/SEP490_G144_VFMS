using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

public sealed class NotificationRetentionRepository(VfmsDbContext context) : INotificationRetentionRepository
{
    public Task<int> ArchiveReadBeforeAsync(DateTime cutoff, DateTime now, CancellationToken ct) =>
        context.Notifications.Where(n => n.IsRead && n.ArchivedAt == null && n.NotifiedAt < cutoff)
            .ExecuteUpdateAsync(u => u.SetProperty(n => n.ArchivedAt, now).SetProperty(n => n.UpdatedAt, now), ct);
}
