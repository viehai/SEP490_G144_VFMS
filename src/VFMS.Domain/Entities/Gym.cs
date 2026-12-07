using VFMS.Domain.Common;

namespace VFMS.Domain.Entities;

/// <summary>
/// Represents the physical gym location.
/// </summary>
public class Gym : BaseEntity
{
    public const int DefaultRenewalAdvanceDays = 30;
    public const int DefaultRenewalGraceDays = 60;

    public string GymName { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public TimeOnly? OpenTime { get; set; }
    public TimeOnly? CloseTime { get; set; }
    public bool IsAcceptingMembers { get; set; } = true;
    public bool IsAcceptingTrainerApplications { get; set; } = true;
    /// <summary>UC 5.7: locker rules shown to Members (at most 4,000 characters).</summary>
    public string? LockerRules { get; set; }
    public int RenewalAdvanceDays { get; set; } = DefaultRenewalAdvanceDays;
    public int RenewalGraceDays { get; set; } = DefaultRenewalGraceDays;

    public const int DefaultPickupHoldHours = 48;

    /// <summary>How long a supplement order waits at the counter once it is ready before VFMS cancels it.</summary>
    public int PickupHoldHours { get; set; } = DefaultPickupHoldHours;

    // ── Navigation Properties ──────────────────────────────────
    public ICollection<ApplicationUser> Users { get; set; } = [];
    public ICollection<YogaStudio> YogaStudios { get; set; } = [];
    public ICollection<LockerZone> LockerZones { get; set; } = [];
    public ICollection<Equipment> Equipments { get; set; } = [];
    public ICollection<GymAnnouncement> Announcements { get; set; } = [];
}

