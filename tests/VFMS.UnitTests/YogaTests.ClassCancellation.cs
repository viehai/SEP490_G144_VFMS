using VFMS.Application.Services;
using VFMS.Contracts.Yoga;
using VFMS.Contracts.Yoga.Validators;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests;

/// <summary>
/// GBR-146: the Manager cancels a class only before its first session starts, with a reason members see.
/// GBR-81: a class below its minimum when registration closes is cancelled by the system.
/// The clock is Monday 02/11/2026 10:00 gym time.
/// </summary>
public sealed partial class YogaTests
{
    private static YogaRepositoryFake OpenClassWithFirstSession(TimeOnly start, out YogaClass yogaClass, out YogaClassSchedule session)
    {
        var repo = Seeded(out yogaClass, out var studio);
        yogaClass.ClassStatus = YogaClassStatus.Open;
        session = Session(10, studio, yogaClass, Today, start, start.AddHours(1));
        yogaClass.Schedules.Add(session);
        return repo;
    }

    [Fact]
    public async Task ClassWhoseFirstSessionStartedCannotBeCancelled()   // GBR-146, MSG-58
    {
        var repo = OpenClassWithFirstSession(new(9, 0), out var yogaClass, out _);   // started at 09:00
        var service = new YogaClassService(repo, Clock);

        var result = await service.CancelClassAsync(yogaClass.Id, new CancelYogaClassRequest("Thiếu học viên"), "manager", null);

        Assert.Equal((409, "YOGA_CLASS_STARTED", YogaClassService.ClassStartedMessage), (result.StatusCode, result.ErrorCode, result.ErrorMessage));
        Assert.Equal(YogaClassStatus.Open, yogaClass.ClassStatus);
        Assert.Empty(repo.Notifications);
    }

    [Fact]
    public async Task ClassStartingLaterTodayCanStillBeCancelledAndKeepsTheReason()   // GBR-146
    {
        var repo = OpenClassWithFirstSession(new(10, 1), out var yogaClass, out _);   // starts one minute from now
        yogaClass.Schedules.First().Waitlists.Add(new YogaWaitlist { MemberUserId = "w1", WaitlistStatus = YogaWaitlistStatus.Waiting });
        var service = new YogaClassService(repo, Clock);

        var result = await service.CancelClassAsync(yogaClass.Id, new CancelYogaClassRequest("  Huấn luyện viên ốm  "), "manager", null);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(("Cancelled", "Huấn luyện viên ốm"), (result.Data!.Status, result.Data.CancellationReason));
        Assert.Equal(YogaWaitlistStatus.Expired, yogaClass.Schedules.First().Waitlists.Single().WaitlistStatus);
        Assert.Equal(["pt-1", "w1"], repo.Notifications.Select(n => n.RecipientUserId).Order());
        Assert.All(repo.Notifications, n => Assert.EndsWith("Lý do: Huấn luyện viên ốm", n.Message));
    }

    [Theory]
    [InlineData(10, 1, 2, YogaClassPhase.Published)]    // 2 of the minimum 3 members: still waiting
    [InlineData(10, 1, 3, YogaClassPhase.NotStarted)]   // minimum reached, first session not started
    [InlineData(10, 0, 0, YogaClassPhase.InProgress)]   // the first session starts exactly now, whatever the count
    public async Task PublishedClassShowsOneStatus(int hour, int minute, int confirmed, string phase)
    {
        var repo = OpenClassWithFirstSession(new(hour, minute), out var yogaClass, out _);
        for (var i = 1; i <= confirmed; i++)
            yogaClass.Bookings.Add(new YogaBooking { Id = i, MemberUserId = $"m{i}", BookingStatus = YogaBookingStatus.Confirmed });
        yogaClass.Bookings.Add(new YogaBooking { Id = 99, MemberUserId = "gone", BookingStatus = YogaBookingStatus.Cancelled });   // not counted

        var result = await new YogaClassService(repo, Clock).GetClassAsync(yogaClass.Id);

        Assert.Equal(phase, result.Data!.Phase);
    }

    [Fact]
    public async Task CancelledSessionDoesNotCountAsTheClassStart()
    {
        var repo = OpenClassWithFirstSession(new(9, 0), out var yogaClass, out var early);
        early.ScheduleStatus = YogaScheduleStatus.Cancelled;
        yogaClass.Schedules.Add(Session(11, repo.Studios[0], yogaClass, Today.AddDays(1), new(9, 0), new(10, 0)));

        var result = await new YogaClassService(repo, Clock).GetClassAsync(yogaClass.Id);

        Assert.Equal(YogaClassPhase.Published, result.Data!.Phase);   // not started (no members yet), not in progress
    }

    [Fact]
    public async Task DraftClassHasNoPhase()
    {
        var repo = Seeded(out var yogaClass, out _);

        Assert.Null((await new YogaClassService(repo, Clock).GetClassAsync(yogaClass.Id)).Data!.Phase);
    }

    [Fact]
    public async Task ClassBelowItsMinimumIsCancelledWhenRegistrationCloses()   // GBR-81
    {
        var repo = OpenClassWithFirstSession(new(18, 0), out var yogaClass, out _);
        yogaClass.RegistrationDeadline = new DateTime(2026, 11, 2, 2, 0, 0, DateTimeKind.Utc);   // closed an hour ago
        yogaClass.Bookings.Add(new YogaBooking { Id = 1, MemberUserId = "m1", BookingStatus = YogaBookingStatus.Confirmed });
        var later = Class("pt-2");
        later.ClassStatus = YogaClassStatus.Open;
        later.RegistrationDeadline = new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc);
        repo.Classes.Add(later);

        var next = await new YogaClassService(repo, Clock).CancelUnderfilledClassesAsync();

        Assert.Equal(YogaClassStatus.Cancelled, yogaClass.ClassStatus);
        Assert.Equal("Lớp không đủ số học viên tối thiểu (1/3) khi hết hạn đăng ký.", yogaClass.CancellationReason);
        Assert.Equal(YogaBookingStatus.Cancelled, yogaClass.Bookings.Single().BookingStatus);
        Assert.Equal(["m1", "pt-1"], repo.Notifications.Select(n => n.RecipientUserId).Order());
        Assert.Null(repo.Audits.Single().ActorUserId);   // done by the system
        Assert.Equal(later.RegistrationDeadline, next);       // the worker sleeps until then
        Assert.Equal(YogaClassStatus.Open, later.ClassStatus);
    }

    [Fact]
    public async Task ClassThatReachedItsMinimumIsKeptWhenRegistrationCloses()   // GBR-81
    {
        var repo = OpenClassWithFirstSession(new(18, 0), out var yogaClass, out _);
        yogaClass.RegistrationDeadline = new DateTime(2026, 11, 2, 2, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= yogaClass.MinParticipants; i++)
            yogaClass.Bookings.Add(new YogaBooking { Id = i, MemberUserId = $"m{i}", BookingStatus = YogaBookingStatus.Confirmed });

        var next = await new YogaClassService(repo, Clock).CancelUnderfilledClassesAsync();

        Assert.Equal(YogaClassStatus.Open, yogaClass.ClassStatus);
        Assert.Null(next);
        Assert.Empty(repo.Notifications);
    }

    [Fact]
    public async Task WaitlistOfAKeptClassIsClosedWhenRegistrationCloses()   // GBR-147, MSG-61
    {
        var repo = OpenClassWithFirstSession(new(18, 0), out var yogaClass, out var session);
        yogaClass.ClassStatus = YogaClassStatus.Full;
        yogaClass.RegistrationDeadline = new DateTime(2026, 11, 2, 2, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= yogaClass.MinParticipants; i++)
            yogaClass.Bookings.Add(new YogaBooking { Id = i, MemberUserId = $"m{i}", BookingStatus = YogaBookingStatus.Confirmed });
        session.Waitlists.Add(new YogaWaitlist { MemberUserId = "w1", Position = 1, WaitlistStatus = YogaWaitlistStatus.Waiting });
        session.Waitlists.Add(new YogaWaitlist { MemberUserId = "w0", Position = 0, WaitlistStatus = YogaWaitlistStatus.Promoted });   // already placed

        await new YogaClassService(repo, Clock).CancelUnderfilledClassesAsync();

        Assert.Equal(YogaClassStatus.Full, yogaClass.ClassStatus);   // the class itself goes ahead
        Assert.Equal([YogaWaitlistStatus.Promoted, YogaWaitlistStatus.Expired], session.Waitlists.OrderBy(w => w.Position).Select(w => w.WaitlistStatus));
        var notice = Assert.Single(repo.Notifications);
        Assert.Equal("w1", notice.RecipientUserId);
        Assert.Contains("hết hạn đăng ký", notice.Message);
    }

    [Fact]
    public async Task StartedClassIsNotAutoCancelledEvenBelowItsMinimum()   // deadline later on the first day (GBR-81)
    {
        var repo = OpenClassWithFirstSession(new(9, 0), out var yogaClass, out _);
        yogaClass.RegistrationDeadline = new DateTime(2026, 11, 2, 2, 30, 0, DateTimeKind.Utc);   // 09:30, after the 09:00 start

        await new YogaClassService(repo, Clock).CancelUnderfilledClassesAsync();

        Assert.Equal(YogaClassStatus.Open, yogaClass.ClassStatus);
    }

    [Fact]
    public async Task InstructorsOfACancelledClassGetTheReason()   // GBR-146: the class instructor and a substitute on a session
    {
        var repo = OpenClassWithFirstSession(new(18, 0), out var yogaClass, out _);
        var covered = Session(11, repo.Studios[0], yogaClass, Today.AddDays(2), new(18, 0), new(19, 0));
        covered.InstructorUserId = "pt-9";
        yogaClass.Schedules.Add(covered);
        var service = new YogaClassService(repo, Clock);

        await service.CancelClassAsync(yogaClass.Id, new CancelYogaClassRequest("Phòng tập bảo trì"), "manager", null);

        Assert.Equal(["pt-1", "pt-9"], repo.Notifications.Select(n => n.RecipientUserId).Order());
        foreach (var instructor in new[] { "pt-1", "pt-9" })
            Assert.Equal("Phòng tập bảo trì", Assert.Single((await service.GetAssignedCancelledClassesAsync(instructor)).Data!).Reason);
        Assert.Empty((await service.GetAssignedCancelledClassesAsync("pt-2")).Data!);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task PublishedClassNeedsACancelReason(string? reason)   // GBR-146: its members are told why
    {
        var repo = OpenClassWithFirstSession(new(18, 0), out var yogaClass, out _);

        var result = await new YogaClassService(repo, Clock).CancelClassAsync(yogaClass.Id, new CancelYogaClassRequest(reason), "manager", null);

        Assert.Equal((400, "YOGA_CANCEL_REASON_REQUIRED"), (result.StatusCode, result.ErrorCode));
        Assert.Equal(YogaClassStatus.Open, yogaClass.ClassStatus);
    }

    [Fact]
    public async Task DraftClassCanBeCancelledWithoutAReason()   // GBR-146: no members yet
    {
        var repo = Seeded(out var yogaClass, out _);   // Draft

        var result = await new YogaClassService(repo, Clock).CancelClassAsync(yogaClass.Id, new CancelYogaClassRequest(), "manager", null);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(("Cancelled", null), (result.Data!.Status, result.Data.CancellationReason));
        Assert.All(repo.Notifications, n => Assert.DoesNotContain("Lý do", n.Message));
    }

    [Fact]
    public void CancelReasonIsAtMost500Characters()
    {
        var validator = new CancelYogaClassRequestValidator();
        Assert.True(validator.Validate(new CancelYogaClassRequest(new string('a', 500))).IsValid);
        Assert.False(validator.Validate(new CancelYogaClassRequest(new string('a', 501))).IsValid);
    }
}
