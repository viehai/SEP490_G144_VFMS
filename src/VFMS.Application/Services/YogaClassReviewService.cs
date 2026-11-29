using VFMS.Application.Interfaces;
using VFMS.Contracts.Common;
using VFMS.Contracts.Yoga;
using VFMS.Contracts.Yoga.Validators;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

/// <summary>
/// UC-91 Review Yoga Class. GBR-148: a member marked present at one or more sessions of a class may give it 1–5 stars
/// and a comment (required, at most 500 characters) without banned words; one review per member per class, which the
/// member can edit or delete. All runs of a reopened class share one set of reviews (GBR-149). Everyone can read the reviews of a published, cancelled or completed class.
/// </summary>
public sealed class YogaClassReviewService : IYogaClassReviewService
{
    public const string AttendFirstMessage = "Bạn có thể đánh giá lớp yoga sau khi đã tham gia ít nhất một buổi học.";   // MSG-63

    private readonly IYogaClassReviewRepository _repository;
    private readonly IBannedWordService _bannedWords;
    private readonly TimeProvider _clock;

    public YogaClassReviewService(IYogaClassReviewRepository repository, IBannedWordService bannedWords, TimeProvider clock)
    {
        _repository = repository;
        _bannedWords = bannedWords;
        _clock = clock;
    }

    public async Task<Result<YogaClassDetailResponse>> GetDetailAsync(
        int classId, string? memberUserId, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null || !IsVisible(yogaClass))
            return NotFound<YogaClassDetailResponse>();

        var root = yogaClass.RootId;   // every run of the class shares its reviews (GBR-149)
        var reviews = await _repository.GetReviewsAsync(root, cancellationToken);
        var canReview = memberUserId is not null && await _repository.AttendedAsync(root, memberUserId, cancellationToken);
        var localNow = YogaTime.LocalNow(_clock);
        var nowUtc = _clock.GetUtcNow().UtcDateTime;

        var upcoming = yogaClass.Schedules
            .Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled && s.ScheduledDate.ToDateTime(s.EndTime) > localNow)
            .OrderBy(s => s.ScheduledDate).ThenBy(s => s.StartTime)
            .ToArray();
        var names = await _repository.GetUserNamesAsync(
            upcoming.Select(s => s.InstructorUserId ?? yogaClass.InstructorUserId), cancellationToken);
        var confirmed = yogaClass.Bookings.Count(b => b.BookingStatus == YogaBookingStatus.Confirmed);
        var instructorActive = yogaClass.Instructor is { AccountStatus: AccountStatus.Active, IsBanned: false };
        var published = yogaClass.ClassStatus is YogaClassStatus.Open or YogaClassStatus.Full;
        var items = reviews.Select(r => ToResponse(r, memberUserId)).ToArray();

        return Result<YogaClassDetailResponse>.Success(new YogaClassDetailResponse(
            yogaClass.Id, yogaClass.ClassName, yogaClass.YogaClassType?.TypeName ?? string.Empty, yogaClass.DifficultyLevel,
            yogaClass.Description, yogaClass.Instructor?.FullName ?? string.Empty, yogaClass.ClassStatus.ToString(),
            YogaClassService.PhaseOf(yogaClass, localNow),
            yogaClass.StartDate, yogaClass.EndDate, yogaClass.SessionsPerWeek, yogaClass.DurationMinutes, yogaClass.MaxParticipants,
            Math.Max(0, yogaClass.MaxParticipants - confirmed),
            DateTime.SpecifyKind(yogaClass.RegistrationDeadline, DateTimeKind.Utc),
            published && instructorActive && nowUtc < yogaClass.RegistrationDeadline,
            yogaClass.CancellationReason,
            upcoming.Select(s => new YogaClassDetailSession(
                s.Id, s.ScheduledDate, s.StartTime, s.EndTime, s.YogaStudio?.StudioName ?? string.Empty, s.YogaStudio?.FloorNumber ?? 0,
                names.GetValueOrDefault(s.InstructorUserId ?? yogaClass.InstructorUserId, string.Empty))).ToArray(),
            items.Length == 0 ? null : Math.Round(items.Average(r => r.Rating), 1),
            items.Length,
            items,
            items.FirstOrDefault(r => r.IsMine),
            canReview,
            memberUserId is not null && !canReview ? AttendFirstMessage : null));
    }

    public async Task<Result<YogaClassReviewResponse>> SaveMyReviewAsync(
        int classId, string memberUserId, YogaClassReviewRequest request, CancellationToken cancellationToken = default)
    {
        // The API validates too (FluentValidation); repeated here so the rule holds for every caller.
        if (request.Rating is < 1 or > 5)
            return Fail("Hãy chọn từ 1 đến 5 sao.", "YOGA_REVIEW_INVALID_RATING");
        var comment = request.Comment?.Trim() ?? string.Empty;
        if (comment.Length == 0)
            return Fail("Hãy nhập nhận xét.", "YOGA_REVIEW_COMMENT_REQUIRED");
        if (comment.Length > YogaClassReviewRequestValidator.MaxCommentLength)
            return Fail($"Nhận xét tối đa {YogaClassReviewRequestValidator.MaxCommentLength} ký tự.", "YOGA_REVIEW_COMMENT_TOO_LONG");

        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null || !IsVisible(yogaClass))
            return NotFound<YogaClassReviewResponse>();
        var root = yogaClass.RootId;
        if (!await _repository.AttendedAsync(root, memberUserId, cancellationToken))
            return Fail(AttendFirstMessage, "YOGA_REVIEW_ATTENDANCE_REQUIRED", 403);

        var banned = await _bannedWords.FindBannedWordsAsync(comment, cancellationToken);
        if (banned.Count > 0)
            return Fail("Nội dung chứa từ khóa bị chặn: " + string.Join(", ", banned), "CONTENT_BANNED_WORD");

        var review = await _repository.GetReviewAsync(root, memberUserId, cancellationToken);
        if (review is not null)
        {
            review.Rating = request.Rating;
            review.Comment = comment;
            await _repository.SaveChangesAsync(cancellationToken);
            return Result<YogaClassReviewResponse>.Success(ToResponse(review, memberUserId));
        }

        review = new YogaClassReview { YogaClassId = root, MemberUserId = memberUserId, Rating = request.Rating, Comment = comment };
        if (!await _repository.TryAddAsync(review, cancellationToken))
            return Fail("Bạn đã đánh giá lớp này. Hãy tải lại trang để sửa đánh giá.", "YOGA_REVIEW_EXISTS", 409);
        var names = await _repository.GetUserNamesAsync([memberUserId], cancellationToken);
        return Result<YogaClassReviewResponse>.Success(
            ToResponse(review, memberUserId, names.GetValueOrDefault(memberUserId, string.Empty)), 201);
    }

    public async Task<Result<bool>> DeleteMyReviewAsync(int classId, string memberUserId, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null)
            return NotFound<bool>();
        var review = await _repository.GetReviewAsync(yogaClass.RootId, memberUserId, cancellationToken);
        if (review is null)
            return Result<bool>.Failure("Bạn chưa đánh giá lớp này.", "YOGA_REVIEW_NOT_FOUND", 404);
        _repository.Remove(review);
        await _repository.SaveChangesAsync(cancellationToken);
        return Result<bool>.Success(true);
    }

    public async Task<Result<PagedResponse<YogaClassReviewManageResponse>>> ListForManagementAsync(
        YogaClassReviewListRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100 || request.Rating is < 1 or > 5)
            return Result<PagedResponse<YogaClassReviewManageResponse>>.Failure(
                "Bộ lọc hoặc kích thước trang không hợp lệ.", "INVALID_REVIEW_FILTER");
        var (items, total) = await _repository.SearchAsync(request.Search, request.Rating, request.Page, request.PageSize, cancellationToken);
        return Result<PagedResponse<YogaClassReviewManageResponse>>.Success(new(request.Page, request.PageSize, total, items
            .Select(r => new YogaClassReviewManageResponse(
                r.Id, r.YogaClassId, r.YogaClass?.ClassName ?? string.Empty, r.Member?.FullName ?? string.Empty, r.Rating, r.Comment,
                DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), EditedAt(r)))
            .ToArray()));
    }

    /// <summary>Draft and template classes are not public.</summary>
    private static bool IsVisible(YogaClass yogaClass) => !yogaClass.IsTemplate && yogaClass.ClassStatus != YogaClassStatus.Draft;

    private static YogaClassReviewResponse ToResponse(YogaClassReview r, string? memberUserId, string? memberName = null) => new(
        r.Id, memberName ?? r.Member?.FullName ?? string.Empty, r.Rating, r.Comment,
        DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc),
        EditedAt(r),
        r.MemberUserId == memberUserId);

    private static DateTime? EditedAt(YogaClassReview r) =>
        r.UpdatedAt > r.CreatedAt.AddSeconds(1) ? DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc) : null;

    private static Result<YogaClassReviewResponse> Fail(string message, string code, int status = 400) =>
        Result<YogaClassReviewResponse>.Failure(message, code, status);

    private static Result<T> NotFound<T>() => Result<T>.Failure("Không tìm thấy lớp yoga.", "YOGA_CLASS_NOT_FOUND", 404);
}
