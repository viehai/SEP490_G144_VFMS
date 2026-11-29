using System.Data;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

public sealed class AnnouncementRepository(VfmsDbContext context) : AuditedRepositoryBase(context), IAnnouncementRepository
{
    public async Task<int?> GetGymIdAsync(string userId, CancellationToken ct) =>
        await Context.ApplicationUsers.AsNoTracking().Where(u => u.UserId == userId).Select(u => (int?)u.GymId).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<GymAnnouncement>> ListAsync(CancellationToken ct) =>
        await Context.GymAnnouncements.AsNoTracking().Include(a => a.CreatedByUser)
            .OrderByDescending(a => a.PublishedAt).ThenByDescending(a => a.Id).ToListAsync(ct);

    public Task<GymAnnouncement?> GetAsync(int id, CancellationToken ct) =>
        Context.GymAnnouncements.Include(a => a.CreatedByUser).SingleOrDefaultAsync(a => a.Id == id, ct);

    public async Task<IReadOnlyList<GymAnnouncement>> ListActiveAsync(
        DateTime now, IReadOnlyCollection<AnnouncementAudience> audiences, CancellationToken ct) =>
        await Context.GymAnnouncements.AsNoTracking().Include(a => a.CreatedByUser)
            .Where(a => a.Status == AnnouncementStatus.Published && a.ExpiresAt > now && audiences.Contains(a.TargetAudience))
            .OrderByDescending(a => a.IsPinned).ThenByDescending(a => a.PublishedAt).ThenByDescending(a => a.Id).ToListAsync(ct);

    public Task<int> CountActivePinnedAsync(int? excludingId, DateTime now, CancellationToken ct) =>
        Context.GymAnnouncements.CountAsync(a => a.IsPinned && a.Status == AnnouncementStatus.Published &&
            a.ExpiresAt > now && (excludingId == null || a.Id != excludingId), ct);

    public Task<int> ExpireAsync(DateTime now, CancellationToken ct) =>
        Context.GymAnnouncements.Where(a => a.Status == AnnouncementStatus.Published && a.ExpiresAt <= now)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.Status, AnnouncementStatus.Expired)
                .SetProperty(a => a.IsActive, false).SetProperty(a => a.UpdatedAt, now), ct);

    public async Task ExecuteInSerializableTransactionAsync(Func<Task> work, CancellationToken ct)
    {
        await using var transaction = await Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await work();
        await transaction.CommitAsync(ct);
    }
}
