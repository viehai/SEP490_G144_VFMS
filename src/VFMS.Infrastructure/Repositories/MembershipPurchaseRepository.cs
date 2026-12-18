using VFMS.Contracts.Yoga.Validators;
using System.Data;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.Infrastructure.Repositories;

public sealed partial class MembershipPurchaseRepository(VfmsDbContext context) : IMembershipPurchaseRepository
{
    public async Task<T> ExecuteInSerializableTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct,
        bool retryDeadlocks = false)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var result = await work();
                await transaction.CommitAsync(ct);
                return result;
            }
            catch (Exception ex) when (retryDeadlocks && retry < 3 && !ct.IsCancellationRequested &&
                                       AccountIdentityConflict.SqlErrorNumber(ex) == 1205)
            {
                // SQL Server rolled the victim back. Discard its tracked writes (including notices
                // and invoices) and run the entire operation again in a fresh transaction.
                context.ChangeTracker.Clear();
                await Task.Delay((25 << retry) + Random.Shared.Next(25), ct);
            }
        }
    }

    public Task<List<Package>> LoadPlansAsync(int[] ids, CancellationToken ct) =>
        context.Packages.AsNoTracking().Where(plan => ids.Contains(plan.Id))
            .Include(plan => plan.Components).ToListAsync(ct);

    public Task<FreezePolicy?> GetPurchaseFreezePolicyAsync(CancellationToken ct) =>
        context.FreezePolicies.AsNoTracking().Where(policy => policy.IsGlobal && policy.PolicyStatus == PolicyStatus.Active)
            .SingleOrDefaultAsync(ct);

    public Task<bool> AnyBookableYogaClassAsync(DateTime nowUtc, CancellationToken ct) =>
        context.YogaClasses.AnyAsync(YogaClassRules.Bookable(nowUtc), ct);

    public Task<bool> AnyBookableYogaClassAsync(DateTime nowUtc, string maxLevel, CancellationToken ct)
    {
        var covered = YogaRules.DifficultyLevels.Take(YogaRules.LevelRank(maxLevel)).ToArray();
        return context.YogaClasses.Where(YogaClassRules.Bookable(nowUtc))
            .AnyAsync(yogaClass => covered.Contains(yogaClass.DifficultyLevel), ct);
    }

    public Task<List<ApplicationUser>> LoadCheckoutUsersAsync(string purchaserId, string[] emails, CancellationToken ct)
    {
        var users = context.ApplicationUsers.AsNoTracking();
        var matches = emails.Length == 0 ? users.Where(user => user.UserId == purchaserId)
            : users.Where(user => user.UserId == purchaserId || emails.Contains(user.Email.ToLower()));
        return matches.Include(user => user.UserRoles).ThenInclude(role => role.Role).ToListAsync(ct);
    }

    public Task<List<ApplicationUser>> LockUsersAsync(string[] userIds, CancellationToken ct)
    {
        // Serialize same-beneficiary fulfillment even when callbacks belong to different orders.
        var users = context.Database.IsSqlServer()
            ? context.ApplicationUsers.FromSqlRaw("SELECT * FROM [ApplicationUsers] WITH (UPDLOCK, HOLDLOCK)")
            : context.ApplicationUsers;
        return users.Where(user => userIds.Contains(user.UserId)).OrderBy(user => user.UserId)
            .Include(user => user.UserRoles).ThenInclude(role => role.Role).ToListAsync(ct);
    }

    public Task<ApplicationRole?> GetMemberRoleAsync(CancellationToken ct) =>
        context.ApplicationRoles.SingleOrDefaultAsync(role => role.RoleName == nameof(UserRole.Member), ct);

    // Under SERIALIZABLE a scan can retain shared locks on other checkouts, even with
    // an equality filter. Seek the unique keys and load the order before its payment.
    private IQueryable<Order> OrderForUpdate(string number) => context.Database.IsSqlServer()
        ? context.Orders.FromSqlInterpolated(
            $"SELECT * FROM [Orders] WITH (UPDLOCK, HOLDLOCK, FORCESEEK) WHERE [OrderNumber] = {number}")
        : context.Orders.Where(o => o.OrderNumber == number);

    private IQueryable<PaymentTransaction> PaymentForUpdate(int orderId) => context.Database.IsSqlServer()
        ? context.PaymentTransactions.FromSqlInterpolated(
            $"SELECT * FROM [PaymentTransactions] WITH (UPDLOCK, HOLDLOCK, FORCESEEK) WHERE [OrderId] = {orderId}")
        : context.PaymentTransactions.Where(p => p.OrderId == orderId);

    private Task<VoucherRedemption?> RedemptionForUpdateAsync(int orderId, CancellationToken ct) =>
        (context.Database.IsSqlServer()
            ? context.VoucherRedemptions.FromSqlInterpolated(
                $"SELECT * FROM [VoucherRedemptions] WITH (FORCESEEK) WHERE [OrderId] = {orderId}")
            : context.VoucherRedemptions.Where(r => r.OrderId == orderId))
        .IgnoreQueryFilters().SingleOrDefaultAsync(ct);

    public async Task<Order?> FindOrderAsync(string orderNumber, string? purchaserId, bool forUpdate, CancellationToken ct, bool membershipOnly = false)
    {
        var query = forUpdate ? OrderForUpdate(orderNumber) : context.Orders.Where(order => order.OrderNumber == orderNumber);
        if (purchaserId is not null)
            query = query.Where(order => order.PurchaserUserId == purchaserId);
        if (!forUpdate)
            query = query.AsNoTracking().Include(order => order.Items).ThenInclude(item => item.MemberMemberships)
                .Include(order => order.PaymentTransaction)!.ThenInclude(payment => payment!.Invoice);
        else
            query = query.Include(order => order.Purchaser)
                .Include(order => order.Items).ThenInclude(item => item.Package).ThenInclude(plan => plan.Components);

        var order = await query.AsSplitQuery().SingleOrDefaultAsync(ct);
        if (order is not null)
        {
            if (forUpdate)
                order.PaymentTransaction = await PaymentForUpdate(order.Id).Include(p => p.Invoice).SingleOrDefaultAsync(ct);
            if (membershipOnly && (order.PaymentTransaction?.LockerRentalContractId is not null ||
                await context.PTPurchases.IgnoreQueryFilters().AnyAsync(p => p.OrderId == order.Id, ct)))
                return null;
            order.VoucherRedemption = forUpdate
                ? await RedemptionForUpdateAsync(order.Id, ct)
                : await context.VoucherRedemptions.IgnoreQueryFilters().AsNoTracking()
                    .SingleOrDefaultAsync(row => row.OrderId == order.Id, ct);
        }
        return order;
    }

    public Task<bool> SepayReferenceUsedAsync(string reference, CancellationToken ct) =>
        (context.Database.IsSqlServer()
            ? context.PaymentTransactions.FromSqlInterpolated($"""
                SELECT * FROM [PaymentTransactions] WITH (FORCESEEK)
                WHERE [GatewayName] = N'SePay' AND [GatewayTransactionReference] IS NOT NULL
                    AND [GatewayTransactionReference] = {reference}
                """)
            : context.PaymentTransactions.Where(p => p.GatewayName == "SePay" && p.GatewayTransactionReference == reference))
        .IgnoreQueryFilters().AnyAsync(ct);

    public Task<Voucher?> FindVoucherForUpdateAsync(string normalizedCode, CancellationToken ct)
    {
        // Apply and delayed settlement both lock the campaign before locking the order.
        var vouchers = context.Database.IsSqlServer()
            ? context.Vouchers.FromSqlInterpolated($"SELECT * FROM [Vouchers] WITH (XLOCK, HOLDLOCK) WHERE UPPER(LTRIM(RTRIM([Code]))) = {normalizedCode}")
            : context.Vouchers.Where(voucher => voucher.Code.Trim().ToUpper() == normalizedCode);
        return vouchers.SingleOrDefaultAsync(voucher => !voucher.IsDeleted, ct);
    }

    public Task<Voucher?> LockVoucherAsync(int id, CancellationToken ct)
    {
        var vouchers = context.Database.IsSqlServer()
            ? context.Vouchers.FromSqlInterpolated($"SELECT * FROM [Vouchers] WITH (XLOCK, HOLDLOCK) WHERE [Id] = {id}")
            : context.Vouchers.Where(v => v.Id == id);
        return vouchers.AsNoTracking().SingleOrDefaultAsync(v => !v.IsDeleted, ct);
    }

    public async Task<VoucherCapacity> ReadVoucherCapacityAsync(int voucherId, ApplicationUser purchaser, CancellationToken ct,
        int? requiredGrantId = null) =>
        (await VoucherCapacityReader.ReadForUserAsync(context, [voucherId], purchaser.UserId, ct, requiredGrantId))[voucherId];

    private IQueryable<Order> ExpiringOrders(IQueryable<Order> orders, DateTime onlineCutoff, DateTime cashCutoff) =>
        orders.IgnoreQueryFilters().Where(order => !order.IsDeleted && order.OrderStatus == OrderStatus.Pending &&
                !context.PTPurchases.Any(p => p.OrderId == order.Id) &&
                ((order.Channel == OrderChannel.Online && order.CreatedAt <= onlineCutoff) ||
                 (order.Channel == OrderChannel.Counter && order.CreatedAt <= cashCutoff)));

    public Task<List<string>> ListExpiredOrderNumbersAsync(DateTime onlineCutoff, DateTime cashCutoff, CancellationToken ct) =>
        ExpiringOrders(context.Orders, onlineCutoff, cashCutoff).AsNoTracking()
            .Where(o => !o.PaymentTransaction!.IsDeleted && o.PaymentTransaction.PaymentStatus == PaymentStatus.Pending &&
                o.PaymentTransaction.LockerRentalContractId == null)
            .OrderBy(order => order.CreatedAt).ThenBy(order => order.Id)
            .Select(order => order.OrderNumber).Take(100).ToListAsync(ct);

    public async Task<Order?> FindExpiredOrderForUpdateAsync(string number, DateTime onlineCutoff, DateTime cashCutoff, CancellationToken ct)
    {
        var order = await ExpiringOrders(OrderForUpdate(number), onlineCutoff, cashCutoff).SingleOrDefaultAsync(ct);
        if (order is null) return null;
        var payment = await PaymentForUpdate(order.Id).IgnoreQueryFilters().SingleOrDefaultAsync(ct);
        if (payment is not { IsDeleted: false, PaymentStatus: PaymentStatus.Pending, LockerRentalContractId: null })
            return null;
        order.PaymentTransaction = payment;
        order.VoucherRedemption = await RedemptionForUpdateAsync(order.Id, ct);
        return order;
    }

    public Task<List<MemberMembership>> LoadCurrentMembershipsAsync(string[] userIds, DateOnly today, CancellationToken ct) =>
        context.MemberMemberships.AsNoTracking()
            .Where(membership => userIds.Contains(membership.MemberUserId) && membership.EndDate >= today &&
                (membership.MembershipStatus == MembershipStatus.Active ||
                 membership.MembershipStatus == MembershipStatus.Scheduled ||
                 membership.MembershipStatus == MembershipStatus.Frozen ||
                 membership.MembershipStatus == MembershipStatus.Suspended))
            .Include(membership => membership.PackageComponent).ToListAsync(ct);

    public Task<List<OwnedMembership>> ListOwnedMembershipsAsync(string memberId, CancellationToken ct) =>
        OwnedMemberships(memberId)
            .OrderByDescending(membership => membership.MembershipStatus == MembershipStatus.AwaitingActivation)
            .ThenByDescending(membership => membership.EndDate).ThenByDescending(membership => membership.Id)
            .Select(membership => new OwnedMembership(membership.Id, membership.OrderItem.PackageId,
                membership.OrderItem.PackageNameSnapshot, membership.PackageComponent.ComponentType,
                membership.StartDate, membership.EndDate, membership.MembershipStatus,
                membership.OrderItem.Order.PaymentTransaction!.PaidAt ?? membership.OrderItem.Order.CompletedAt)
            {
                PackageComponentId = membership.PackageComponentId,
                ComponentTermsSnapshot = membership.OrderItem.ComponentTermsSnapshot,
                YogaDifficultyLevel = membership.PackageComponent.YogaDifficultyLevel
            })
            .ToListAsync(ct);

    public Task<OwnedMembershipDetail?> FindOwnedMembershipAsync(string memberId, int membershipId, CancellationToken ct) =>
        OwnedMemberships(memberId).Where(membership => membership.Id == membershipId)
            .Select(membership => new OwnedMembershipDetail(
                new OwnedMembership(membership.Id, membership.OrderItem.PackageId,
                    membership.OrderItem.PackageNameSnapshot, membership.PackageComponent.ComponentType,
                    membership.StartDate, membership.EndDate, membership.MembershipStatus,
                    membership.OrderItem.Order.PaymentTransaction!.PaidAt ?? membership.OrderItem.Order.CompletedAt)
                {
                    PackageComponentId = membership.PackageComponentId,
                    ComponentTermsSnapshot = membership.OrderItem.ComponentTermsSnapshot
                },
                membership.OrderItem.Order.PaymentTransaction!.PaidAt ?? membership.OrderItem.Order.CompletedAt,
                membership.OrderItem.Order.PurchaserUserId == memberId
                    ? membership.OrderItem.Order.PaymentTransaction!.Invoice!.InvoiceNumber : null,
                membership.TotalFrozenDays, membership.FreezeCount,
                membership.MembershipFreezes.OrderByDescending(period => period.RequestedStartDate)
                    .ThenByDescending(period => period.Id)
                    .Select(period => new OwnedMembershipFreeze(period.RequestedStartDate, period.RequestedEndDate,
                        period.ActualStartDate, period.ActualEndDate, period.RequestStatus, period.CreatedAt,
                        period.RequestStatus == FreezeRequestStatus.Rejected ? period.ReviewNote : null)).ToList(),
                membership.GrantedFreezeAllowanceDays, membership.GrantedFreezeCount, membership.GrantedMinFreezeDays, membership.GrantedMaxFreezeDays))
            .SingleOrDefaultAsync(ct);

    private IQueryable<MemberMembership> OwnedMemberships(string memberId) =>
        context.MemberMemberships.AsNoTracking().Where(membership => membership.MemberUserId == memberId);

    public Task<List<MemberMembership>> LoadOwnedOrderMembershipsAsync(string memberId, int membershipId, CancellationToken ct)
    {
        var memberships = context.MemberMemberships.Where(row => row.MemberUserId == memberId);
        var orderItems = memberships.Where(row => row.Id == membershipId).Select(row => row.OrderItemId);
        return memberships.Where(row => orderItems.Contains(row.OrderItemId))
            .Include(row => row.OrderItem).ThenInclude(item => item.Order).ThenInclude(order => order.PaymentTransaction)
            .ToListAsync(ct);
    }

    // General Policies configures renewal windows on the default gym.
    public Task<Gym?> GetRenewalPolicyGymAsync(CancellationToken ct) =>
        context.Gyms.AsNoTracking().OrderBy(gym => gym.Id).FirstOrDefaultAsync(ct);

    public Task<List<MemberMembership>> LoadRenewableMembershipsAsync(
        string memberId, int? membershipId, CancellationToken ct) =>
        context.MemberMemberships.AsNoTracking()
            .Where(membership => membership.MemberUserId == memberId &&
                membership.PackageComponent.ComponentType == ComponentType.GYM &&
                (membershipId == null || membership.Id == membershipId))
            .Include(membership => membership.OrderItem)
            .OrderByDescending(membership => membership.EndDate).ThenByDescending(membership => membership.Id)
            .ToListAsync(ct);

    public Task<List<Order>> LoadRenewalOrdersAsync(int[] membershipIds, bool forUpdate, CancellationToken ct)
    {
        var orders = forUpdate && context.Database.IsSqlServer()
            ? context.Orders.FromSqlRaw("SELECT * FROM [Orders] WITH (UPDLOCK, HOLDLOCK)")
            : context.Orders;
        return (forUpdate ? orders : orders.AsNoTracking())
            .Where(order => (order.OrderStatus == OrderStatus.Pending || order.OrderStatus == OrderStatus.Paid) &&
                order.Items.Any(item => item.RenewedFromMembershipId.HasValue &&
                    membershipIds.Contains(item.RenewedFromMembershipId.Value)))
            .Include(order => order.Items).Include(order => order.PaymentTransaction).Include(order => order.VoucherRedemption)
            .AsSplitQuery().ToListAsync(ct);
    }

    public Task<OrderSettlementKeys?> FindSettlementKeysAsync(string orderNumber, CancellationToken ct) =>
        context.Orders.AsNoTracking().Where(order => order.OrderNumber == orderNumber)
            .Select(order => new OrderSettlementKeys(
                order.Items.Any(item => item.RenewedFromMembershipId != null) ? order.PurchaserUserId : null,
                order.VoucherRedemption != null && order.OrderStatus != OrderStatus.Paid
                    ? order.VoucherRedemption.VoucherId : null)).SingleOrDefaultAsync(ct);

    public Task<string[]> FindMembershipUsersDueAsync(DateOnly today, DateTime activationCutoffUtc, CancellationToken ct) =>
        DueMemberships(today, activationCutoffUtc).Select(row => row.MemberUserId).Distinct()
            .OrderBy(id => id).Take(100).ToArrayAsync(ct);

    public Task<List<MemberMembership>> LoadDueMembershipsAsync(
        string[] userIds, DateOnly today, DateTime activationCutoffUtc, CancellationToken ct) =>
        DueMemberships(today, activationCutoffUtc).Where(row => userIds.Contains(row.MemberUserId))
            .Include(row => row.OrderItem).ThenInclude(item => item.Order).ThenInclude(order => order.PaymentTransaction)
            .ToListAsync(ct);

    private IQueryable<MemberMembership> DueMemberships(DateOnly today, DateTime activationCutoffUtc) =>
        context.MemberMemberships.Where(row =>
            (row.MembershipStatus == MembershipStatus.Scheduled && row.StartDate <= today) ||
            (row.MembershipStatus == MembershipStatus.Active && row.EndDate < today) ||
            (row.MembershipStatus == MembershipStatus.AwaitingActivation && row.OrderItem.Order.OrderStatus == OrderStatus.Paid &&
                (row.OrderItem.Order.PaymentTransaction!.PaidAt ?? row.OrderItem.Order.CompletedAt) < activationCutoffUtc));

    public void Add(Order order) => context.Orders.Add(order);
    public void Add(AuditLog audit) => context.AuditLogs.Add(audit);
    public void Add(Notification notification) => context.Notifications.Add(notification);
    public Task SaveChangesAsync(CancellationToken ct) => context.SaveChangesAsync(ct);
}
