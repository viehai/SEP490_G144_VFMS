using VFMS.Domain.Common;
using VFMS.Domain.Enums;

namespace VFMS.Domain.Entities;

/// <summary>
/// Gym-wide announcement managed by a Manager or Admin.
/// Expiry ≤ 60 days from publication; maximum 3 concurrent pinned announcements (GBR-22, GBR-23).
/// </summary>
public class GymAnnouncement : BaseEntity
{
    public int GymId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string CreatedByUserId { get; set; } = string.Empty;
    public bool IsPinned { get; set; } = false;
    public DateTime? ExpiresAt { get; set; }
    public bool IsActive { get; set; } = true;
    public AnnouncementCategory Category { get; set; } = AnnouncementCategory.News;
    public AnnouncementAudience TargetAudience { get; set; } = AnnouncementAudience.Everyone;
    public AnnouncementStatus Status { get; set; } = AnnouncementStatus.Published;
    public DateTime PublishedAt { get; set; }
    public string? ImageUrl { get; set; }

    // ── Navigation Properties ──────────────────────────────────
    public Gym Gym { get; set; } = null!;
    public ApplicationUser CreatedByUser { get; set; } = null!;
}
