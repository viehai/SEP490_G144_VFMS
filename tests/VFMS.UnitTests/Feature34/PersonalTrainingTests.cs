using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

internal static class PtKit
{
    // 2026-06-15 10:00 Vietnam time; Vietnam today = 2026-06-15
    public static readonly DateTimeOffset Now = new(2026, 6, 15, 3, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 6, 15);
    public static readonly DateOnly Tomorrow = Today.AddDays(1);
    public static readonly Gym Gym = new() { Id = 1, OpenTime = new TimeOnly(6, 0), CloseTime = new TimeOnly(22, 0) };

    public static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R, Stub<IMembershipPurchaseRepository> P) Build()
    {
        var (repo, r) = Stub<IPersonalTrainingRepository>.Create();
        var (pay, p) = Stub<IMembershipPurchaseRepository>.Create();
        var (gw, _) = Stub<IMembershipPaymentGateway>.Create();
        var (bw, _) = Stub<IBannedWordService>.Create();
        r.On("RunSerializableAsync", a => ((Delegate)a[0]!).DynamicInvoke());
        return (new PersonalTrainingService(repo, new FixedClock(Now), gw, pay, bw), r, p);
    }

    public static ApplicationUser User(string id) => new() { UserId = id, GymId = 1, Gym = Gym, FullName = id };

    public static void Users(Stub<IPersonalTrainingRepository> r, params (string Id, string Role)[] users) =>
        r.On("GetActiveUserInRoleAsync", a => users.Any(u => u.Id == (string)a[0]! && u.Role == (string)a[1]!) ? User((string)a[0]!) : null);

    public static Package Pkg(int id, TrainerLevel level, int sessions = 3) => new()
    {
        Id = id,
        Name = "PT pack",
        Price = 1_000_000,
        PackageStatus = PackageStatus.Active,
        Components = [new PackageComponent { Id = id, ComponentType = ComponentType.PT, SessionCount = sessions, ApplicableTrainerLevel = level, MinFreezeDaysPerRequest = 3, MaxFreezeDaysPerRequest = 14 }]
    };

    public static PTAvailability Slot(int id, DayOfWeek day, int hour) => new() { Id = id, PTUserId = "pt1", DayOfWeek = day, StartTime = new TimeOnly(hour, 0) };
    public static IReadOnlyList<PTAvailability> Slots(params PTAvailability[] s) => s;
}

public sealed class PublishTests
{
    private static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R) Setup(params PTAvailability[] existing)
    {
        var (s, r, _) = PtKit.Build();
        PtKit.Users(r, ("pt1", "PT"), ("m1", "Member"));
        r.Returns("GetPublishedSlotsAsync", PtKit.Slots(existing));
        return (s, r);
    }
    private static PTSlotInput I(DayOfWeek d, int h, int m = 0) => new(d, new TimeOnly(h, m));
    private static void Ok(Result<bool> x) { Assert.True(x.IsSuccess); Assert.True(x.Data); }
    private static void Fail(Result<bool> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }
    private static PTAvailability[] Old() => [PtKit.Slot(1, DayOfWeek.Monday, 6), PtKit.Slot(2, DayOfWeek.Tuesday, 6)];

    [Fact] public async Task UTCID01() { var (s, r) = Setup(); Ok(await s.Publish("pt1", new([I(DayOfWeek.Monday, 6), I(DayOfWeek.Wednesday, 7)]), default)); Assert.Equal(2, r.Added.OfType<PTAvailability>().Count()); }

    [Fact]
    public async Task UTCID02()
    {
        var old = Old(); var (s, r) = Setup(old);
        Ok(await s.Publish("pt1", new([]), default));
        Assert.All(old, x => Assert.True(x.IsDeleted)); Assert.Empty(r.Added.OfType<PTAvailability>());
    }

    [Fact]
    public async Task UTCID03()
    {
        var old = Old(); var (s, r) = Setup(old);
        Ok(await s.Publish("pt1", new([I(DayOfWeek.Monday, 6), I(DayOfWeek.Wednesday, 7)]), default));
        Assert.Single(r.Added.OfType<PTAvailability>()); Assert.True(old[1].IsDeleted); Assert.False(old[0].IsDeleted);
    }

    [Fact] public async Task UTCID04() { var (s, r) = Setup(); Ok(await s.Publish("pt1", new([I(DayOfWeek.Monday, 21)]), default)); Assert.Single(r.Added.OfType<PTAvailability>()); }
    [Fact] public async Task UTCID05() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([I(DayOfWeek.Monday, 21, 30)]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID06() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([I(DayOfWeek.Monday, 5)]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID07() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([I(DayOfWeek.Monday, 6), I(DayOfWeek.Monday, 6)]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([I(DayOfWeek.Monday, 6), null!]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID09() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([I(DayOfWeek.Monday, 6, 30)]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(); Fail(await s.Publish("pt1", new([new((DayOfWeek)9, new TimeOnly(6, 0))]), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(); Fail(await s.Publish("m1", new([I(DayOfWeek.Monday, 6)]), default), "PT_FORBIDDEN"); }
}

public sealed class BookingSlotsTests
{
    private static readonly DateOnly Wed = PtKit.Tomorrow.AddDays(1); // Tuesday + 1 = Wednesday 2026-06-17, inside the start week
    private static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R) Setup(bool slots = true)
    {
        var (s, r, _) = PtKit.Build();
        PtKit.Users(r, ("pt1", "PT"), ("m1", "Member"), ("pt2", "PT"));
        r.Returns("GetPTProfileAsync", new TrainerProfile { PTUserId = "pt1", Level = TrainerLevel.Junior, AcceptingNewMembers = true });
        r.On("GetPTPackageAsync", a => (int)a[0]! switch { 1 => PtKit.Pkg(1, TrainerLevel.Junior), 2 => PtKit.Pkg(2, TrainerLevel.Senior), _ => null });
        r.Returns("GetPublishedSlotsAsync", slots ? PtKit.Slots(PtKit.Slot(1, DayOfWeek.Monday, 6), PtKit.Slot(2, DayOfWeek.Wednesday, 6), PtKit.Slot(3, DayOfWeek.Friday, 6)) : PtKit.Slots());
        return (s, r);
    }
    private static PTBookingSlotsRequest Rq(DateOnly? start = null, string trainer = "pt1", int pkg = 1) => new(trainer, pkg, start ?? PtKit.Tomorrow, []);
    private static PTWeeklySlot[] Ok(Result<PTWeeklySlot[]> x) { Assert.True(x.IsSuccess, x.ErrorCode); return x.Data!; }
    private static void Fail(Result<PTWeeklySlot[]> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }
    private static PTSession Busy(PTSessionStatus st) => new() { SessionDate = Wed, StartTime = new TimeOnly(6, 0), EndTime = new TimeOnly(7, 0), SessionStatus = st };

    [Fact] public async Task UTCID01() { var (s, _) = Setup(); var d = Ok(await s.BookingSlots("m1", Rq(), default)); Assert.Equal(3, d.Length); Assert.All(d, x => Assert.Null(x.BlockedReason)); }
    [Fact] public async Task UTCID02() { var (s, _) = Setup(slots: false); Assert.Empty(Ok(await s.BookingSlots("m1", Rq(), default))); }

    [Fact]
    public async Task UTCID03()
    {
        var (s, r) = Setup(); r.Returns("GetOccupyingSessionsAsync", new[] { Busy(PTSessionStatus.CheckoutHold) } as IReadOnlyList<PTSession>);
        Assert.Equal("Đang giữ chỗ", Ok(await s.BookingSlots("m1", Rq(), default)).Single(x => x.TemplateId == 2).BlockedReason);
    }

    [Fact]
    public async Task UTCID04()
    {
        var (s, r) = Setup(); r.Returns("GetOccupyingSessionsAsync", new[] { Busy(PTSessionStatus.Scheduled) } as IReadOnlyList<PTSession>);
        Assert.Equal("Đã có người đặt", Ok(await s.BookingSlots("m1", Rq(), default)).Single(x => x.TemplateId == 2).BlockedReason);
    }

    [Fact]
    public async Task UTCID05()
    {
        var (s, r) = Setup();
        r.Returns("GetYogaSessionsAsync", new[] { new YogaClassSchedule { ScheduledDate = Wed, StartTime = new TimeOnly(6, 0), EndTime = new TimeOnly(7, 0) } } as IReadOnlyList<YogaClassSchedule>);
        Assert.Equal("Trùng lịch PT/Yoga của bạn", Ok(await s.BookingSlots("m1", Rq(), default)).Single(x => x.TemplateId == 2).BlockedReason);
    }

    [Fact] public async Task UTCID06() { var (s, _) = Setup(); Fail(await s.BookingSlots("m1", Rq(PtKit.Today), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID07() { var (s, _) = Setup(); Fail(await s.BookingSlots("nobody", Rq(), default), "PT_FORBIDDEN"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(); Fail(await s.BookingSlots("m1", Rq(trainer: "m1"), default), "PT_NOT_FOUND"); }
    [Fact] public async Task UTCID09() { var (s, _) = Setup(); Fail(await s.BookingSlots("m1", Rq(trainer: "unknown"), default), "PT_NOT_FOUND"); }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(); Fail(await s.BookingSlots("m1", Rq(pkg: 2), default), "PT_VALIDATION"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(); Fail(await s.BookingSlots("m1", Rq(pkg: 99), default), "PT_VALIDATION"); }

    // A PT can learn with another PT, so a PT may view the slots of a different PT.
    [Fact] public async Task UTCID12() { var (s, _) = Setup(); Assert.Equal(3, Ok(await s.BookingSlots("pt2", Rq(), default)).Length); }
}

