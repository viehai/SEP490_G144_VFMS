using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Lockers;
using VFMS.Contracts.Memberships;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.UnitTests.Feature34;

namespace VFMS.UnitTests.Feature56;

internal static class LockerKit
{
    // 2026-12-10 10:00 Vietnam time
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);
    public static readonly DateTime Created = Now.UtcDateTime.AddMinutes(-2);

    public static (LockerService S, Stub<ILockerRepository> R, Stub<IMembershipPurchaseRepository> C) Build(bool qr = true)
    {
        var (repo, r) = Stub<ILockerRepository>.Create();
        var (commerce, c) = Stub<IMembershipPurchaseRepository>.Create();
        var (gateway, g) = Stub<IMembershipPaymentGateway>.Create();
        if (qr) g.Returns("CreateVietQr", new VietQrPaymentResponse("https://qr.test/1.png", "970422", "0123456789", "VFMS", "ORD1"));
        r.On("RunSerializableAsync", a => ((Delegate)a[0]!).DynamicInvoke());
        r.On("GetActiveSelfServiceUserAsync", a => (string)a[0]! == "m1" ? User("m1") : null);
        r.On("GetActiveUserInRoleAsync", a => (string)a[0]! == "staff1" ? User("staff1") : null);
        return (new LockerService(repo, new FixedClock(Now), commerce, gateway), r, c);
    }

    public static ApplicationUser User(string id, int gymId = 1) => new() { UserId = id, GymId = gymId, FullName = id };

    /// <summary>A pending locker order whose payment method has not been chosen yet.</summary>
    public static PaymentTransaction Charge(RentalType type = RentalType.Monthly, LockerPaymentPurpose purpose = LockerPaymentPurpose.Rental, int gymId = 1) => new()
    {
        Id = 5,
        LockerRentalContractId = 9,
        LockerPurpose = purpose,
        AmountDue = 300_000,
        PaymentMethod = PaymentMethod.VietQR,
        GatewayName = "SePay",
        HoldExpiresAt = Created.AddMinutes(20),
        PaymentExpiresAt = Created.AddMinutes(15),
        Order = new Order { Id = 7, OrderNumber = "ORD1", CreatedAt = Created, Channel = OrderChannel.Online, OrderStatus = OrderStatus.Pending },
        LockerRentalContract = new LockerRentalContract
        {
            Id = 9,
            CustomerUserId = "m1",
            Customer = User("m1", gymId),
            LockerPricingPolicy = new LockerPricingPolicy { RentalType = type },
            Locker = new Locker { LockerZone = new LockerZone { GymId = gymId } }
        }
    };

    public static (LockerService S, Stub<ILockerRepository> R, PaymentTransaction Charge) WithCharge(PaymentTransaction? charge = null, bool qr = true)
    {
        var (s, r, c) = Build(qr);
        charge ??= Charge();
        c.Returns("FindOrderAsync", charge.Order);
        r.Returns("GetChargeByOrderAsync", charge);
        return (s, r, charge);
    }
}

/// <summary>UC-95 / GBR-102: a Member chooses Cash or VietQR for a pending locker order. Cash turns it into a counter order.</summary>
public sealed class ChooseLockerPaymentTests
{
    private static Task<Result<LockerCheckout>> Choose(LockerService s, string method = "Cash", string actor = "m1", string? voucher = null) =>
        s.ChoosePayment(actor, UserRole.Member, "ORD1", new(method, voucher), default);
    private static void Fail(Result<LockerCheckout> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }

    [Fact]
    public async Task UTCID01()
    {
        var (s, _, charge) = LockerKit.WithCharge(); var x = await Choose(s);
        Assert.True(x.IsSuccess, x.ErrorMessage);
        Assert.Equal(PaymentMethod.Cash, charge.PaymentMethod); Assert.Equal(OrderChannel.Counter, charge.Order.Channel);
        Assert.Equal(LockerKit.Created.AddHours(PackageOrderTiming.CounterPaymentHours), charge.HoldExpiresAt);
        Assert.Equal(charge.HoldExpiresAt, charge.PaymentExpiresAt); Assert.Null(x.Data!.VietQr);
    }

    [Fact]
    public async Task UTCID02()
    {
        var (s, _, charge) = LockerKit.WithCharge(LockerKit.Charge(RentalType.Daily)); var x = await Choose(s);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(LockerKit.Created.AddMinutes(15), charge.HoldExpiresAt);
    }

    [Fact]
    public async Task UTCID03()
    {
        var renewal = LockerKit.Charge(purpose: LockerPaymentPurpose.Renewal); renewal.GatewayName = "PendingChoice";
        var (s, _, charge) = LockerKit.WithCharge(renewal); var x = await Choose(s);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(LockerKit.Created.AddMinutes(15), charge.HoldExpiresAt);
    }

    [Fact]
    public async Task UTCID04()
    {
        var (s, _, charge) = LockerKit.WithCharge(); var x = await Choose(s, "VietQR");
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(PaymentMethod.VietQR, charge.PaymentMethod); Assert.NotNull(x.Data!.VietQr);
        Assert.Equal(OrderChannel.Online, charge.Order.Channel); Assert.Equal(LockerKit.Created.AddMinutes(20), charge.HoldExpiresAt);
    }

    [Fact] public async Task UTCID05() { var (s, _, charge) = LockerKit.WithCharge(); Fail(await Choose(s, "Card"), "LOCKER_VALIDATION"); Assert.Null(charge.PaymentStartedAt); }
    [Fact] public async Task UTCID06() { var (s, _, _) = LockerKit.WithCharge(); Fail(await Choose(s, voucher: new string('V', 81)), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID07() { var (s, _, _) = LockerKit.WithCharge(); Fail(await Choose(s, actor: "stranger"), "LOCKER_FORBIDDEN"); }

    [Fact]
    public async Task UTCID08()
    {
        var (s, r, _) = LockerKit.WithCharge(); r.Returns("GetChargeByOrderAsync", null);
        Fail(await Choose(s), "LOCKER_NOT_FOUND");
    }

    [Fact] public async Task UTCID09() { var (s, _, _) = LockerKit.WithCharge(LockerKit.Charge(gymId: 2)); Fail(await Choose(s), "LOCKER_NOT_FOUND"); }

    [Fact]
    public async Task UTCID10()
    {
        var charge = LockerKit.Charge(); charge.PaymentExpiresAt = LockerKit.Now.UtcDateTime;
        var (s, _, _) = LockerKit.WithCharge(charge); Fail(await Choose(s), "LOCKER_CONFLICT");
    }

    [Fact]
    public async Task UTCID11()
    {
        var charge = LockerKit.Charge(); charge.PaymentStartedAt = LockerKit.Created; charge.PaymentMethod = PaymentMethod.Cash;
        var (s, _, _) = LockerKit.WithCharge(charge); Fail(await Choose(s, "VietQR"), "LOCKER_CONFLICT"); Assert.Equal(PaymentMethod.Cash, charge.PaymentMethod);
    }

    [Fact]
    public async Task UTCID12()
    {
        var charge = LockerKit.Charge(); charge.PaymentStartedAt = LockerKit.Created; charge.PaymentMethod = PaymentMethod.Cash;
        var (s, _, _) = LockerKit.WithCharge(charge); var x = await Choose(s, "cash");
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(PaymentMethod.Cash, charge.PaymentMethod);
    }

    [Fact]
    public async Task UTCID13()
    {
        var paid = LockerKit.Charge(); paid.Order.OrderStatus = OrderStatus.Paid;
        var (s, _, charge) = LockerKit.WithCharge(paid); var x = await Choose(s);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Null(charge.PaymentStartedAt); Assert.Equal(OrderChannel.Online, charge.Order.Channel);
    }

    [Fact] public async Task UTCID14() { var (s, _, charge) = LockerKit.WithCharge(); Fail(await Choose(s, voucher: "NOPE"), "VOUCHER_NOT_FOUND"); Assert.Null(charge.PaymentStartedAt); }
    [Fact] public async Task UTCID15() { var (s, _, charge) = LockerKit.WithCharge(qr: false); Fail(await Choose(s, "VietQR"), "PAYMENT_UNAVAILABLE"); Assert.Null(charge.PaymentStartedAt); }
}


/// <summary>UC-97 Manage Locker Rental Pricing: month terms 1 to 12 without duplicates, whole-VND amounts, and a new price list replaces the active one.</summary>
public sealed class SaveLockerPricingTests
{
    private static LockerPricingRequest Rq(decimal deposit = 100_000, decimal overdue = 20_000, params (int Months, decimal Fee)[] tiers) =>
        new(0, deposit, 0, 0, 0, 0, overdue, tiers.Length == 0 ? null : tiers.Select(t => new LockerPricingTier(t.Months, t.Fee)).ToArray());
    private static (LockerService S, Stub<ILockerRepository> R) Setup(params LockerPricingPolicy[] active)
    {
        var (s, r, _) = LockerKit.Build(); r.Returns("GetActivePoliciesAsync", active); return (s, r);
    }
    private static Task<Result<IReadOnlyList<LockerPolicy>>> Save(LockerService s, LockerPricingRequest rq, string actor = "mgr") => s.SavePricing(actor, rq, default);
    private static void Fail(Result<IReadOnlyList<LockerPolicy>> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }

    private static (LockerService S, Stub<ILockerRepository> R) Manager(params LockerPricingPolicy[] active)
    {
        var (s, r) = Setup(active); r.On("GetActiveUserInRoleAsync", a => (string)a[0]! == "mgr" ? LockerKit.User("mgr") : null); return (s, r);
    }

    [Fact]
    public async Task UTCID01()
    {
        var old = new LockerPricingPolicy { PolicyStatus = PolicyStatus.Active }; var (s, r) = Manager(old);
        var x = await Save(s, Rq(tiers: [(1, 300_000), (3, 800_000)]));
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(PolicyStatus.Inactive, old.PolicyStatus);
        var added = r.Added.OfType<LockerPricingPolicy>().ToArray();
        Assert.Equal(3, added.Length); Assert.Contains(added, p => p.RentalType == RentalType.Daily && p.RentalPrice == 0 && p.OverdueDailyFee == 0);
        Assert.Contains(added, p => p.RentalType == RentalType.Quarterly && p.RentalPrice == 800_000 && p.DepositAmount == 100_000);
    }

    [Fact] public async Task UTCID02() { var (s, r) = Manager(); Fail(await Save(s, Rq(tiers: [(1, 300_000)]), "staff1"), "LOCKER_FORBIDDEN"); Assert.Empty(r.Added); }
    [Fact] public async Task UTCID03() { var (s, r) = Manager(); Fail(await Save(s, Rq(tiers: [(1, 300_000), (1, 350_000)])), "LOCKER_VALIDATION"); Assert.Empty(r.Added); }
    [Fact] public async Task UTCID04() { var (s, _) = Manager(); Fail(await Save(s, Rq(tiers: [(13, 300_000)])), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID05() { var (s, _) = Manager(); Fail(await Save(s, Rq(tiers: [(0, 300_000)])), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID06() { var (s, _) = Manager(); Assert.True((await Save(s, Rq(tiers: [(12, 3_000_000)]))).IsSuccess); }
    [Fact] public async Task UTCID07() { var (s, _) = Manager(); Fail(await Save(s, Rq(deposit: 0, tiers: [(1, 300_000)])), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID08() { var (s, _) = Manager(); Fail(await Save(s, Rq(overdue: 0, tiers: [(1, 300_000)])), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID09() { var (s, _) = Manager(); Fail(await Save(s, Rq(tiers: [(1, 300_000.5m)])), "LOCKER_VALIDATION"); }
    [Fact] public async Task UTCID10() { var (s, _) = Manager(); Fail(await Save(s, new(0, 100_000, 0, 0, 0, 0, 20_000, [])), "LOCKER_VALIDATION"); }

    [Fact]
    public async Task UTCID11()
    {
        var (s, r) = Manager();
        var x = await Save(s, new(0, 100_000, 300_000, 800_000, 1_500_000, 2_800_000, 20_000, null));
        Assert.True(x.IsSuccess, x.ErrorMessage);
        var added = r.Added.OfType<LockerPricingPolicy>().ToArray();
        Assert.Equal(5, added.Length);
        Assert.Contains(added, p => p.RentalType == RentalType.HalfYearly && p.RentalPrice == 1_500_000);
        Assert.Contains(added, p => p.RentalType == RentalType.Yearly && p.RentalPrice == 2_800_000);
    }

    [Fact]
    public async Task UTCID12()
    {
        var (s, r) = Manager();
        Assert.True((await Save(s, Rq(tiers: [(2, 550_000), (6, 1_500_000), (12, 2_800_000)]))).IsSuccess);
        var added = r.Added.OfType<LockerPricingPolicy>().ToArray();
        Assert.Contains(added, p => p.DurationMonths == 2 && p.RentalType == RentalType.Monthly);
        Assert.Contains(added, p => p.DurationMonths == 6 && p.RentalType == RentalType.HalfYearly);
        Assert.Contains(added, p => p.DurationMonths == 12 && p.RentalType == RentalType.Yearly);
    }
}
