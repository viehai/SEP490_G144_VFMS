using VFMS.Contracts.Announcements;
using VFMS.Contracts.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Interfaces;

/// <summary>UC 6.2 Manage Gym Announcements (Manager, Admin) and UC 6.3 View Gym Announcements (everyone).</summary>
public interface IAnnouncementService
{
    Task<Result<IReadOnlyList<AnnouncementResponse>>> ListAsync(CancellationToken ct = default);
    Task<Result<AnnouncementResponse>> GetAsync(int id, CancellationToken ct = default);
    Task<Result<AnnouncementResponse>> CreateAsync(AnnouncementRequest request, string actorUserId, string? ipAddress, CancellationToken ct = default);
    Task<Result<AnnouncementResponse>> UpdateAsync(int id, AnnouncementRequest request, string actorUserId, string? ipAddress, CancellationToken ct = default);
    Task<Result<AnnouncementResponse>> ArchiveAsync(int id, string actorUserId, string? ipAddress, CancellationToken ct = default);
    /// <summary>Hourly scheduler (GBR-23): moves published announcements past their expiry to Expired.</summary>
    Task<int> ExpireAsync(CancellationToken ct = default);

    Task<Result<AnnouncementFeedResponse>> GetFeedAsync(IReadOnlySet<AnnouncementAudience> audiences, CancellationToken ct = default);
    Task<Result<AnnouncementResponse>> GetPublicAsync(int id, IReadOnlySet<AnnouncementAudience> audiences, CancellationToken ct = default);
}

public interface IAnnouncementRepository : IAuditedRepository
{
    Task<int?> GetGymIdAsync(string userId, CancellationToken ct);
    Task<IReadOnlyList<GymAnnouncement>> ListAsync(CancellationToken ct);
    Task<GymAnnouncement?> GetAsync(int id, CancellationToken ct);
    /// <summary>Published, unexpired announcements shown to the audiences, pinned first, then newest first.</summary>
    Task<IReadOnlyList<GymAnnouncement>> ListActiveAsync(DateTime now, IReadOnlyCollection<AnnouncementAudience> audiences, CancellationToken ct);
    Task<int> CountActivePinnedAsync(int? excludingId, DateTime now, CancellationToken ct);
    Task<int> ExpireAsync(DateTime now, CancellationToken ct);
    Task ExecuteInSerializableTransactionAsync(Func<Task> work, CancellationToken ct);
}
