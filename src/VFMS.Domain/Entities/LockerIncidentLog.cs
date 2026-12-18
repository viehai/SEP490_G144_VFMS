using VFMS.Domain.Common;
using VFMS.Domain.Enums;

namespace VFMS.Domain.Entities;

/// <summary>
/// Records locker damage, loss, or theft incidents.
/// </summary>
public class LockerIncidentLog : BaseEntity
{
    public int LockerId { get; set; }
    public string? MemberUserId { get; set; }
    public string? HandledByUserId { get; set; }
    public LockerIncidentType IncidentType { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime ReportedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public decimal? FineAmount { get; set; }
    public int? LockerRentalContractId { get; set; }
    public string? VerifiedByUserId { get; set; }
    public DateTime? VerifiedAt { get; set; }
    // UC 5.5 Alt 2: the abandoned belongings are handed back to the Member when the overdue fee is collected.
    public DateTime? BelongingsReleasedAt { get; set; }
    public string? BelongingsReleasedByUserId { get; set; }
    public LockerRentalContract? LockerRentalContract { get; set; }

    // ── Navigation Properties ──────────────────────────────────
    public Locker Locker { get; set; } = null!;
    public ApplicationUser? Member { get; set; }
    public ApplicationUser? HandledByUser { get; set; }
}

