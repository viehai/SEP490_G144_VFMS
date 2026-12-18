using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Memberships;
using VFMS.Domain.Enums;
using VFMS.Domain.Entities;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

public sealed class MembershipTransactionRepository(VfmsDbContext context) : IMembershipTransactionRepository
{
    public async Task<(int TotalCount, IReadOnlyList<OwnedMembershipTransaction> Items)> ListAsync(
        string purchaserId, int page, int pageSize, CancellationToken ct, MembershipTransactionFilter? filter = null)
    {
        var query = OwnedOrders(purchaserId);
        if (!string.IsNullOrEmpty(filter?.Category))
        {
            var category = Enum.Parse<TransactionCategory>(filter.Category, true);
            query = query.Where(row => (row.Categories & category) != TransactionCategory.None);
        }
        if (filter?.From is { } from)
        {
            var start = from == DateOnly.MinValue ? DateTime.MinValue : from.ToDateTime(TimeOnly.MinValue).AddHours(-7);
            query = query.Where(row => row.Order.CreatedAt >= start);
        }
        if (filter?.To is { } to)
        {
            var end = to == DateOnly.MaxValue ? DateTime.MaxValue : to.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7);
            query = query.Where(row => row.Order.CreatedAt < end);
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(row => row.Order.CreatedAt).ThenByDescending(row => row.Order.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(SummaryProjection).ToListAsync(ct);
        return (total, items);
    }

    public Task<OwnedMembershipTransactionDetail?> FindAsync(string purchaserId, int orderId, CancellationToken ct) =>
        OwnedOrders(purchaserId).Where(row => row.Order.Id == orderId)
            .Select(row => new OwnedMembershipTransactionDetail(
                new OwnedMembershipTransaction(row.Order.Id, row.Order.OrderNumber, row.Order.CreatedAt, row.Order.CompletedAt,
                    row.Order.OrderStatus, row.Order.PaymentTransaction!.PaymentStatus, row.Order.PaymentTransaction.PaymentMethod,
                    row.Order.Items.Any(item => item.RenewedFromMembershipId != null),
                    row.Order.PaymentTransaction.LockerRentalContractId != null ? LockerSummary
                        : row.Order.Items.OrderBy(item => item.Id).Select(item => item.PackageNameSnapshot).First()!,
                    row.Order.Items.Count, row.Order.PaymentTransaction.AmountDue, row.Order.PaymentTransaction.AmountReceived,
                    row.Order.PaymentTransaction.Invoice == null ? null : row.Order.PaymentTransaction.Invoice.InvoiceNumber,
                    row.Order.PaymentTransaction.LockerRentalContractId != null, row.Categories),
                row.Order.PaymentTransaction.PaidAt,
                row.Order.Items.OrderBy(item => item.Id).Select(item => new OwnedMembershipTransactionItem(
                    item.PackageNameSnapshot, item.UnitPriceSnapshot, item.BeneficiaryUserId == purchaserId,
                    item.ActivationStartDate, item.RenewedFromMembershipId != null)).ToList(),
                row.Order.VoucherRedemption == null ? null : new OwnedMembershipTransactionVoucher(
                    row.Order.VoucherRedemption.VoucherCodeSnapshot, row.Order.VoucherRedemption.VoucherNameSnapshot,
                    row.Order.VoucherRedemption.DiscountAmount, row.Order.VoucherRedemption.RedemptionStatus),
                row.Order.PaymentTransaction.Invoice == null ? null : new OwnedMembershipTransactionInvoice(
                    row.Order.PaymentTransaction.Invoice.InvoiceNumber, row.Order.PaymentTransaction.Invoice.IssuedAt,
                    row.Order.PaymentTransaction.Invoice.InvoiceStatus), row.Order.Purchaser.FullName,
                context.TransferReviews.Where(r => r.OrderId == row.Order.Id)
                    .OrderByDescending(r => r.ReceivedAt).ThenByDescending(r => r.Id)
                    .Select(r => new OwnedTransferReview(r.Amount, r.ReceivedAt, r.ResolvedAt)).ToList()))
            .SingleOrDefaultAsync(ct);

    // Use immutable checkout terms for category matching; only pre-snapshot orders use catalog components.
    private sealed class ClassifiedOrder
    {
        public required Order Order { get; init; }
        public TransactionCategory Categories { get; init; }
    }

    private IQueryable<ClassifiedOrder> OwnedOrders(string purchaserId) => context.Orders.AsNoTracking()
        .Where(order => order.PurchaserUserId == purchaserId && order.PaymentTransaction != null &&
            (order.Items.Any() || order.PaymentTransaction.LockerRentalContractId != null))
        .Select(order => new ClassifiedOrder
        {
            Order = order,
            Categories = order.PaymentTransaction!.LockerRentalContractId != null ? TransactionCategory.Locker :
            (order.Items.Any(item => item.ComponentTermsSnapshot != null
                ? item.ComponentTermsSnapshot.Contains("\"Type\":0,") || item.ComponentTermsSnapshot.Contains("\"Type\":0}")
                : item.Package.Components.Any(c => c.ComponentType == ComponentType.GYM))
                ? TransactionCategory.Membership : TransactionCategory.None)
            | (order.Items.Any(item => item.ComponentTermsSnapshot != null
                ? item.ComponentTermsSnapshot.Contains("\"Type\":1,") || item.ComponentTermsSnapshot.Contains("\"Type\":1}")
                : item.Package.Components.Any(c => c.ComponentType == ComponentType.YOGA))
                ? TransactionCategory.Yoga : TransactionCategory.None)
            | (order.Items.Any(item => item.ComponentTermsSnapshot != null
                ? item.ComponentTermsSnapshot.Contains("\"Type\":2,") || item.ComponentTermsSnapshot.Contains("\"Type\":2}")
                : item.Package.Components.Any(c => c.ComponentType == ComponentType.PT))
                ? TransactionCategory.PT : TransactionCategory.None)
        });

    private const string LockerSummary = "Thuê tủ";

    private static readonly Expression<Func<ClassifiedOrder, OwnedMembershipTransaction>> SummaryProjection = row =>
        new(row.Order.Id, row.Order.OrderNumber, row.Order.CreatedAt, row.Order.CompletedAt, row.Order.OrderStatus,
            row.Order.PaymentTransaction!.PaymentStatus, row.Order.PaymentTransaction.PaymentMethod,
            row.Order.Items.Any(item => item.RenewedFromMembershipId != null),
            row.Order.PaymentTransaction.LockerRentalContractId != null ? LockerSummary
                : row.Order.Items.OrderBy(item => item.Id).Select(item => item.PackageNameSnapshot).First()!, row.Order.Items.Count,
            row.Order.PaymentTransaction.AmountDue, row.Order.PaymentTransaction.AmountReceived,
            row.Order.PaymentTransaction.Invoice == null ? null : row.Order.PaymentTransaction.Invoice.InvoiceNumber,
            row.Order.PaymentTransaction.LockerRentalContractId != null, row.Categories);
}
