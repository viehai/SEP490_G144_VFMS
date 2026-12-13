using System.Data;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

// A booking, a timetable change and a PT checkout must observe each other's reserved slots.
public abstract class YogaScheduleRepositoryBase(VfmsDbContext context) : AuditedRepositoryBase(context)
{
    public override async Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken cancellationToken = default)
    {
        if (Context.Database.CurrentTransaction is not null)
        {
            await work();
            return;
        }
        // Match PT booking isolation so a concurrent PT checkout cannot invalidate this schedule check.
        await using var transaction = await Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await work();
        await transaction.CommitAsync(cancellationToken);
    }
}

public sealed class YogaBookingRepository : YogaScheduleRepositoryBase, IYogaBookingRepository
{
    public YogaBookingRepository(VfmsDbContext context) : base(context) { }

    public async Task<IReadOnlyList<PTSession>> GetMemberPtSessionsAsync(string userId, DateOnly from, DateOnly through,
        DateTime now, CancellationToken cancellationToken = default) =>
        await Context.PTSessions.AsNoTracking().Where(PersonalTrainingRules.OccupiesTime(now))
            // A PT trainer who learns yoga is busy while teaching too.
            .Where(s => (s.PTPurchase.MemberUserId == userId || s.PTUserId == userId) && s.SessionDate >= from && s.SessionDate <= through)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<YogaClassSchedule>> GetUpcomingSessionsAsync(DateOnly from, CancellationToken cancellationToken = default) =>
        await Context.YogaClassSchedules.AsNoTracking()
            .Where(s => s.ScheduledDate >= from && (s.ScheduleStatus == YogaScheduleStatus.Scheduled || s.ScheduleStatus == YogaScheduleStatus.Ongoing) &&
                (s.YogaClass.ClassStatus == YogaClassStatus.Open || s.YogaClass.ClassStatus == YogaClassStatus.Full))
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveInstructorAsync(string userId, CancellationToken cancellationToken = default) =>
        Context.ApplicationUsers.Where(YogaClassRules.ActiveInstructor).AnyAsync(u => u.UserId == userId, cancellationToken);

    public Task<YogaClass?> GetClassAsync(int classId, CancellationToken cancellationToken = default) =>
        Context.YogaClasses
            .Include(c => c.Schedules).ThenInclude(s => s.YogaStudio)
            .Include(c => c.Bookings)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == classId, cancellationToken);

    public Task LockClassAsync(int classId, CancellationToken cancellationToken = default) =>
        AppLockAsync($"yoga-class-{classId}", "This class is busy. Please try again.", cancellationToken);

    public async Task<IReadOnlyList<MemberMembership>> GetMembershipsAsync(string userId, CancellationToken cancellationToken = default) =>
        await Context.MemberMemberships.AsNoTracking().Include(m => m.PackageComponent)
            .Where(m => m.MemberUserId == userId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DateTime>> GetNoShowTimesAsync(string userId, DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        await Context.YogaAttendances
            .Where(a => a.MemberUserId == userId && a.AttendanceStatus == YogaAttendanceStatus.NoShow && a.RecordedAt >= sinceUtc)
            .Select(a => a.RecordedAt).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<YogaWaitlist>> GetWaitlistAsync(int classId, CancellationToken cancellationToken = default) =>
        await Context.YogaWaitlists
            .Where(w => w.YogaClassSchedule.YogaClassId == classId && w.WaitlistStatus == YogaWaitlistStatus.Waiting)
            .OrderBy(w => w.Position)
            .ToListAsync(cancellationToken);

    public Task<YogaBooking?> GetBookingAsync(int bookingId, CancellationToken cancellationToken = default) =>
        Context.YogaBookings.FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

    public Task<YogaClassSchedule?> GetSessionAsync(int sessionId, CancellationToken cancellationToken = default) =>
        Context.YogaClassSchedules
            .Include(s => s.YogaClass).ThenInclude(c => c.Bookings).ThenInclude(b => b.Member)
            .Include(s => s.Attendances)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

    public Task LockSessionAsync(int sessionId, CancellationToken cancellationToken = default) =>
        AppLockAsync($"yoga-session-{sessionId}", "This session's attendance is being saved. Please try again.", cancellationToken);

    public async Task<IReadOnlyList<YogaBooking>> GetMemberBookingsAsync(string userId, CancellationToken cancellationToken = default) =>
        await Context.YogaBookings.AsNoTracking()
            .Include(b => b.YogaClass).ThenInclude(c => c.Schedules).ThenInclude(s => s.YogaStudio)
            .Include(b => b.Attendances)
            .Where(b => b.MemberUserId == userId)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<YogaWaitlist>> GetMemberWaitlistAsync(string userId, CancellationToken cancellationToken = default) =>
        await Context.YogaWaitlists.AsNoTracking()
            .Include(w => w.YogaClassSchedule).ThenInclude(s => s.YogaClass)
            .Where(w => w.MemberUserId == userId && w.WaitlistStatus == YogaWaitlistStatus.Waiting)
            .ToListAsync(cancellationToken);
}
