using VFMS.Contracts.Common;
using VFMS.Contracts.Operations;
using VFMS.Contracts.Procurement;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Interfaces;

public interface IPurchaseProposalRepository : IAuditedRepository
{
    Task<(IReadOnlyList<PurchaseProposal> Items, int TotalCount)> SearchAsync(
        string? proposedByUserId, PurchaseProposalStatus? status, bool excludeDrafts, string? search,
        int page, int pageSize, CancellationToken cancellationToken = default);
    Task<PurchaseProposal?> GetAsync(int id, CancellationToken cancellationToken = default);
    /// <summary>Inside a transaction: locks the proposal row while it is still in <paramref name="expected"/> status; false when someone changed it first.</summary>
    Task<bool> LockAsync(int proposalId, PurchaseProposalStatus expected, CancellationToken cancellationToken = default);
    /// <summary>Proposals per status, for one Staff member's own proposals or (excluding drafts) for the Manager.</summary>
    Task<IReadOnlyDictionary<PurchaseProposalStatus, int>> CountByStatusAsync(
        string? proposedByUserId, bool excludeDrafts, CancellationToken cancellationToken = default);
    Task<bool> ProposalNumberExistsAsync(string proposalNumber, CancellationToken cancellationToken = default);
    /// <summary>Returns which of the given equipment IDs exist.</summary>
    Task<IReadOnlySet<int>> GetExistingEquipmentIdsAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken = default);
}

/// <summary>UC-74 Manage Purchase Proposals (Staff) and UC-75 Approve Purchase Request (Manager). GBR-62, GBR-68.</summary>
public interface IPurchaseProposalService
{
    // Staff (UC-74)
    Task<Result<PagedResponse<PurchaseProposalResponse>>> GetMyProposalsAsync(
        PurchaseProposalListRequest request, string staffUserId, CancellationToken cancellationToken = default);
    Task<Result<StatusCountsResponse>> GetMyCountsAsync(string staffUserId, CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> CreateAsync(
        PurchaseProposalRequest request, string staffUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> UpdateDraftAsync(
        int id, PurchaseProposalRequest request, string staffUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> SubmitAsync(
        int id, string staffUserId, string? ipAddress, CancellationToken cancellationToken = default);

    /// <summary>When <paramref name="onlyProposedByUserId"/> is set, other users' proposals are not found.</summary>
    Task<Result<PurchaseProposalResponse>> GetAsync(
        int id, string? onlyProposedByUserId, CancellationToken cancellationToken = default);

    // Manager (UC-75)
    Task<Result<PagedResponse<PurchaseProposalResponse>>> GetForReviewAsync(
        PurchaseProposalListRequest request, CancellationToken cancellationToken = default);
    /// <summary>Sent proposals per status (drafts are not counted, the Manager cannot see them).</summary>
    Task<Result<StatusCountsResponse>> GetReviewCountsAsync(CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> ApproveAsync(
        int id, string? note, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> RejectAsync(
        int id, string? note, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<Result<PurchaseProposalResponse>> RequestRevisionAsync(
        int id, string? note, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
    /// <summary>Marks an approved proposal as purchased and records the real price of every item.</summary>
    Task<Result<PurchaseProposalResponse>> CompleteAsync(
        int id, PurchaseProposalCompleteRequest request, string managerUserId, string? ipAddress, CancellationToken cancellationToken = default);
}
