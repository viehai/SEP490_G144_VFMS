using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

/// <summary>Yoga class reviews (GBR-148).</summary>
public sealed class YogaClassReviewRepository : AuditedRepositoryBase, IYogaClassReviewRepository
{
    public YogaClassReviewRepository(VfmsDbContext context) : base(context) { }

    public Task<YogaClass?> GetClassAsync(int classId, CancellationToken cancellationToken = default) =>
        Context.YogaClasses.AsNoTracking()
            .Include(c => c.YogaClassType)
            .Include(c => c.Instructor)
            .Include(c => c.Schedules).ThenInclude(s => s.YogaStudio)
            .Include(c => c.Bookings)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == classId, cancellationToken);

    public async Task<IReadOnlyList<YogaClassReview>> GetReviewsAsync(int classId, CancellationToken cancellationToken = default) =>
        await Context.YogaClassReviews.AsNoTracking()
            .Include(r => r.Member)
            .Where(r => r.YogaClassId == classId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .ToListAsync(cancellationToken);

    public Task<YogaClassReview?> GetReviewAsync(int classId, string memberUserId, CancellationToken cancellationToken = default) =>
        Context.YogaClassReviews
            .Include(r => r.Member)
            .FirstOrDefaultAsync(r => r.YogaClassId == classId && r.MemberUserId == memberUserId, cancellationToken);

    public Task<bool> AttendedAsync(int rootClassId, string memberUserId, CancellationToken cancellationToken = default) =>
        Context.YogaAttendances.AnyAsync(a =>
            a.MemberUserId == memberUserId &&
            a.AttendanceStatus == YogaAttendanceStatus.Present &&
            (a.YogaClassSchedule.YogaClassId == rootClassId || a.YogaClassSchedule.YogaClass.OriginalClassId == rootClassId),
            cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        var ids = userIds.Where(id => !string.IsNullOrEmpty(id)).Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, string>();
        return await Context.ApplicationUsers.AsNoTracking()
            .Where(u => ids.Contains(u.UserId))
            .ToDictionaryAsync(u => u.UserId, u => u.FullName, cancellationToken);
    }

    public async Task<bool> TryAddAsync(YogaClassReview review, CancellationToken cancellationToken = default)
    {
        Context.YogaClassReviews.Add(review);
        try
        {
            await Context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            Context.Entry(review).State = EntityState.Detached;
            // A second request from the same member can win between the check and the unique index insert.
            if (await Context.YogaClassReviews.AnyAsync(
                    r => r.YogaClassId == review.YogaClassId && r.MemberUserId == review.MemberUserId, cancellationToken))
                return false;
            throw;
        }
    }

    public void Remove(YogaClassReview review) => Context.YogaClassReviews.Remove(review);

    public async Task<(IReadOnlyList<YogaClassReview> Items, int Total)> SearchAsync(
        string? search, int? rating, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = Context.YogaClassReviews.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            query = query.Where(r => r.Comment.Contains(text) || r.YogaClass.ClassName.Contains(text) || r.Member.FullName.Contains(text));
        }
        if (rating is not null)
            query = query.Where(r => r.Rating == rating.Value);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Include(r => r.YogaClass)
            .Include(r => r.Member)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }
}
