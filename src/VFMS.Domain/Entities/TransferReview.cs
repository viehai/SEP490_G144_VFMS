using VFMS.Domain.Common;

namespace VFMS.Domain.Entities;

/// <summary>One verified transfer requiring front-desk follow-up, always on the buyer's original order.</summary>
public sealed class TransferReview : BaseEntity
{
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string GatewayReference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime? ResolvedAt { get; set; }
    public string? ResolvedByUserId { get; set; }
    public ApplicationUser? ResolvedBy { get; set; }
    public string? ResolutionNote { get; set; }
}
