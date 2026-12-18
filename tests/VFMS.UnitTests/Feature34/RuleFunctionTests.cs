using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

public sealed class OverlapsTests
{
    private static TimeOnly T(string s) => TimeOnly.Parse(s);
    private static bool Run(string a, string b, string c, string d) => PersonalTrainingRules.Overlaps(T(a), T(b), T(c), T(d));

    [Fact] public void UTCID01() => Assert.True(Run("09:00", "10:00", "09:30", "10:30"));
    [Fact] public void UTCID02() => Assert.False(Run("09:00", "10:00", "11:00", "12:00"));
    [Fact] public void UTCID03() => Assert.True(Run("09:00", "12:00", "10:00", "11:00"));
    [Fact] public void UTCID04() => Assert.False(Run("09:00", "10:00", "10:00", "11:00"));
    [Fact] public void UTCID05() => Assert.False(Run("10:00", "11:00", "09:00", "10:00"));
    [Fact] public void UTCID06() => Assert.True(Run("09:00", "10:00", "09:00", "10:00"));
    [Fact] public void UTCID07() => Assert.True(Run("09:00", "10:00", "09:59", "11:00"));
    [Fact] public void UTCID08() => Assert.False(Run("10:00", "09:00", "09:00", "10:00"));
}

public sealed class HasBookingNoticeTests
{
    private static bool Run(string date, string nowUtc) =>
        PersonalTrainingRules.HasBookingNotice(DateOnly.Parse(date), DateTime.SpecifyKind(DateTime.Parse(nowUtc), DateTimeKind.Utc));

    [Fact] public void UTCID01() => Assert.True(Run("2026-06-20", "2026-06-15 10:00"));
    [Fact] public void UTCID02() => Assert.False(Run("2026-06-10", "2026-06-15 10:00"));
    [Fact] public void UTCID03() => Assert.True(Run("2026-06-16", "2026-06-15 10:00"));
    [Fact] public void UTCID04() => Assert.False(Run("2026-06-15", "2026-06-15 10:00"));
    [Fact] public void UTCID05() => Assert.True(Run("2026-06-16", "2026-06-15 16:59"));
    [Fact] public void UTCID06() => Assert.False(Run("2026-06-16", "2026-06-15 17:00"));
}

public sealed class CanStartOnTests
{
    private static bool Run(string start, string today) => PersonalTrainingRules.CanStartOn(DateOnly.Parse(start), DateOnly.Parse(today));

    [Fact] public void UTCID01() => Assert.True(Run("2026-06-20", "2026-06-15"));
    [Fact] public void UTCID02() => Assert.False(Run("2026-06-10", "2026-06-15"));
    [Fact] public void UTCID03() => Assert.True(Run("2026-06-16", "2026-06-15"));
    [Fact] public void UTCID04() => Assert.False(Run("2026-06-15", "2026-06-15"));
    [Fact] public void UTCID05() => Assert.False(Run("2026-06-14", "2026-06-15"));
    [Fact] public void UTCID06() => Assert.True(Run("9999-12-31", "2026-06-15"));
}

public sealed class CheckVoucherTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
    private static Voucher V(Action<Voucher>? edit = null)
    {
        var v = new Voucher
        {
            Code = "SALE",
            Name = "Sale",
            DiscountType = DiscountType.FIXED,
            DiscountValue = 100000,
            StartAt = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            EndAt = new(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
            Audience = VoucherAudience.AllCustomers,
            MinimumSpend = 0,
            VoucherStatus = VoucherStatus.Active
        };
        edit?.Invoke(v);
        return v;
    }
    private static VFMS.Contracts.Common.Result<decimal> Run(Voucher v, VoucherCapacity? cap = null, decimal? subtotal = 1_000_000, DateTime? now = null) =>
        VoucherCheckoutRules.Check(v, new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), now ?? Now, cap ?? new VoucherCapacity(AvailableGrantId: 1), subtotal);
    private static void Ok(VFMS.Contracts.Common.Result<decimal> r, decimal value) { Assert.True(r.IsSuccess); Assert.Equal(value, r.Data); }
    private static void Fail(VFMS.Contracts.Common.Result<decimal> r, string code) { Assert.False(r.IsSuccess); Assert.Equal(code, r.ErrorCode); }

    [Fact] public void UTCID01() => Ok(Run(V()), 100000);
    [Fact] public void UTCID02() => Ok(Run(V(v => { v.DiscountType = DiscountType.PERCENT; v.DiscountValue = 10; v.MaxDiscountAmount = 50000; })), 50000);
    [Fact] public void UTCID03() => Ok(Run(V(v => { v.DiscountType = DiscountType.PERCENT; v.DiscountValue = 10; v.MaxDiscountAmount = 500000; })), 100000);
    [Fact] public void UTCID04() => Ok(Run(V(v => v.DiscountValue = 2_000_000)), 1_000_000);
    [Fact] public void UTCID05() => Ok(Run(V(v => v.MinimumSpend = 500000), subtotal: 500000), 100000);
    [Fact] public void UTCID06() => Fail(Run(V(v => v.MinimumSpend = 500000), subtotal: 499999), "MSG-22");
    [Fact] public void UTCID07() => Ok(Run(V(), subtotal: null), 0);
    [Fact] public void UTCID08() => Fail(Run(V(), now: new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)), "VOUCHER_EXPIRED");
    [Fact] public void UTCID09() => Fail(Run(V(), now: new DateTime(2026, 5, 20, 0, 0, 0, DateTimeKind.Utc)), "VOUCHER_SCHEDULED");
    [Fact] public void UTCID10() => Fail(Run(V(v => v.IsDeleted = true)), "VOUCHER_DISABLED");
    [Fact] public void UTCID11() => Fail(Run(V(v => v.MaxRedemptions = 10), new VoucherCapacity(Confirmed: 10, AvailableGrantId: 1)), "VOUCHER_QUOTA_EXHAUSTED");
    [Fact] public void UTCID12() => Fail(Run(V(), subtotal: 0), "ORDER_AMOUNT_INVALID");
    [Fact] public void UTCID13() => Fail(Run(V(v => { v.DiscountType = DiscountType.PERCENT; v.DiscountValue = 101; v.MaxDiscountAmount = 50000; })), "VOUCHER_CONFIGURATION_INVALID");
    [Fact] public void UTCID14() => Fail(Run(V(v => v.Audience = VoucherAudience.AssignedUsers), new VoucherCapacity(AvailableGrantId: null)), "VOUCHER_GRANT_UNAVAILABLE");
}
