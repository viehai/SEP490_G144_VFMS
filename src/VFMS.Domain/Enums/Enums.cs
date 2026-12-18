namespace VFMS.Domain.Enums;

// ─────────────────────────────────────────────────────────────
//  Identity & Role
// ─────────────────────────────────────────────────────────────

public enum UserRole
{
    Guest,
    Customer,
    Member,
    PT,
    Staff,
    Manager,
    Admin
}

public enum AccountStatus
{
    Active,
    Locked,
    Inactive,
    PendingVerification
}

// ─────────────────────────────────────────────────────────────
//  Package & Membership
// ─────────────────────────────────────────────────────────────

public enum PackageStatus
{
    Active,
    Inactive
}

public enum ComponentType
{
    GYM,
    YOGA,
    PT
}

public enum MembershipStatus
{
    Scheduled,
    Active,
    Frozen,
    Expired,
    Cancelled,
    Suspended,
    AwaitingActivation
}

public enum FreezeRequestStatus
{
    Pending,
    Approved,
    Rejected,
    Active,
    Completed,
    Expired,
    Cancelled
}

public enum FreezeTierUnit
{
    Days,
    Months
}

// ─────────────────────────────────────────────────────────────
//  Order & Payment
// ─────────────────────────────────────────────────────────────

public enum OrderStatus
{
    Pending,
    Paid,
    Cancelled,
    Expired
}

public enum OrderChannel
{
    Online,
    Counter
}

public enum PaymentStatus
{
    Pending,
    Paid,
    Failed,
    Refunded,
    Cancelled
}

public enum PaymentMethod
{
    VietQR,
    Cash,
    BankTransfer,
    NoCharge
}

public enum InvoiceStatus
{
    Issued,
    Voided
}

// ─────────────────────────────────────────────────────────────
//  Voucher
// ─────────────────────────────────────────────────────────────

public enum DiscountType
{
    PERCENT,
    FIXED
}

public enum VoucherStatus
{
    Active,
    Inactive,
    Expired
}

public enum VoucherAudience
{
    AllCustomers,
    NewCustomers,
    AssignedUsers
}

public enum VoucherRedemptionStatus
{
    Reserved,
    Confirmed,
    Released
}

// ─────────────────────────────────────────────────────────────
//  Trainer
// ─────────────────────────────────────────────────────────────

public enum TrainerApplicationStatus
{
    Pending,
    UnderReview,
    Approved,
    Rejected,
    Blacklisted,
    Interviewing,
    Hired
}

public enum TrainerLevel
{
    Junior,
    Senior,
    Expert,
    Master
}

// ─────────────────────────────────────────────────────────────
//  PT Session & Freeze
// ─────────────────────────────────────────────────────────────

public enum PTSessionStatus
{
    Scheduled,
    Completed,
    Cancelled,
    NoShow,
    CheckoutHold,
    ReschedulePending,
    PendingFreeze,
    MakeUpPending,
    RescheduleRequested,
    TrainerAbsentReported,
    /// <summary>Historical automatic completion. New sessions awaiting PT attendance stay scheduled.</summary>
    AutoCompleted,
    /// <summary>PT recorded Present but the Member reported PT Absent; the Manager decides (UC 4.11).</summary>
    Disputed,
    /// <summary>Post-freeze slot held while the freeze request awaits the Manager (GBR-09).</summary>
    FreezeHold,
    /// <summary>Make-up appointment proposed by the Member; the PT accepts or declines (UC 4.7).</summary>
    MakeUpRequested,
    CancellationPending,
    CancellationRequested
}

public enum PTPurchaseStatus
{
    Active,
    PendingPayment,
    Completed,
    Expired,
    Frozen
}

public enum PTAdjustmentType
{
    Reschedule,
    // No longer offered (UC 4.7).
    DoubleSession,
    Cancellation
}

public enum SlotStatus
{
    Available,
    Booked,
    Blocked
}

public enum PTFreezeRequestStatus
{
    Pending,
    Approved,
    Rejected,
    Active,
    Completed,
    Expired,
    /// <summary>Withdrawn by the Member before the freeze started; not counted as used (UC 4.8).</summary>
    Withdrawn
}

public enum PTFreezeChangeState
{
    None,
    WithdrawPending,
    WithdrawApproved,
    WithdrawRejected,
    EarlyResumePending,
    EarlyResumeApproved,
    EarlyResumeRejected
}

// ─────────────────────────────────────────────────────────────
//  Yoga
// ─────────────────────────────────────────────────────────────

public enum YogaClassStatus
{
    Draft,
    Published,
    Cancelled,
    Completed,
    Open,
    Full
}

/// <summary>Yoga Instructor's request to open a class (GBR-128..GBR-130).</summary>
public enum YogaClassRequestStatus
{
    Pending,
    Approved,
    Rejected,
    Withdrawn
}

public enum YogaScheduleStatus
{
    Scheduled,
    Ongoing,
    Completed,
    Cancelled,
    Rescheduled
}

public enum YogaBookingStatus
{
    Confirmed,
    Cancelled,
    NoShow,
    Attended
}

public enum YogaWaitlistStatus
{
    Waiting,
    Promoted,
    Expired
}

public enum YogaAttendanceStatus
{
    Present,
    Absent,
    NoShow
}

// ─────────────────────────────────────────────────────────────
//  Locker
// ─────────────────────────────────────────────────────────────

public enum LockerStatus
{
    Available,
    Rented,
    Maintenance,
    Damaged,
    Reserved,
    /// <summary>UC 5.7: hidden from the grid and catalog; contract history is kept.</summary>
    Inactive
}

public enum LockerType
{
    Standard,
    Large,
    Small
}

public enum GenderRestriction
{
    None,
    Male,
    Female
}

public enum RentalType
{
    Monthly,
    Quarterly,
    Yearly,
    Daily,
    HalfYearly
}

public enum LockerContractStatus
{
    Active,
    Expired,
    Terminated,
    Overdue,
    PendingPayment,
    PendingHandover,
    Cancelled,
    Abandoned
}

public enum LockerPaymentPurpose
{
    Rental,
    Renewal,
    Settlement,
    UnappliedTransfer
}

public enum LockerIncidentType
{
    Damage,
    Loss,
    Theft,
    Other
}

public enum KeyOrPinType
{
    Key,
    Pin
}

// ─────────────────────────────────────────────────────────────
//  Check-in
// ─────────────────────────────────────────────────────────────

public enum CheckInMethod
{
    FaceRecognition,
    QRCode,
    ManualStaff
}

public enum CheckInStatus
{
    Active,
    CheckedOut,
    AutoClosed
}

// ─────────────────────────────────────────────────────────────
//  Equipment
// ─────────────────────────────────────────────────────────────

public enum EquipmentStatus
{
    Operational,
    UnderMaintenance,
    Damaged,
    Retired
}

/// <summary>
/// A new report goes straight to Staff (InProgress). Staff close it themselves (Resolved) or pass it to the
/// Manager (Escalated), who repairs or retires the equipment (Resolved).
/// </summary>
public enum EquipmentIssueStatus
{
    InProgress,
    Escalated,
    Resolved
}

public enum IncidentType
{
    Malfunction,
    Damage,
    Safety,
    Other
}

// ─────────────────────────────────────────────────────────────
//  Purchase Proposal
// ─────────────────────────────────────────────────────────────

public enum PurchaseProposalStatus
{
    Draft,
    Submitted,
    Approved,
    Rejected,
    Completed
}

public enum PurchaseProposalReviewAction
{
    Approved,
    Rejected,
    RequestRevision
}

// ─────────────────────────────────────────────────────────────
//  Supplement
// ─────────────────────────────────────────────────────────────

public enum SupplementProductStatus
{
    Active,
    Inactive,
    OutOfStock
}

public enum SupplementOrderStatus
{
    Pending,
    Processing,
    ReadyForPickup,
    OutForDelivery,
    Completed,
    Cancelled
}

public enum SupplementDeliveryType
{
    GymPickup,
    HomeDelivery
}

// ─────────────────────────────────────────────────────────────
//  Competition
// ─────────────────────────────────────────────────────────────

public enum CompetitionStatus
{
    Draft,
    Published,
    Ongoing,
    Completed,
    Cancelled
}

public enum CompetitionJoinStatus
{
    Registered,
    Confirmed,
    Disqualified,
    Completed
}

// ─────────────────────────────────────────────────────────────
//  Trainer Review
// ─────────────────────────────────────────────────────────────

public enum TrainerReviewStatus
{
    Pending,
    Approved,
    Rejected
}

// ─────────────────────────────────────────────────────────────
//  Workout Plan
// ─────────────────────────────────────────────────────────────

public enum WorkoutPlanStatus
{
    Active,
    Archived
}

public enum FitnessGoal
{
    WeightLoss,
    MuscleGain,
    Endurance,
    Flexibility,
    GeneralFitness
}

public enum FitnessLevel
{
    Beginner,
    Intermediate,
    Advanced
}

// ─────────────────────────────────────────────────────────────
//  Notification
// ─────────────────────────────────────────────────────────────

public enum NotificationType
{
    MembershipExpiry,
    FreezeApproval,
    PTSessionReminder,
    YogaBookingConfirmed,
    YogaSessionChanged,
    YogaSessionCancelled,
    PaymentConfirmed,
    EquipmentIssueUpdate,
    CompetitionResult,
    LockerOverdue,
    WorkoutPlanGenerated,
    SystemAlert,
    GymAnnouncement,
    VoucherExpiry,
    /// <summary>Yoga class opening request submitted or decided (GBR-128..GBR-130).</summary>
    YogaClassRequest
}

// ─────────────────────────────────────────────────────────────
//  Gym announcements (UC 6.2, UC 6.3)
// ─────────────────────────────────────────────────────────────

public enum AnnouncementCategory { News, Holiday, Promotion, Event }

/// <summary>Who sees an announcement. Everyone includes guests; the others need the matching login role.</summary>
public enum AnnouncementAudience { Everyone, Customers, Members, Staff }

public enum AnnouncementStatus { Published, Archived, Expired, Scheduled }

// ─────────────────────────────────────────────────────────────
//  Audit Log
// ─────────────────────────────────────────────────────────────

public enum AuditActionType
{
    Create,
    Update,
    Delete,
    Login,
    Logout,
    RoleChange,
    AccountLock,
    AccountUnlock,
    PasswordChange,
    CreateMembershipPlan,
    UpdateMembershipPlan,
    ActivateMembershipPlan,
    DeactivateMembershipPlan,
    DeleteMembershipPlan
}

// ─────────────────────────────────────────────────────────────
//  Business Report
// ─────────────────────────────────────────────────────────────

public enum ReportMetricType
{
    TotalRevenue,
    NewMembers,
    ActiveMemberships,
    PTSessionsCompleted,
    YogaClassAttendance,
    LockerOccupancy,
    SupplementSales,
    EquipmentIssues
}

public enum MetricValueType
{
    Currency,
    Count,
    Percentage
}

// ─────────────────────────────────────────────────────────────
//  Policy
// ─────────────────────────────────────────────────────────────

public enum PolicyStatus
{
    Active,
    Inactive
}

