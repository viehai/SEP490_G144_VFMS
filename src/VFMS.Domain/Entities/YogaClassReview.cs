using VFMS.Domain.Common;

namespace VFMS.Domain.Entities;

/// <summary>
/// A Member's rating of a yoga class (GBR-148): only after being marked present at one of its sessions,
/// one review per class, editable and deletable by its author. The comment is screened for banned words (GBR-66).
/// </summary>
public class YogaClassReview : BaseEntity
{
    public int YogaClassId { get; set; }
    public string MemberUserId { get; set; } = string.Empty;
    /// <summary>1–5 stars.</summary>
    public int Rating { get; set; }
    /// <summary>Optional, at most 500 characters.</summary>
    public string Comment { get; set; } = string.Empty;

    // ── Navigation Properties ──────────────────────────────────
    public YogaClass YogaClass { get; set; } = null!;
    public ApplicationUser Member { get; set; } = null!;
}
