using VFMS.Domain.Common;
using VFMS.Domain.Enums;

namespace VFMS.Domain.Entities;

/// <summary>
/// Supplement order header.
/// Status flow: Pending → Processing → ReadyForPickup / OutForDelivery → Completed.
/// Customers/Members can cancel only while <c>Pending</c> (GBR-57).
/// Offline payment only (GymPickup or HomeDelivery COD).
/// </summary>
public class SupplementOrder : BaseEntity
{
    public string CustomerUserId { get; set; } = string.Empty;
    public string OrderNumber { get; set; } = string.Empty;
    public SupplementOrderStatus OrderStatus { get; set; } = SupplementOrderStatus.Pending;
    public SupplementDeliveryType DeliveryType { get; set; }
    public string? RecipientName { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? DeliveryNote { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime? CompletedAt { get; set; }

    /// <summary>When a Gym Pickup order became ReadyForPickup; the pickup hold counts from here.</summary>
    public DateTime? ReadyForPickupAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    /// <summary>Why Staff, a Manager or the system cancelled the order. Empty when the customer cancelled it.</summary>
    public string? CancellationReason { get; set; }

    /// <summary>Who cancelled the order: the customer, a Staff/Manager account, or null for the system.</summary>
    public string? CancelledByUserId { get; set; }

    // ── Navigation Properties ──────────────────────────────────
    public ApplicationUser Customer { get; set; } = null!;
    public ICollection<SupplementOrderItem> Items { get; set; } = [];
    public SupplementOrderDelivery? Delivery { get; set; }
}

