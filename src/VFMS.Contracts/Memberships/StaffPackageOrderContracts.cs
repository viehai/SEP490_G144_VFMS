namespace VFMS.Contracts.Memberships;

public sealed record StaffPackageOrderQuery
{
    public const string UnselectedMethod = "Unselected";
    public const string UnrecordedPayment = "Unrecorded";
    public const string LockerService = "LOCKER";

    public string? Search { get; set; }
    public string? Status { get; set; }
    public string? ServiceType { get; set; }
    public string? Method { get; set; }
    public string? PaymentStatus { get; set; }
    public string? ReviewStatus { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}

public sealed record StaffPackageOrderResponse(
    int OrderId, string OrderNumber, string PurchaserName, DateTimeOffset CreatedAt, DateTimeOffset PaymentDeadline,
    string Status, string? PaymentStatus, string? Method, decimal? AmountDue, decimal? AmountReceived,
    DateTimeOffset? PaidAt, string? InvoiceNumber, string? RefundStatus, bool IsPersonalTraining,
    bool CanConfirmCash, IReadOnlyList<string> ServiceTypes, IReadOnlyList<StaffPackageOrderItemResponse> Items,
    bool IsLocker = false)
{
    public IReadOnlyList<StaffTransferReview> Transfers { get; init; } = [];
    public bool CanResolveTransfers { get; init; }
}

public sealed record StaffPackageOrderPage(int Page, int PageSize, int TotalCount,
    IReadOnlyCollection<StaffPackageOrderResponse> Items, int PendingReviewCount = 0);

// Only returned by the staff/manager order endpoint. Internal notes never belong in buyer responses.
public sealed record StaffTransferReview(int Id, string GatewayReference, decimal Amount, DateTimeOffset ReceivedAt,
    string Reason, DateTimeOffset? ResolvedAt, string? ResolvedBy, string? Note);

public sealed record ResolveTransferRequest(bool Confirmed, string? Note)
{
    public const int MaxNoteLength = 1000;
}

public sealed record ResolveTransferResponse(int Id, DateTimeOffset ResolvedAt);

public sealed record StaffPackageOrderItemResponse(string Name, decimal Amount);
