using VFMS.Contracts.Common;
using VFMS.Contracts.Equipment;
using VFMS.Contracts.Operations;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Interfaces;

/// <summary>Equipment list order. PurchaseDate puts the newest purchase first and equipment without a date last.</summary>
public enum EquipmentSort { Name, Code, Newest, PurchaseDate }

/// <summary>Issue list order. Severity: Safety, then Damage, Malfunction, Other; newest first within each.</summary>
public enum EquipmentIssueSort { Newest, Severity }

public sealed record EquipmentQuery(
    string? Search, int? CategoryId, EquipmentStatus? Status, string? Brand, EquipmentSort Sort, int Page, int PageSize);

/// <summary>Issue counts of one piece of equipment; Recent counts reports since the given time.</summary>
public sealed record EquipmentIssueStats(
    int Total, int Open, int Recent, int Safety, DateTime? LastReportedAt, DateTime? LastClosedAt);

public sealed record EquipmentIssueQuery(
    EquipmentIssueStatus? Status, int? EquipmentId, string? ReportedByUserId, string? Search, EquipmentIssueSort Sort,
    int Page, int PageSize, bool OpenOnly = false);

public interface IEquipmentRepository : IAuditedRepository
{
    // Categories
    Task<IReadOnlyList<CatalogCategory>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<int, int>> CountEquipmentByCategoryAsync(CancellationToken cancellationToken = default);
    Task<CatalogCategory?> GetCategoryAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> CategoryNameExistsAsync(string name, int? excludingId, CancellationToken cancellationToken = default);
    Task<bool> CategoryInUseAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> CategoryPrefixExistsAsync(string prefix, int? excludingId, CancellationToken cancellationToken = default);

    // Equipment
    Task<(IReadOnlyList<Equipment> Items, int TotalCount)> SearchEquipmentAsync(
        EquipmentQuery query, CancellationToken cancellationToken = default);
    /// <summary>Distinct brands of the equipment in the list, A to Z.</summary>
    Task<IReadOnlyList<string>> GetBrandsAsync(CancellationToken cancellationToken = default);
    Task<Equipment?> GetEquipmentAsync(int id, CancellationToken cancellationToken = default);
    Task<bool> EquipmentCodeExistsAsync(string code, int? excludingId, CancellationToken cancellationToken = default);
    /// <summary>Highest number used in codes "PREFIX-NNNN" (deleted equipment included, so numbers are never reused); 0 when none.</summary>
    Task<int> GetMaxCodeNumberAsync(string prefix, CancellationToken cancellationToken = default);
    /// <summary>Inside a transaction: waits until no one else is handing out or changing an equipment code.</summary>
    Task LockEquipmentCodesAsync(CancellationToken cancellationToken = default);
    Task<int?> GetDefaultGymIdAsync(CancellationToken cancellationToken = default);

    // Issues
    Task<bool> HasOpenIssueAsync(int equipmentId, int? excludingIssueId, CancellationToken cancellationToken = default);
    /// <summary>How many issues this user reported that are still open (InProgress or Escalated).</summary>
    Task<int> CountOpenIssuesReportedByAsync(string reporterUserId, CancellationToken cancellationToken = default);
    /// <summary>Other open issues of the equipment (tracked), closed together when the equipment is retired.</summary>
    Task<IReadOnlyList<EquipmentIssueReport>> GetOpenIssuesAsync(int equipmentId, int excludingIssueId, CancellationToken cancellationToken = default);
    /// <summary>Inside a transaction: locks the issue row while it is still in <paramref name="expected"/> status; false when someone changed it first.</summary>
    Task<bool> LockIssueAsync(int issueId, EquipmentIssueStatus expected, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<EquipmentIssueReport> Items, int TotalCount)> SearchIssuesAsync(
        EquipmentIssueQuery query, CancellationToken cancellationToken = default);
    Task<EquipmentIssueReport?> GetIssueAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Issues per status; only the given reporter's issues when <paramref name="reportedByUserId"/> is set.</summary>
    Task<IReadOnlyDictionary<EquipmentIssueStatus, int>> CountIssuesByStatusAsync(
        string? reportedByUserId, CancellationToken cancellationToken = default);
    Task<EquipmentIssueStats> GetIssueStatsAsync(int equipmentId, DateTime recentSinceUtc, CancellationToken cancellationToken = default);
    /// <summary>Reports since the given time for each listed equipment; equipment with none is left out.</summary>
    Task<IReadOnlyDictionary<int, int>> CountRecentIssuesAsync(
        IReadOnlyCollection<int> equipmentIds, DateTime sinceUtc, CancellationToken cancellationToken = default);
    Task<bool> UserHasRoleAsync(string userId, string roleName, CancellationToken cancellationToken = default);
}

/// <summary>UC-76 Manage Gym Equipment (categories and equipment records).</summary>
public interface IEquipmentService
{
    Task<Result<IReadOnlyList<EquipmentCategoryResponse>>> GetCategoriesAsync(CancellationToken cancellationToken = default);
    Task<Result<EquipmentCategoryResponse>> CreateCategoryAsync(
        EquipmentCategoryRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<EquipmentCategoryResponse>> UpdateCategoryAsync(
        int id, EquipmentCategoryRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<bool>> DeleteCategoryAsync(
        int id, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);

    Task<Result<PagedResponse<EquipmentResponse>>> GetEquipmentListAsync(
        EquipmentListRequest request, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<string>>> GetBrandsAsync(CancellationToken cancellationToken = default);
    Task<Result<EquipmentResponse>> GetEquipmentAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<EquipmentIssueSummaryResponse>> GetIssueSummaryAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<EquipmentResponse>> CreateEquipmentAsync(
        EquipmentRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<EquipmentResponse>> UpdateEquipmentAsync(
        int id, EquipmentRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<EquipmentResponse>> ChangeStatusAsync(
        int id, EquipmentStatusRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default);
}

/// <summary>UC-71 Report, UC-72 Handle (Staff) and UC-73 Repair (Manager) equipment issues.</summary>
public interface IEquipmentIssueService
{
    /// <summary>Members are limited to a few open reports at a time; Staff (<paramref name="reporterIsStaff"/>) are not.</summary>
    Task<Result<EquipmentIssueResponse>> ReportAsync(
        ReportEquipmentIssueRequest request, string reporterUserId, string? ipAddress, CancellationToken cancellationToken = default,
        bool reporterIsStaff = false);
    Task<Result<PagedResponse<EquipmentIssueResponse>>> GetIssuesAsync(
        EquipmentIssueListRequest request, string? onlyReportedByUserId, CancellationToken cancellationToken = default);
    /// <summary>Issues per status for the Staff and Manager boards.</summary>
    Task<Result<StatusCountsResponse>> GetIssueCountsAsync(CancellationToken cancellationToken = default);
    /// <summary>Returns the issue; when <paramref name="onlyReportedByUserId"/> is set, other users' issues are not found.</summary>
    Task<Result<EquipmentIssueResponse>> GetIssueAsync(
        int id, string? onlyReportedByUserId, CancellationToken cancellationToken = default);

    // Staff (UC-72)
    Task<Result<EquipmentIssueResponse>> ResolveAsync(int id, string note, string staffUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<EquipmentIssueResponse>> EscalateAsync(int id, string note, string staffUserId, string? ipAddress, CancellationToken cancellationToken = default);

    // Manager (UC-73)
    Task<Result<EquipmentIssueResponse>> ConfirmSafeAsync(int id, string note, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<EquipmentIssueResponse>> DisposeAsync(int id, string note, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
}
