using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

public sealed class YogaRepository : YogaScheduleRepositoryBase, IYogaRepository
{
    public YogaRepository(VfmsDbContext context) : base(context) { }

    public Task<int?> GetDefaultGymIdAsync(CancellationToken cancellationToken = default) =>
        Context.Gyms.OrderBy(g => g.Id).Select(g => (int?)g.Id).FirstOrDefaultAsync(cancellationToken);

    // ── Studios ──────────────────────────────────────────────────

    public async Task<IReadOnlyList<YogaStudio>> GetStudiosAsync(bool includeInactive, CancellationToken cancellationToken = default) =>
        await Context.YogaStudios.AsNoTracking()
            .Where(s => includeInactive || s.IsActive)
            .OrderBy(s => s.FloorNumber).ThenBy(s => s.StudioName)
            .ToListAsync(cancellationToken);

    public Task<YogaStudio?> GetStudioAsync(int id, CancellationToken cancellationToken = default) =>
        Context.YogaStudios.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public Task<bool> StudioNameExistsAsync(int gymId, string name, int? excludingId, CancellationToken cancellationToken = default) =>
        Context.YogaStudios.AnyAsync(s => s.GymId == gymId && s.StudioName.ToLower() == name.ToLower() &&
                                          (excludingId == null || s.Id != excludingId), cancellationToken);

    public async Task<int> GetLargestClassUsingStudioAsync(int studioId, DateOnly fromDate, CancellationToken cancellationToken = default) =>
        await Context.YogaClassSchedules
            .Where(s => s.YogaStudioId == studioId && s.ScheduledDate >= fromDate && s.ScheduleStatus == YogaScheduleStatus.Scheduled)
            .Select(s => (int?)s.YogaClass.MaxParticipants)
            .MaxAsync(cancellationToken) ?? 0;

    public Task<bool> StudioHasFutureSessionsAsync(int studioId, DateOnly fromDate, CancellationToken cancellationToken = default) =>
        Context.YogaClassSchedules.AnyAsync(s => s.YogaStudioId == studioId && s.ScheduledDate >= fromDate &&
                                                 s.ScheduleStatus == YogaScheduleStatus.Scheduled, cancellationToken);

    // ── Class types ──────────────────────────────────────────────

    public async Task<IReadOnlyList<YogaClassType>> GetClassTypesAsync(CancellationToken cancellationToken = default) =>
        await Context.YogaClassTypes.AsNoTracking().OrderBy(t => t.TypeName).ToListAsync(cancellationToken);

    public Task<YogaClassType?> GetClassTypeAsync(int id, CancellationToken cancellationToken = default) =>
        Context.YogaClassTypes.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<bool> ClassTypeNameExistsAsync(string name, int? excludingId, CancellationToken cancellationToken = default) =>
        Context.YogaClassTypes.AnyAsync(t => t.TypeName.ToLower() == name.ToLower() && (excludingId == null || t.Id != excludingId),
            cancellationToken);

    // ── Classes ──────────────────────────────────────────────────

    public async Task<IReadOnlyList<YogaClass>> GetClassesAsync(CancellationToken cancellationToken = default) =>
        await Context.YogaClasses.AsNoTracking()
            .Include(c => c.YogaClassType)
            .Include(c => c.Instructor)
            .Include(c => c.Schedules)
            .Include(c => c.Bookings.Where(b => b.BookingStatus == YogaBookingStatus.Confirmed))   // the class status needs the count
            .AsSplitQuery()
            .OrderByDescending(c => c.StartDate).ThenBy(c => c.ClassName)
            .ToListAsync(cancellationToken);

    public Task<YogaClass?> GetClassAsync(int id, CancellationToken cancellationToken = default) =>
        ClassWithDetails().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<IReadOnlyList<YogaClass>> GetClassesPastDeadlineAsync(DateTime nowUtc, CancellationToken cancellationToken = default) =>
        await ClassWithDetails()
            .Where(c => (c.ClassStatus == YogaClassStatus.Open || c.ClassStatus == YogaClassStatus.Full) && c.RegistrationDeadline <= nowUtc)
            .ToListAsync(cancellationToken);

    public async Task<DateTime?> GetNextRegistrationDeadlineAsync(DateTime nowUtc, CancellationToken cancellationToken = default) =>
        await Context.YogaClasses
            .Where(c => (c.ClassStatus == YogaClassStatus.Open || c.ClassStatus == YogaClassStatus.Full) && c.RegistrationDeadline > nowUtc)
            .OrderBy(c => c.RegistrationDeadline)
            .Select(c => (DateTime?)c.RegistrationDeadline)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<YogaClass>> GetCancelledClassesForInstructorAsync(
        string instructorUserId, DateOnly today, CancellationToken cancellationToken = default) =>
        await Context.YogaClasses.AsNoTracking()
            .Where(c => c.ClassStatus == YogaClassStatus.Cancelled && c.EndDate >= today &&
                        (c.InstructorUserId == instructorUserId || c.Schedules.Any(s => s.InstructorUserId == instructorUserId)))
            .OrderByDescending(c => c.UpdatedAt)
            .ToListAsync(cancellationToken);

    private IQueryable<YogaClass> ClassWithDetails() =>
        Context.YogaClasses
            .Include(c => c.YogaClassType)
            .Include(c => c.Instructor)
            .Include(c => c.Schedules).ThenInclude(s => s.YogaStudio)
            .Include(c => c.Schedules).ThenInclude(s => s.Waitlists)
            .Include(c => c.Bookings)
            .AsSplitQuery();

    // ── Sessions ─────────────────────────────────────────────────

    public Task<YogaClassSchedule?> GetSessionAsync(int id, CancellationToken cancellationToken = default) =>
        Context.YogaClassSchedules
            .Include(s => s.YogaClass).ThenInclude(c => c.YogaClassType)
            .Include(s => s.YogaClass).ThenInclude(c => c.Bookings)
            .Include(s => s.YogaStudio)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<YogaClassSchedule>> GetActiveSessionsOnDateAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        await Context.YogaClassSchedules.AsNoTracking()
            .Include(s => s.YogaClass)
            .Where(s => s.ScheduledDate == date && s.ScheduleStatus != YogaScheduleStatus.Cancelled)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PTSession>> GetLearningPtSessionsOnDateAsync(string userId, DateOnly date, DateTime now,
        CancellationToken cancellationToken = default) =>
        await Context.PTSessions.AsNoTracking().Where(PersonalTrainingRules.OccupiesTime(now))
            .Where(s => s.PTPurchase.MemberUserId == userId && s.SessionDate == date).ToListAsync(cancellationToken);

    public Task<int> CountBookedMembersWithPtConflictAsync(int classId, DateOnly date, TimeOnly start, TimeOnly end,
        DateTime now, CancellationToken cancellationToken = default)
    {
        // Read bookings inside the timetable transaction, including signups after the manager opened the form.
        var occupied = Context.PTSessions.Where(PersonalTrainingRules.OccupiesTime(now))
            .Where(s => s.SessionDate == date && s.StartTime < end && start < s.EndTime);
        return Context.YogaBookings
            .Where(b => b.YogaClassId == classId && b.BookingStatus == YogaBookingStatus.Confirmed &&
                (b.StartDate == null || b.StartDate <= date) && (b.EndDate == null || b.EndDate >= date) &&
                occupied.Any(s => s.PTUserId == b.MemberUserId || s.PTPurchase.MemberUserId == b.MemberUserId))
            .Select(b => b.MemberUserId).Distinct().CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<YogaClass>> GetClassRunsAsync(int rootClassId, CancellationToken cancellationToken = default) =>
        await Context.YogaClasses.AsNoTracking()
            .Include(c => c.Schedules)
            .Where(c => c.Id == rootClassId || c.OriginalClassId == rootClassId)
            .ToListAsync(cancellationToken);

    public Task LockClassRunsAsync(int rootClassId, CancellationToken cancellationToken = default) =>
        AppLockAsync($"yoga-class-runs-{rootClassId}", "This class is being reopened. Please try again.", cancellationToken);

    public Task LockScheduleDateAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        AppLockAsync($"yoga-sessions-{date:yyyy-MM-dd}", "The yoga timetable is busy. Please try again.", cancellationToken);

    public async Task<IReadOnlyList<YogaClassSchedule>> GetSessionsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        await Context.YogaClassSchedules.AsNoTracking()
            .Include(s => s.YogaClass).ThenInclude(c => c.YogaClassType)
            .Include(s => s.YogaClass).ThenInclude(c => c.Bookings)
            .Include(s => s.YogaStudio)
            .Where(s => s.ScheduledDate >= from && s.ScheduledDate <= to)
            .OrderBy(s => s.ScheduledDate).ThenBy(s => s.StartTime)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<int, (double Average, int Count)>> GetClassRatingsAsync(
        IReadOnlyCollection<int> classIds, CancellationToken cancellationToken = default)
    {
        if (classIds.Count == 0)
            return new Dictionary<int, (double, int)>();
        var rows = await Context.YogaClassReviews.AsNoTracking()
            .Where(r => classIds.Contains(r.YogaClassId))
            .GroupBy(r => r.YogaClassId)
            .Select(g => new { ClassId = g.Key, Average = g.Average(r => (double)r.Rating), Count = g.Count() })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.ClassId, r => (r.Average, r.Count));
    }

    // ── Users ────────────────────────────────────────────────────

    public async Task<IReadOnlyList<ApplicationUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken = default) =>
        await Context.ApplicationUserRoles.AsNoTracking()
            .Where(ur => ur.Role.RoleName == roleName && ur.User.AccountStatus == AccountStatus.Active && !ur.User.IsBanned)
            .Select(ur => ur.User)
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default)
    {
        var ids = userIds.Where(id => !string.IsNullOrEmpty(id)).Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<string, string>();
        return await Context.ApplicationUsers.AsNoTracking()
            .Where(u => ids.Contains(u.UserId))
            .ToDictionaryAsync(u => u.UserId, u => u.FullName, cancellationToken);
    }
}
