using VFMS.Contracts.Common;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;

namespace VFMS.Application.Interfaces;

/// <summary>Yoga class reviews (GBR-148, UC-91).</summary>
public interface IYogaClassReviewRepository : IAuditedRepository
{
    /// <summary>Class with type, instructor, sessions (with studio) and bookings loaded; null if missing or deleted.</summary>
    Task<YogaClass?> GetClassAsync(int classId, CancellationToken cancellationToken = default);
    // Reviews are kept against the first run of a class (YogaClass.RootId, GBR-149): pass the root id below.
    /// <summary>Reviews of the class with their authors, newest first.</summary>
    Task<IReadOnlyList<YogaClassReview>> GetReviewsAsync(int classId, CancellationToken cancellationToken = default);
    /// <summary>The member's review of the class, tracked, or null.</summary>
    Task<YogaClassReview?> GetReviewAsync(int classId, string memberUserId, CancellationToken cancellationToken = default);
    /// <summary>True when the member was marked present at a session of any run of the class.</summary>
    Task<bool> AttendedAsync(int classId, string memberUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default);
    /// <summary>Adds and saves; false when another request already saved this member's review (unique index).</summary>
    Task<bool> TryAddAsync(YogaClassReview review, CancellationToken cancellationToken = default);
    void Remove(YogaClassReview review);
    /// <summary>Reviews with class and author, newest first; search matches comment, class name or member name.</summary>
    Task<(IReadOnlyList<YogaClassReview> Items, int Total)> SearchAsync(
        string? search, int? rating, int page, int pageSize, CancellationToken cancellationToken = default);
}

public interface IYogaClassReviewService
{
    /// <summary>The public class page; <paramref name="memberUserId"/> is the signed-in member, if any.</summary>
    Task<Result<YogaClassDetailResponse>> GetDetailAsync(int classId, string? memberUserId, CancellationToken cancellationToken = default);
    /// <summary>Creates (201) or updates (200) the member's review.</summary>
    Task<Result<YogaClassReviewResponse>> SaveMyReviewAsync(
        int classId, string memberUserId, YogaClassReviewRequest request, CancellationToken cancellationToken = default);
    Task<Result<bool>> DeleteMyReviewAsync(int classId, string memberUserId, CancellationToken cancellationToken = default);
    /// <summary>Manager/Staff list on /manager/feedback (read-only, like package reviews without the reply).</summary>
    Task<Result<PagedResponse<YogaClassReviewManageResponse>>> ListForManagementAsync(
        YogaClassReviewListRequest request, CancellationToken cancellationToken = default);
}
