namespace VFMS.Contracts.Memberships;

[Flags]
public enum TransactionCategory { None = 0, Membership = 1, Yoga = 2, PT = 4, Locker = 8 }

public sealed record MembershipTransactionFilter(string? Category = null, DateOnly? From = null, DateOnly? To = null);

public sealed record MembershipTransactionSummaryResponse(
    int OrderId, string OrderNumber, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt,
    string OrderStatus, string PaymentStatus, string PaymentMethod, bool IsRenewal,
    string PurchaseSummary, int ItemCount, decimal AmountDue, decimal AmountReceived, string? InvoiceNumber,
    bool IsLocker = false, TransactionCategory Categories = TransactionCategory.None);

public sealed record MembershipTransactionDetailResponse(
    MembershipTransactionSummaryResponse Transaction, decimal Subtotal, decimal DiscountAmount,
    DateTimeOffset? PaidAt, IReadOnlyList<MembershipTransactionItemResponse> Items,
    MembershipTransactionVoucherResponse? Voucher, MembershipTransactionInvoiceResponse? Invoice,
    string? PurchaserName = null, bool CanExportInvoicePdf = false,
    IReadOnlyList<BuyerTransferReview>? Transfers = null);

public sealed record BuyerTransferReview(decimal Amount, DateTimeOffset ReceivedAt, DateTimeOffset? ResolvedAt);

public sealed record MembershipTransactionItemResponse(
    string PlanName, decimal UnitPrice, bool IsForPurchaser, DateOnly? ActivationStartDate, bool IsRenewal);

public sealed record MembershipTransactionVoucherResponse(
    string? Code, string? Name, decimal DiscountAmount, string RedemptionStatus);

public sealed record MembershipTransactionInvoiceResponse(
    string InvoiceNumber, DateTimeOffset IssuedAt, string InvoiceStatus);
