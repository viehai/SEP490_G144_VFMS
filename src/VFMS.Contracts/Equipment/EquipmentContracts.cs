namespace VFMS.Contracts.Equipment;

// ── Categories (UC-76) ─────────────────────────────────────────

/// <summary>Code prefix: 2 to 5 capital letters, unique; equipment codes in the category are PREFIX-0001, PREFIX-0002...</summary>
public sealed record EquipmentCategoryRequest(string Name, string? Description = null, string? CodePrefix = null);

/// <summary><see cref="NextCode"/> is the code a new equipment in this category gets when its code is left blank.</summary>
public sealed record EquipmentCategoryResponse(
    int Id, string Name, string? Description, int EquipmentCount, string? CodePrefix = null, string? NextCode = null);

// ── Equipment (UC-76) ──────────────────────────────────────────

/// <summary>
/// Create or update an equipment record. New equipment starts as "Operational". The category is required;
/// a blank code is generated from the category prefix (PREFIX-0001), a typed code must follow the same format.
/// </summary>
public sealed record EquipmentRequest(
    string Name,
    int? CategoryId = null,
    string? Code = null,
    string? Brand = null,
    string? Model = null,
    DateOnly? PurchaseDate = null,
    decimal? PurchasePrice = null,
    string? DescriptionUrl = null,
    string? Note = null,
    string? ImageUrl = null
);

/// <summary>Status: Operational, UnderMaintenance, Damaged, Retired. A note is required to retire.</summary>
public sealed record EquipmentStatusRequest(string Status, string? Note = null);

/// <summary>Sort: name (default), code, newest, purchase_date (newest purchase first). Brand matches exactly.</summary>
public sealed record EquipmentListRequest(
    string? Search = null,
    int? CategoryId = null,
    string? Status = null,
    int Page = 1,
    int PageSize = 20,
    string? Brand = null,
    string? Sort = null
);

public sealed record EquipmentResponse(
    int Id,
    string Name,
    string? Code,
    int? CategoryId,
    string? CategoryName,
    string? Brand,
    string? Model,
    string Status,
    DateOnly? PurchaseDate,
    decimal? PurchasePrice,
    string? DescriptionUrl,
    string? Note,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int RecentIssueCount = 0,
    string? ImageUrl = null
);

/// <summary>
/// Issue history of one piece of equipment. Open issues are InProgress or Escalated; closed ones are
/// Resolved. <see cref="RepeatedIssues"/> is true when it had at least
/// <see cref="RepeatedIssueThreshold"/> reports in the last <see cref="RecentDays"/> days.
/// </summary>
public sealed record EquipmentIssueSummaryResponse(
    int EquipmentId,
    int TotalIssues,
    int OpenIssues,
    int RecentIssues,
    int SafetyIssues,
    DateTime? LastReportedAt,
    DateTime? LastClosedAt,
    bool RepeatedIssues
)
{
    public const int RecentDays = 90;
    public const int RepeatedIssueThreshold = 3;
}

// ── Issues (UC-71, UC-72, UC-73) ───────────────────────────────

public static class EquipmentIssueRules
{
    /// <summary>
    /// A Member can have at most this many reports that are still open (InProgress or Escalated). It stops one
    /// account from taking every machine out of use with Safety reports. Staff are not limited.
    /// </summary>
    public const int MaxOpenReportsPerMember = 3;
}

/// <summary>
/// Incident type: Malfunction, Damage, Safety, Other. Set <see cref="ConfirmDuplicate"/> to report even
/// when the equipment already has an open issue.
/// </summary>
public sealed record ReportEquipmentIssueRequest(
    int EquipmentId,
    string IncidentType,
    string Description,
    string? ImageUrl = null,
    bool ConfirmDuplicate = false
);

/// <summary>
/// Status: InProgress, Escalated, Resolved. Search matches the equipment name or code.
/// Sort: newest (default) or severity (Safety, then Damage, Malfunction, Other; newest first within each).
/// </summary>
public sealed record EquipmentIssueListRequest(
    string? Status = null,
    int? EquipmentId = null,
    int Page = 1,
    int PageSize = 20,
    string? Search = null,
    string? Sort = null
);

/// <summary>Resolution note, escalation reason, or repair note, depending on the action.</summary>
public sealed record EquipmentIssueActionRequest(string Note);

public sealed record SafetyConfirmationResponse(
    int Id,
    string ConfirmedByUserId,
    string? ConfirmedByName,
    DateTime ConfirmedAt,
    string? Note
);

public sealed record EquipmentIssueResponse(
    int Id,
    int EquipmentId,
    string EquipmentName,
    string? EquipmentCode,
    string EquipmentStatus,
    string IncidentType,
    string Description,
    string? ImageUrl,
    string Status,
    DateTime ReportedAt,
    string ReportedByUserId,
    string? ReportedByName,
    string? HandledByUserId,
    string? HandledByName,
    DateTime? ResolvedAt,
    string? ResolutionNote,
    IReadOnlyCollection<SafetyConfirmationResponse> SafetyConfirmations
);
