namespace VFMS.Contracts.Yoga;

/// <summary>GBR-148: 1–5 stars and a required comment of at most 500 characters.</summary>
public sealed record YogaClassReviewRequest(int Rating, string Comment);

public sealed record YogaClassReviewResponse(
    int Id,
    string MemberName,
    int Rating,
    string Comment,
    DateTime CreatedAt,
    /// <summary>Set when the author changed the review after posting it.</summary>
    DateTime? EditedAt,
    bool IsMine);

/// <summary>An upcoming session of the class, for the class page.</summary>
public sealed record YogaClassDetailSession(
    int Id, DateOnly ScheduledDate, TimeOnly StartTime, TimeOnly EndTime, string StudioName, int FloorNumber, string InstructorName);

/// <summary>Public yoga class page: the class, its upcoming sessions and its reviews (UC-91).</summary>
public sealed record YogaClassDetailResponse(
    int Id,
    string ClassName,
    string TypeName,
    string DifficultyLevel,
    string? Description,
    string InstructorName,
    string Status,
    /// <summary>Published / NotStarted / InProgress / Completed for an Open or Full class, else null.</summary>
    string? Phase,
    DateOnly StartDate,
    DateOnly EndDate,
    int SessionsPerWeek,
    int DurationMinutes,
    int MaxParticipants,
    int FreeSeats,
    /// <summary>UTC.</summary>
    DateTime RegistrationDeadline,
    bool Bookable,
    string? CancellationReason,
    IReadOnlyList<YogaClassDetailSession> UpcomingSessions,
    double? AverageRating,
    int ReviewCount,
    IReadOnlyList<YogaClassReviewResponse> Reviews,
    YogaClassReviewResponse? MyReview,
    /// <summary>True when the signed-in member attended a session (GBR-148) and may write or edit a review.</summary>
    bool CanReview,
    /// <summary>Why a signed-in member can't review yet (MSG-63), or null.</summary>
    string? ReviewHint);

/// <summary>Filter for the Manager/Staff review list (/manager/feedback, type Lớp yoga). Rating 1–5 or null.</summary>
public sealed record YogaClassReviewListRequest(string? Search = null, int? Rating = null, int Page = 1, int PageSize = 10);

/// <summary>A yoga class review on the Manager/Staff feedback page.</summary>
public sealed record YogaClassReviewManageResponse(
    int Id, int YogaClassId, string ClassName, string MemberName, int Rating, string Comment, DateTime CreatedAt, DateTime? EditedAt);
