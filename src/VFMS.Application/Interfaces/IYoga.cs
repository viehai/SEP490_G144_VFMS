using VFMS.Contracts.Common;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;

namespace VFMS.Application.Interfaces;

public interface IYogaRepository : IAuditedRepository
{
    Task<int?> GetDefaultGymIdAsync(CancellationToken cancellationToken = default);

    // Studios
    Task<IReadOnlyList<YogaStudio>> GetStudiosAsync(bool includeInactive, CancellationToken cancellationToken = default);
    Task<YogaStudio?> GetStudioAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> StudioNameExistsAsync(int gymId, string name, int? excludingId, CancellationToken cancellationToken = default);
    /// <summary>Largest MaxParticipants among classes with upcoming sessions in the studio (0 if none).</summary>
    Task<int> GetLargestClassUsingStudioAsync(int studioId, DateOnly fromDate, CancellationToken cancellationToken = default);
    Task<bool> StudioHasFutureSessionsAsync(int studioId, DateOnly fromDate, CancellationToken cancellationToken = default);

    // Class types
    Task<IReadOnlyList<YogaClassType>> GetClassTypesAsync(CancellationToken cancellationToken = default);
    Task<YogaClassType?> GetClassTypeAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> ClassTypeNameExistsAsync(string name, int? excludingId, CancellationToken cancellationToken = default);

    // Classes
    Task<IReadOnlyList<YogaClass>> GetClassesAsync(CancellationToken cancellationToken = default);
    /// <summary>Class with type, instructor, sessions (with waitlists) and bookings loaded.</summary>
    Task<YogaClass?> GetClassAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Open/Full classes whose registration deadline is at or before nowUtc, tracked and loaded like GetClassAsync.</summary>
    Task<IReadOnlyList<YogaClass>> GetClassesPastDeadlineAsync(DateTime nowUtc, CancellationToken cancellationToken = default);
    /// <summary>Earliest registration deadline after nowUtc among Open/Full classes, or null.</summary>
    Task<DateTime?> GetNextRegistrationDeadlineAsync(DateTime nowUtc, CancellationToken cancellationToken = default);
    /// <summary>Cancelled classes the instructor leads or teaches a session of, still within their dates.</summary>
    /// <summary>Every run of a class (GBR-149): the first run and the classes reopened from it, untracked.</summary>
    Task<IReadOnlyList<YogaClass>> GetClassRunsAsync(int rootClassId, CancellationToken cancellationToken = default);
    /// <summary>Exclusive lock on a class and its runs until the current transaction ends (one reopen at a time).</summary>
    Task LockClassRunsAsync(int rootClassId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<YogaClass>> GetCancelledClassesForInstructorAsync(string instructorUserId, DateOnly today, CancellationToken cancellationToken = default);

    // Sessions
    /// <summary>Session with class (type, instructor), studio and bookings loaded.</summary>
    Task<YogaClassSchedule?> GetSessionAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Non-cancelled sessions on a date, for overlap checks (GBR-74, GBR-75).</summary>
    Task<IReadOnlyList<YogaClassSchedule>> GetActiveSessionsOnDateAsync(DateOnly date, CancellationToken cancellationToken = default);
    /// <summary>PT sessions the user trains in as a client on a date: a Yoga Instructor cannot teach while training with a PT.</summary>
    Task<IReadOnlyList<PTSession>> GetLearningPtSessionsOnDateAsync(string userId, DateOnly date, DateTime now,
        CancellationToken cancellationToken = default);
    /// <summary>Confirmed participants who teach or learn PT during the proposed class session.</summary>
    Task<int> CountBookedMembersWithPtConflictAsync(int classId, DateOnly date, TimeOnly start, TimeOnly end,
        DateTime now, CancellationToken cancellationToken = default);
    /// <summary>Exclusive lock on one date's timetable until the current transaction ends (GBR-74/75 check-then-insert).</summary>
    Task LockScheduleDateAsync(DateOnly date, CancellationToken cancellationToken = default);
    /// <summary>Sessions in a date range with class, studio and bookings loaded.</summary>
    Task<IReadOnlyList<YogaClassSchedule>> GetSessionsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    /// <summary>Average rating and review count per class (GBR-148); classes without reviews are left out.</summary>
    Task<IReadOnlyDictionary<int, (double Average, int Count)>> GetClassRatingsAsync(IReadOnlyCollection<int> classIds, CancellationToken cancellationToken = default);

    // Users
    Task<IReadOnlyList<ApplicationUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);
    Task<bool> UserHasRoleAsync(string userId, string roleName, CancellationToken cancellationToken = default);
}

/// <summary>UC-34 Manage Yoga Studios.</summary>
public interface IYogaStudioService
{
    Task<Result<IReadOnlyList<YogaStudioResponse>>> GetStudiosAsync(bool includeInactive, CancellationToken cancellationToken = default);
    Task<Result<YogaStudioResponse>> CreateAsync(YogaStudioRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaStudioResponse>> UpdateAsync(int id, YogaStudioRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaStudioResponse>> SetActiveAsync(int id, bool isActive, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
}

/// <summary>UC-35 Manage Yoga Classes, UC-36 Manage Yoga Class Schedules, UC-37 View Yoga Schedule, UC-41 View Assigned Yoga Classes.</summary>
public interface IYogaClassService
{
    // Class types
    Task<Result<IReadOnlyList<YogaClassTypeResponse>>> GetClassTypesAsync(CancellationToken cancellationToken = default);
    Task<Result<YogaClassTypeResponse>> CreateClassTypeAsync(YogaClassTypeRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaClassTypeResponse>> UpdateClassTypeAsync(int id, YogaClassTypeRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);

    // Classes
    Task<Result<IReadOnlyList<YogaInstructorResponse>>> GetInstructorsAsync(CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<YogaClassResponse>>> GetClassesAsync(CancellationToken cancellationToken = default);
    Task<Result<YogaClassResponse>> GetClassAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<YogaClassResponse>> CreateClassAsync(YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaClassResponse>> UpdateClassAsync(int id, YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaClassResponse>> PublishClassAsync(int id, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    /// <summary>GBR-149: creates a Draft copy of a completed class as its next run, from the Manager's reviewed form.</summary>
    Task<Result<YogaClassResponse>> ReopenClassAsync(int id, YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaClassResponse>> CancelClassAsync(int id, CancelYogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    /// <summary>GBR-81: cancels classes below their minimum once registration closes; returns the next deadline to check.</summary>
    Task<DateTime?> CancelUnderfilledClassesAsync(CancellationToken cancellationToken = default);
    /// <summary>GBR-146: classes the instructor teaches that were cancelled, with the reason.</summary>
    Task<Result<IReadOnlyList<MyYogaCancelledClassResponse>>> GetAssignedCancelledClassesAsync(string instructorUserId, CancellationToken cancellationToken = default);

    // Sessions
    Task<Result<IReadOnlyList<YogaSessionResponse>>> GetClassSessionsAsync(int classId, CancellationToken cancellationToken = default);
    Task<Result<YogaSessionResponse>> CreateSessionAsync(YogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaWeeklySessionsResponse>> CreateWeeklySessionsAsync(int classId, YogaWeeklySessionsRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaSessionResponse>> UpdateSessionAsync(int id, YogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<YogaSessionResponse>> CancelSessionAsync(int id, CancelYogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);

    // Views
    Task<Result<IReadOnlyList<YogaSessionResponse>>> GetPublishedScheduleAsync(YogaScheduleQuery query, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<YogaAssignedSessionResponse>>> GetAssignedSessionsAsync(string instructorUserId, YogaScheduleQuery query, CancellationToken cancellationToken = default);
}

/// <summary>Wakes the GBR-81 job when a class gets a new registration deadline (a class is published).</summary>
public interface IYogaDeadlineSignal
{
    void Changed();
}
