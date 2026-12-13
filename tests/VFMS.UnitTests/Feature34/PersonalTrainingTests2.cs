using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

public sealed class SavePackageTests
{
    private static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R) Setup(Package? existing = null)
    {
        var (s, r, _) = PtKit.Build();
        PtKit.Users(r, ("mgr", "Manager"), ("m1", "Member"));
        r.On("GetPTPackageAsync", a => (int)a[0]! == 5 ? existing : null);
        return (s, r);
    }
    private static PTPackageRequest Rq(Func<PTPackageRequest, PTPackageRequest>? edit = null)
    {
        var r = new PTPackageRequest("PT 12", "desc", 12, 2_400_000, "Junior", 3, 14, true);
        return edit?.Invoke(r) ?? r;
    }
    private static Package Existing() => PtKit.Pkg(5, TrainerLevel.Junior, 12);
    private static void Ok(Result<PTPackageResponse> x, int status) { Assert.True(x.IsSuccess, x.ErrorCode); Assert.NotNull(x.Data); Assert.Equal(status, x.StatusCode); }
    private static void Fail(Result<PTPackageResponse> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }

    [Fact] public async Task UTCID01() { var (s, r) = Setup(); Ok(await s.SavePackage("mgr", null, Rq(), default), 201); Assert.Single(r.Added.OfType<Package>()); }
    [Fact] public async Task UTCID02() { var (s, r) = Setup(Existing()); Ok(await s.SavePackage("mgr", 5, Rq(), default), 200); Assert.Empty(r.Added.OfType<Package>()); }
    [Fact] public async Task UTCID03() { var (s, _) = Setup(); Ok(await s.SavePackage("mgr", null, Rq(x => x with { Credits = 50 }), default), 201); }
    [Fact] public async Task UTCID04() { var (s, _) = Setup(); Ok(await s.SavePackage("mgr", null, Rq(x => x with { FreezeMinimumDays = 3, FreezeMaxTotalDays = 3 }), default), 201); }
    [Fact] public async Task UTCID05() { var (s, _) = Setup(); Ok(await s.SavePackage("mgr", null, Rq(x => x with { Credits = 1 }), default), 201); }
    [Fact] public async Task UTCID06() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { Credits = 0 }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID07() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { Credits = 51 }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { Name = "   " }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID09() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { Price = 0 }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { Price = 1000.5m }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { TrainerLevel = "Unknown" }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID12() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { FreezeMinimumDays = 0 }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID13() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", null, Rq(x => x with { FreezeMinimumDays = 5, FreezeMaxTotalDays = 4 }), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID14() { var (s, _) = Setup(); Fail(await s.SavePackage("mgr", 999, Rq(), default), "PT_NOT_FOUND"); }
    [Fact] public async Task UTCID15() { var (s, _) = Setup(); Fail(await s.SavePackage("m1", null, Rq(), default), "PT_FORBIDDEN"); }
}

public sealed class CheckoutTests
{
    private static readonly DateOnly Wed = PtKit.Tomorrow.AddDays(1);
    private static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R) Setup(bool accepting = true)
    {
        var (s, r, _) = PtKit.Build();
        PtKit.Users(r, ("pt1", "PT"), ("m1", "Member"), ("pt2", "PT"), ("y1", "YogaInstructor"), ("st1", "Staff"));
        r.Returns("GetPTProfileAsync", new TrainerProfile { PTUserId = "pt1", Level = TrainerLevel.Junior, AcceptingNewMembers = accepting });
        r.On("GetPTPackageAsync", a => (int)a[0]! switch { 1 => PtKit.Pkg(1, TrainerLevel.Junior), 2 => PtKit.Pkg(2, TrainerLevel.Senior), _ => null });
        r.Returns("GetPublishedSlotsAsync", PtKit.Slots(PtKit.Slot(1, DayOfWeek.Monday, 6), PtKit.Slot(2, DayOfWeek.Wednesday, 6), PtKit.Slot(3, DayOfWeek.Monday, 7), PtKit.Slot(4, DayOfWeek.Friday, 6)));
        return (s, r);
    }
    private static PTBookingRequest Rq(DateOnly? start = null, string trainer = "pt1", int pkg = 1, int[]? ids = null) => new(trainer, pkg, start ?? PtKit.Tomorrow, ids ?? [1, 2]);
    private static void Fail(Result<PTCheckoutResponse> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }
    private static PTSession Busy() => new() { SessionDate = Wed, StartTime = new TimeOnly(6, 0), EndTime = new TimeOnly(7, 0), SessionStatus = PTSessionStatus.Scheduled };

    [Fact]
    public async Task UTCID01()
    {
        var (s, r) = Setup(); var x = await s.Checkout("m1", Rq(), default);
        Assert.True(x.IsSuccess, x.ErrorCode); Assert.Equal(201, x.StatusCode);
        var p = Assert.Single(r.Added.OfType<PTPurchase>());
        Assert.Equal(PTPurchaseStatus.PendingPayment, p.Status); Assert.Equal(3, p.Sessions.Count);
        Assert.All(p.Sessions, e => Assert.Equal(PTSessionStatus.CheckoutHold, e.SessionStatus));
        Assert.Equal(p.Order!.CreatedAt.AddMinutes(PackageOrderTiming.PtOnlineHoldMinutes), p.HoldExpiresAt);
    }
    [Fact] public async Task UTCID02() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(PtKit.Today), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID03() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(ids: []), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID04() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(ids: [1, 1]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID05() { var (s, _) = Setup(); Fail(await s.Checkout("nobody", Rq(), default), "PT_FORBIDDEN"); }
    [Fact] public async Task UTCID06() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(trainer: "m1"), default), "PT_NOT_FOUND"); }
    [Fact] public async Task UTCID07() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(trainer: "unknown"), default), "PT_NOT_FOUND"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(pkg: 2), default), "PT_VALIDATION"); }
    [Fact]
    public async Task UTCID09()
    {
        var (s, r) = Setup();
        var result = await s.Checkout("m1", Rq(ids: [1, 3]), default);
        Assert.True(result.IsSuccess, result.ErrorMessage);
        var sessions = Assert.Single(r.Added.OfType<PTPurchase>()).Sessions.OrderBy(x => x.SessionDate).ThenBy(x => x.StartTime).ToArray();
        Assert.Equal(3, sessions.Length);
        Assert.Equal(sessions[0].SessionDate, sessions[1].SessionDate);
        Assert.True(sessions[0].EndTime <= sessions[1].StartTime);
    }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(); Fail(await s.Checkout("m1", Rq(ids: [1, 99]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(accepting: false); Fail(await s.Checkout("m1", Rq(), default), "PT_CONFLICT"); }

    [Fact]
    public async Task UTCID12()
    {
        var (s, r) = Setup(); r.On("GetOccupyingSessionsAsync", a => a[3] is null ? Array.Empty<PTSession>() : new[] { Busy() } as IReadOnlyList<PTSession>);
        Fail(await s.Checkout("m1", Rq(), default), "PT_TRAINER_SLOT_UNAVAILABLE");
    }

    [Fact]
    public async Task UTCID13()
    {
        var (s, r) = Setup(); r.On("GetOccupyingSessionsAsync", _ => new[] { Busy() } as IReadOnlyList<PTSession>);
        Fail(await s.Checkout("m1", Rq(), default), "PT_MEMBER_SCHEDULE_CONFLICT");
    }

    // A PT can learn with another PT; a Yoga Instructor can buy a PT package; nobody buys their own package.
    [Fact] public async Task UTCID14() { var (s, r) = Setup(); var x = await s.Checkout("pt2", Rq(), default); Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal("pt2", Assert.Single(r.Added.OfType<PTPurchase>()).MemberUserId); }
    [Fact] public async Task UTCID15() { var (s, r) = Setup(); var x = await s.Checkout("y1", Rq(), default); Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal("y1", Assert.Single(r.Added.OfType<PTPurchase>()).MemberUserId); }
    [Fact] public async Task UTCID16() { var (s, r) = Setup(); Fail(await s.Checkout("pt1", Rq(), default), "PT_NOT_FOUND"); Assert.Empty(r.Added.OfType<PTPurchase>()); }
    [Fact] public async Task UTCID17() { var (s, r) = Setup(); Fail(await s.Checkout("st1", Rq(), default), "PT_FORBIDDEN"); Assert.Empty(r.Added.OfType<PTPurchase>()); }
}
