using VFMS.Domain.Common;
using VFMS.Domain.Enums;

namespace VFMS.Domain.Entities;

/// <summary>
/// Trainer recruitment application submitted by a Guest or Customer.
/// Submitting does NOT create an account (GBR-02).
/// Only upon <c>Hired</c> status does the system provision a PT user account (UC-23).
/// Enforces a 10-minute waiting period by account, email or phone between submissions (GBR-03).
/// </summary>
public class TrainerApplication : BaseEntity
{
    public string ApplicationType { get; set; } = "Recruitment";
    public string CertificatesJson { get; set; } = "[]";
    public string EmailQueueJson { get; set; } = "[]";
    public string TrackingCode { get; set; } = string.Empty;
    public DateOnly? DateOfBirth { get; set; }
    public string Gender { get; set; } = string.Empty;
    public string Specialty { get; set; } = string.Empty;
    public int ExperienceYears { get; set; }
    public string Bio { get; set; } = string.Empty;
    public DateTime? ConsentAt { get; set; }
    /// <summary>Gym memberships this applicant agreed to end on hire. Legacy applications have no recorded IDs.</summary>
    public int[]? AcknowledgedGymMembershipIds { get; set; }
    public string? HiredUserId { get; set; }
    public string? ApplicantUserId { get; set; }   // null if submitted as Guest
    /// <summary>The trainer role applied for (PT or Yoga).</summary>
    public int? TrainerRoleId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public TrainerApplicationStatus ApplicationStatus { get; set; } = TrainerApplicationStatus.Pending;
    public DateTime SubmittedAt { get; set; }
    public int SubmissionAttempt { get; set; } = 1;
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public string? InterviewNote { get; set; }
    /// <summary>UTC time the interview was recorded; null for legacy notes.</summary>
    public DateTime? InterviewedAt { get; set; }

    // ── Navigation Properties ──────────────────────────────────
    public ApplicationUser? Applicant { get; set; }
    public TrainerRole? TrainerRole { get; set; }
    public ApplicationUser? ReviewedByUser { get; set; }
}

