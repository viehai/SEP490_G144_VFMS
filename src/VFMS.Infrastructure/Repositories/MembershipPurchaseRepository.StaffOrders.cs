using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Memberships;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Infrastructure.Repositories;

public sealed partial class MembershipPurchaseRepository
{
    public void Add(TransferReview review) => context.TransferReviews.Add(review);

    public Task<TransferReview?> FindTransferReviewAsync(string reference, CancellationToken ct) =>
        context.TransferReviews.SingleOrDefaultAsync(r => r.GatewayReference == reference, ct);

    public Task<TransferReview?> LockTransferReviewAsync(int gymId, string orderNumber, int reviewId, CancellationToken ct)
    {
        // Serialize concurrent resolutions before checking ResolvedAt. SQLite uses the surrounding write transaction.
        var reviews = context.Database.IsSqlServer()
            ? context.TransferReviews.FromSqlInterpolated(
                $"SELECT * FROM [TransferReviews] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {reviewId}")
            : context.TransferReviews;
        return reviews.Include(r => r.Order).SingleOrDefaultAsync(r => r.Id == reviewId &&
            r.Order.OrderNumber == orderNumber && r.Order.Purchaser.GymId == gymId, ct);
    }

    // PT and locker readers use this legacy flag for transfers the checkout could not apply.
    // Closing a case never writes a refund method, a payment status, an invoice or a new credit.
    public async Task CloseTransferFlagAsync(TransferReview review, CancellationToken ct)
    {
        var payment = await context.PaymentTransactions.SingleOrDefaultAsync(p =>
            p.GatewayName == "SePay" && p.GatewayTransactionReference == review.GatewayReference &&
            (p.OrderId == review.OrderId || p.SourcePaymentTransaction!.OrderId == review.OrderId) &&
            (p.RefundReason == "CheckoutUnfulfilled" || p.RefundReason == "KeyNotCollected") &&
            (p.RefundStatus == "Pending" || p.RefundStatus == "Failed"), ct);
        if (payment is null) return;
        payment.RefundStatus = "Resolved";
        payment.RefundResolvedAt = review.ResolvedAt;
    }

    public async Task<StaffPackageOrderPage> ListStaffOrdersAsync(int gymId,
        StaffPackageOrderFilter filter, DateTime nowUtc, CancellationToken ct)
    {
        var counterCutoff = nowUtc.AddHours(-PackageOrderTiming.CounterPaymentHours);
        var onlineCutoff = nowUtc.AddMinutes(-PackageOrderTiming.OnlinePaymentMinutes);
        var ptOnlineCutoff = nowUtc.AddMinutes(-PackageOrderTiming.PtOnlineHoldMinutes);

        // A counter PT order gets its payment row only when the cashier confirms receipt.
        var query = from order in context.Orders.AsNoTracking()
            join purchase in context.PTPurchases on (int?)order.Id equals purchase.OrderId into ptPurchases
            from pt in ptPurchases.DefaultIfEmpty()
            let payment = order.PaymentTransaction
            let counter = order.Channel == OrderChannel.Counter
            let isPt = pt != null
            let expired = order.OrderStatus == OrderStatus.Pending && (isPt
                ? pt!.Status == PTPurchaseStatus.Expired || (pt.HoldExpiresAt.HasValue
                    ? pt.HoldExpiresAt <= nowUtc : order.CreatedAt <= (counter ? counterCutoff : ptOnlineCutoff))
                : order.CreatedAt <= (counter ? counterCutoff : onlineCutoff))
            let isLocker = payment != null && payment.LockerRentalContractId != null
            let status = expired ? OrderStatus.Expired : order.OrderStatus
            let method = payment != null ? (PaymentMethod?)payment.PaymentMethod : counter ? PaymentMethod.Cash : (PaymentMethod?)null
            let paymentStatus = payment != null
                ? status == OrderStatus.Expired && payment.PaymentStatus == PaymentStatus.Pending
                    ? (PaymentStatus?)PaymentStatus.Cancelled : payment.PaymentStatus
                : isPt && counter && status != OrderStatus.Paid
                    ? status == OrderStatus.Pending ? PaymentStatus.Pending : PaymentStatus.Cancelled : (PaymentStatus?)null
            where order.Purchaser.GymId == gymId && (order.Items.Any() || isPt || isLocker) &&
                (payment == null || payment.SourcePaymentTransactionId == null)
            select new
            {
                Order = order, Pt = pt, Payment = payment, IsPt = isPt, IsLocker = isLocker, Status = status, Method = method, PaymentStatus = paymentStatus,
                Gym = order.Items.Any(item => item.Package.Components.Any(component => component.ComponentType == ComponentType.GYM)),
                Yoga = order.Items.Any(item => item.Package.Components.Any(component => component.ComponentType == ComponentType.YOGA)),
                HasPt = isPt || order.Items.Any(item => item.Package.Components.Any(component => component.ComponentType == ComponentType.PT))
            };

        if (filter.Search is { } search)
        {
            var key = search.ToUpperInvariant();
            query = query.Where(row => row.Order.OrderNumber.ToUpper().Contains(key) ||
                row.Order.Purchaser.FullName.ToUpper().Contains(key) || row.Order.Purchaser.PhoneNumber.Contains(search) ||
                row.Order.Items.Any(item => item.PackageNameSnapshot.ToUpper().Contains(key)));
        }
        if (filter.Status is { } statusFilter) query = query.Where(row => row.Status == statusFilter);
        query = filter.ServiceType switch
        {
            ComponentType.GYM => query.Where(row => row.Gym),
            ComponentType.YOGA => query.Where(row => row.Yoga),
            ComponentType.PT => query.Where(row => row.HasPt),
            _ => query
        };
        if (filter.LockerOnly) query = query.Where(row => row.IsLocker);
        if (filter.WithoutMethod) query = query.Where(row => row.Method == null);
        else if (filter.Method is { } methodFilter) query = query.Where(row => row.Method == methodFilter);
        if (filter.WithoutPaymentStatus) query = query.Where(row => row.PaymentStatus == null);
        else if (filter.PaymentStatus is { } paymentFilter) query = query.Where(row => row.PaymentStatus == paymentFilter);
        if (filter.FromUtc is { } from) query = query.Where(row => row.Order.CreatedAt >= from);
        if (filter.BeforeUtc is { } before) query = query.Where(row => row.Order.CreatedAt < before);

        // One list row per original order, even if several transfers need attention.
        // A partially resolved order stays in Pending until its last open case is closed.
        var reviews = context.TransferReviews.AsNoTracking();
        var open = reviews.Where(r => r.ResolvedAt == null).Select(r => r.OrderId);
        var pendingCount = filter.IncludeReviews ? await query.CountAsync(row => open.Contains(row.Order.Id), ct) : 0;
        if (filter.ReviewStatus == "Pending")
            query = query.Where(row => open.Contains(row.Order.Id));
        else if (filter.ReviewStatus == "Resolved")
            query = query.Where(row => !open.Contains(row.Order.Id) && reviews.Any(r => r.OrderId == row.Order.Id));

        var total = filter.ReviewStatus == "Pending" ? pendingCount : await query.CountAsync(ct);
        var sorted = filter.NewestFirst ? query.OrderByDescending(row => row.Order.CreatedAt)
            : query.OrderByDescending(row => row.Status == OrderStatus.Pending).ThenByDescending(row => row.Order.CreatedAt);
        var page = await sorted.ThenByDescending(row => row.Order.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .Select(row => new
            {
                row.Order.Id, row.Order.OrderNumber, row.Order.Purchaser.FullName, row.Order.CreatedAt,
                row.IsPt, row.IsLocker, row.Gym, row.Yoga, row.HasPt, row.Status, row.Method, row.PaymentStatus,
                HasPayment = row.Payment != null,
                AmountDue = row.Payment != null ? (decimal?)row.Payment.AmountDue : null,
                DiscountAmount = row.Order.VoucherRedemption != null ? row.Order.VoucherRedemption.DiscountAmount : 0m,
                AmountReceived = row.Payment != null ? (decimal?)row.Payment.AmountReceived : null,
                PaidAt = row.Payment != null ? row.Payment.PaidAt : null,
                InvoiceNumber = row.Payment != null && row.Payment.Invoice != null ? row.Payment.Invoice.InvoiceNumber : null,
                RefundStatus = row.Payment != null ? row.Payment.RefundStatus : null,
                PtStatus = row.Pt != null ? (PTPurchaseStatus?)row.Pt.Status : null,
                HoldUntil = row.Pt != null ? row.Pt.HoldExpiresAt : null
            }).ToListAsync(ct);

        if (page.Count == 0)
            return new(filter.Page, filter.PageSize, total, [], pendingCount);

        var ids = page.Select(row => row.Id).ToArray();
        // Dashboard summaries do not need the private resolution notes.
        var transfers = new Dictionary<int, StaffTransferReview[]>();
        if (filter.IncludeReviews)
        {
            var cases = await reviews.Where(r => ids.Contains(r.OrderId))
                .OrderBy(r => r.ResolvedAt != null).ThenByDescending(r => r.ReceivedAt).ThenByDescending(r => r.Id)
                .Select(r => new
                {
                    r.Id, r.OrderId, r.GatewayReference, r.Amount, r.ReceivedAt, r.Reason,
                    r.ResolvedAt, r.ResolutionNote,
                    Reviewer = r.ResolvedBy == null ? r.ResolvedByUserId : r.ResolvedBy.FullName
                }).ToListAsync(ct);
            transfers = cases.GroupBy(r => r.OrderId).ToDictionary(g => g.Key,
                g => g.Select(r => new StaffTransferReview(r.Id, r.GatewayReference, r.Amount,
                    StaffOrderUtc(r.ReceivedAt), r.Reason, r.ResolvedAt is { } at ? StaffOrderUtc(at) : null,
                    r.Reviewer, r.ResolutionNote)).ToArray());
        }
        var orderItems = (await context.OrderItems.AsNoTracking().Where(item => ids.Contains(item.OrderId))
            .OrderBy(item => item.Id)
            .Select(item => new { item.OrderId, item.PackageNameSnapshot, item.UnitPriceSnapshot }).ToListAsync(ct))
            .ToLookup(item => item.OrderId, item => new StaffPackageOrderItemResponse(item.PackageNameSnapshot, item.UnitPriceSnapshot));

        var rows = page.Select(row =>
        {
            var items = orderItems[row.Id].ToArray();
            var amountDue = row.AmountDue;
            if (row.IsPt && amountDue is null)
                amountDue = items.Single().Amount - row.DiscountAmount;
            var services = new List<string>(3);
            if (row.Gym) services.Add(nameof(ComponentType.GYM));
            if (row.Yoga) services.Add(nameof(ComponentType.YOGA));
            if (row.HasPt) services.Add(nameof(ComponentType.PT));
            if (row.IsLocker) services.Add(StaffPackageOrderQuery.LockerService);

            var deadline = row.Method == PaymentMethod.Cash
                ? row.HoldUntil ?? row.CreatedAt.AddHours(PackageOrderTiming.CounterPaymentHours)
                : row.CreatedAt.AddMinutes(PackageOrderTiming.OnlinePaymentMinutes);
            var canConfirm = row.Status == OrderStatus.Pending && row.Method == PaymentMethod.Cash &&
                row.PaymentStatus == PaymentStatus.Pending && amountDue > 0 &&
                (row.IsPt ? !row.HasPayment && row.PtStatus == PTPurchaseStatus.PendingPayment && row.HoldUntil > nowUtc : row.HasPayment);

            return new StaffPackageOrderResponse(row.Id, row.OrderNumber, row.FullName, StaffOrderUtc(row.CreatedAt),
                StaffOrderUtc(deadline), row.Status.ToString(), row.PaymentStatus?.ToString(), row.Method?.ToString(),
                amountDue, row.AmountReceived, row.PaidAt is { } paidAt ? StaffOrderUtc(paidAt) : null,
                row.InvoiceNumber, row.RefundStatus, row.IsPt, canConfirm && filter.CanResolve, services, items, row.IsLocker)
            {
                Transfers = transfers.GetValueOrDefault(row.Id) ?? [],
                CanResolveTransfers = filter.CanResolve
            };
        }).ToArray();

        return new(filter.Page, filter.PageSize, total, rows, pendingCount);
    }

    private static DateTimeOffset StaffOrderUtc(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
}
