namespace VFMS.Contracts.Yoga;

// ── Studios (UC-34 Manage Yoga Studios) ─────────────────────────

/// <summary>Create or update a studio. Capacity is the number of mats on the floorplan.</summary>
public sealed record YogaStudioRequest(string StudioName, int FloorNumber, int Capacity);

public sealed record YogaStudioResponse(int Id, string StudioName, int FloorNumber, int Capacity, bool IsActive);

// ── Class types & classes (UC-35 Manage Yoga Classes) ───────────

public sealed record YogaClassTypeRequest(string TypeName, string? Description = null);

public sealed record YogaClassTypeResponse(int Id, string TypeName, string? Description);

/// <summary>
/// A class offering. Difficulty: Beginner, Intermediate, Advanced.
/// RegistrationDeadline is a UTC instant; StartDate/EndDate are gym-local dates.
/// </summary>
public sealed record YogaClassRequest(
    int YogaClassTypeId,
    string ClassName,
    string InstructorUserId,
    string DifficultyLevel,
    int SessionsPerWeek,
    int MinParticipants,
    int MaxParticipants,
    int DurationMinutes,
    DateTime RegistrationDeadline,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Description = null,
    string? ImageUrl = null
);

public sealed record YogaClassResponse(
    int Id,
    int YogaClassTypeId,
    string TypeName,
    string ClassName,
    string? Description,
    string InstructorUserId,
    string InstructorName,
    string DifficultyLevel,
    int SessionsPerWeek,
    int MinParticipants,
    int MaxParticipants,
    int DurationMinutes,
    DateTime RegistrationDeadline,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    string? ImageUrl,
    int SessionCount,
    string? Phase = null,
    string? CancellationReason = null,
    /// <summary>GBR-149: the first run when this class was reopened from a completed one, else null.</summary>
    int? OriginalClassId = null,
    /// <summary>GBR-149: finished, and the newest run of the class that was not cancelled, so the Manager can reopen it.</summary>
    bool CanReopen = false
);

/// <summary>
/// Phase of an Open/Full class (GBR-146): Published while it waits for its minimum members, NotStarted once it has them,
/// InProgress once its first session has started. Null for Draft, Cancelled and Completed classes.
/// </summary>
public static class YogaClassPhase
{
    public const string Published = "Published";
    public const string NotStarted = "NotStarted";
    public const string InProgress = "InProgress";
    /// <summary>Every non-cancelled session is over.</summary>
    public const string Completed = "Completed";
}

/// <summary>GBR-146: the Manager's reason for cancelling a class that has not started; members see it. Optional for a Draft class.</summary>
public sealed record CancelYogaClassRequest(string? Reason = null);

// ── Sessions (UC-36 Manage Yoga Class Schedules) ────────────────

/// <summary>A session of a class. InstructorUserId null means the class instructor.</summary>
public sealed record YogaSessionRequest(
    int YogaClassId,
    int YogaStudioId,
    DateOnly ScheduledDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string? InstructorUserId = null
);

/// <summary>
/// Creates a session on each chosen weekday (0 = Sunday … 6 = Saturday) from the class start date to its end date.
/// Dates already used by this class, already past, or too close for a published class are skipped.
/// </summary>
public sealed record YogaWeeklySessionsRequest(
    int YogaStudioId,
    IReadOnlyList<DayOfWeek> Days,
    TimeOnly StartTime,
    string? InstructorUserId = null
);

public sealed record YogaWeeklySessionsResponse(int Created, int Skipped);

public sealed record YogaSessionResponse(
    int Id,
    int YogaClassId,
    string ClassName,
    string TypeName,
    string DifficultyLevel,
    int YogaStudioId,
    string StudioName,
    int FloorNumber,
    string InstructorUserId,
    string InstructorName,
    DateOnly ScheduledDate,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string Status,
    string ClassStatus,
    int MaxParticipants,
    int ConfirmedBookings,
    int FreeSeats,
    DateTime? AttendanceSubmittedAt = null,
    /// <summary>GBR-86: the roster was submitted more than 30 minutes after the session started.</summary>
    bool AttendanceSubmittedLate = false,
    /// <summary>UTC. After it the class can no longer be booked or waitlisted (YogaClassRules.Bookable).</summary>
    DateTime? RegistrationDeadline = null,
    /// <summary>Average member rating of the class (GBR-148); filled on the public timetable only.</summary>
    double? AverageRating = null,
    int ReviewCount = 0,
    /// <summary>GBR-151: why the Manager cancelled this session.</summary>
    string? CancellationReason = null
);

/// <summary>GBR-151: cancelling one session needs a reason (at most 500 characters); booked members are told it.</summary>
public sealed record CancelYogaSessionRequest(string? Reason);

/// <summary>Filter for timetable views. Dates are gym-local; defaults to the current week.</summary>
public sealed record YogaScheduleQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    string? InstructorUserId = null,
    string? DifficultyLevel = null,
    int? YogaClassTypeId = null
);

/// <summary>Selectable instructor for class/session forms.</summary>
public sealed record YogaInstructorResponse(string UserId, string FullName);

/// <summary>A member booked on a session (UC-41 roster).</summary>
public sealed record YogaRosterEntry(int BookingId, string MemberUserId, string MemberName, int? MatNumber, string BookingStatus);

public sealed record YogaAssignedSessionResponse(YogaSessionResponse Session, IReadOnlyList<YogaRosterEntry> Roster);

// ── Member bookings (UC-38 Book, UC-39 Cancel, UC-40 My Bookings) ──

/// <summary>Book a class (booking is per class, ERD). MatNumber 1..MaxParticipants; null takes the lowest free mat.</summary>
public sealed record YogaBookingRequest(int YogaClassId, int? MatNumber = null);

/// <summary>Status is Confirmed, or Waitlisted when the class was full (GBR-80).</summary>
public sealed record YogaBookingResponse(
    int? BookingId, int YogaClassId, string ClassName, string Status, int? MatNumber, int? WaitlistPosition, string Message);

/// <summary>Studio floorplan for picking a mat: mats 1..MatCount, TakenMats already reserved.</summary>
public sealed record YogaMatMapResponse(int YogaClassId, int MatCount, IReadOnlyList<int> TakenMats);

/// <summary>ConfirmLateCancellation: the member accepted MSG-34 (cancelling within 2 hours counts as a no-show).</summary>
public sealed record CancelYogaBookingRequest(bool ConfirmLateCancellation = false);

/// <summary>UC-40: a booked class with its next session (date and times are gym-local).</summary>
public sealed record MyYogaBookingResponse(
    int BookingId, int YogaClassId, string ClassName, DateOnly NextDate, TimeOnly StartTime, TimeOnly EndTime,
    string StudioName, int? MatNumber, string Status, bool OnHold = false, string? DifficultyLevel = null,
    bool CanCancel = true);   // OnHold: TC-YEXP; CanCancel: false once registration has closed (GBR-83)

/// <summary>UC-40 Past tab: one attended-or-missed session. Result is Attended, No-show or Not recorded. YogaClassId links to the class page (UC-91).</summary>
public sealed record MyYogaPastSessionResponse(
    int SessionId, string ClassName, DateOnly Date, TimeOnly StartTime, string StudioName, string Result, int YogaClassId = 0);

/// <summary>A waiting member is placed automatically when a seat opens (GBR-82), so an entry only shows its place in the queue.</summary>
public sealed record MyYogaWaitlistResponse(int YogaClassId, string ClassName, int Position);

/// <summary>The signed-in user's yoga plan for the timetable. MaxLevel is the highest class level it books; null with HasPlan = all levels (old plan).
/// BusyClasses maps each class that cannot be booked to the first date of its sessions overlapping the user's own PT sessions (learning or teaching).</summary>
public sealed record YogaMyPlanResponse(bool HasPlan, string? MaxLevel, IReadOnlyDictionary<int, DateOnly>? BusyClasses = null);

/// <summary>A booked class the gym cancelled (GBR-146, GBR-81), with the reason shown to the member.</summary>
public sealed record MyYogaCancelledClassResponse(int YogaClassId, string ClassName, string? Reason, DateTime CancelledAt);

public sealed record MyYogaBookingsResponse(
    IReadOnlyList<MyYogaBookingResponse> Upcoming, IReadOnlyList<MyYogaPastSessionResponse> Past, IReadOnlyList<MyYogaWaitlistResponse> Waitlist,
    IReadOnlyList<MyYogaCancelledClassResponse>? Cancelled = null);

// ── Attendance (UC-42 Take Yoga Attendance) ──

/// <summary>Mark is Attended, No-show or null (not marked yet).</summary>
/// <summary>OnHold: the member's yoga plan has ended, so they can't be marked present and are not counted absent (TC-YEXP).</summary>
public sealed record YogaAttendanceEntry(int BookingId, string MemberUserId, string MemberName, int? MatNumber, string? Mark, bool OnHold = false);

public sealed record YogaAttendanceRosterResponse(
    int SessionId, string ClassName, DateOnly Date, TimeOnly StartTime, DateTime? SubmittedAt, bool SubmittedLate,
    IReadOnlyList<YogaAttendanceEntry> Roster, string? Message = null);

public sealed record YogaAttendanceMark(int BookingId, bool Attended);

/// <summary>Submit Roster: every booked member must be marked here or earlier by QR scan (GBR-87).</summary>
public sealed record SubmitYogaAttendanceRequest(IReadOnlyList<YogaAttendanceMark> Marks);

/// <summary>A member's QR code scanned at the session (GBR-88).</summary>
public sealed record YogaAttendanceQrRequest(string QrToken);
