using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests;

public sealed partial class YogaBookingTests
{
    private static PTSession PtSession(string member, DateOnly date, TimeOnly start, TimeOnly end,
        PTSessionStatus status = PTSessionStatus.Scheduled, int holdMinutes = 10) => new()
        {
            SessionDate = date,
            StartTime = start,
            EndTime = end,
            SessionStatus = status,
            PTPurchase = new PTPurchase
            {
                MemberUserId = member,
                Status = status == PTSessionStatus.CheckoutHold ? PTPurchaseStatus.PendingPayment : PTPurchaseStatus.Active,
                HoldExpiresAt = Now.AddMinutes(holdMinutes)
            }
        };

    [Theory]
    [InlineData(8, 30, 9, 30, false)]
    [InlineData(9, 0, 10, 0, false)]
    [InlineData(9, 30, 10, 30, false)]
    [InlineData(8, 0, 11, 0, false)]
    [InlineData(8, 0, 9, 0, true)]
    [InlineData(10, 0, 11, 0, true)]
    public async Task YogaBookingRejectsOverlappingPtButAllowsAdjacentSessions(int sh, int sm, int eh, int em, bool allowed)
    {
        var (repo, service, yoga) = Setup();
        repo.PtSessions.Add(PtSession("m1", Today.AddDays(3), new(sh, sm), new(eh, em)));

        var result = await service.BookAsync("m1", new YogaBookingRequest(1));

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal((409, "YOGA_MEMBER_SCHEDULE_CONFLICT"), (result.StatusCode, result.ErrorCode));
            Assert.Empty(yoga.Bookings);
            Assert.Empty(repo.Notifications);
        }
    }

    [Theory]
    [InlineData(9, 30, 10, 30, true)]
    [InlineData(8, 0, 9, 0, false)]     // ends when the class starts
    [InlineData(10, 0, 11, 0, false)]   // starts when the class ends
    public async Task MyPlanMarksTheClassBusyOnlyWhenAPtSessionOverlapsIt(int sh, int sm, int eh, int em, bool busy)
    {
        var (repo, service, yoga) = Setup();
        repo.PtSessions.Add(PtSession("m1", Today.AddDays(3), new(sh, sm), new(eh, em)));

        var plan = (await service.GetMyPlanAsync("m1")).Data!;

        if (busy) Assert.Equal([yoga.Id], plan.BusyClasses!.Keys);
        else Assert.Null(plan.BusyClasses);
    }

    [Fact]
    public async Task MyPlanHasNoBusyClassesForAUserWithoutPtSessions()
    {
        var (_, service, _) = Setup();

        Assert.Null((await service.GetMyPlanAsync("m1")).Data!.BusyClasses);
    }

    [Theory]
    [InlineData(PTSessionStatus.Scheduled, 10, false)]
    [InlineData(PTSessionStatus.ReschedulePending, 10, false)]
    [InlineData(PTSessionStatus.CheckoutHold, 10, false)]
    [InlineData(PTSessionStatus.CheckoutHold, 0, true)]
    [InlineData(PTSessionStatus.Cancelled, 10, true)]
    public async Task YogaBookingChecksLaterSessionsAndOnlyActivePtReservations(PTSessionStatus status, int holdMinutes, bool allowed)
    {
        var (repo, service, yoga) = Setup();
        yoga.Schedules.Add(new YogaClassSchedule
        {
            ScheduledDate = Today.AddDays(10),
            StartTime = new(9, 0),
            EndTime = new(10, 0)
        });
        repo.PtSessions.Add(PtSession("m1", Today.AddDays(10), new(9, 30), new(10, 30), status, holdMinutes));

        Assert.Equal(allowed, (await service.BookAsync("m1", new YogaBookingRequest(1))).IsSuccess);
    }

    [Fact]
    public async Task CancelledYogaSessionsAndOtherMembersPtDoNotBlockBooking()
    {
        var (repo, service, yoga) = Setup();
        yoga.Schedules.Add(new YogaClassSchedule
        {
            ScheduledDate = Today.AddDays(10),
            StartTime = new(9, 0),
            EndTime = new(10, 0),
            ScheduleStatus = YogaScheduleStatus.Cancelled
        });
        repo.PtSessions.Add(PtSession("m1", Today.AddDays(10), new(9, 0), new(10, 0)));
        repo.PtSessions.Add(PtSession("m2", Today.AddDays(3), new(9, 0), new(10, 0)));

        Assert.True((await service.BookAsync("m1", new YogaBookingRequest(1))).IsSuccess);
    }

    [Fact]
    public async Task WaitlistPromotionSkipsMemberWhosePtNowOverlaps()
    {
        var (repo, service, yoga) = Booked(hoursToSession: 27);
        var session = yoga.Schedules.Single();
        session.EndTime = session.StartTime.AddHours(1);
        repo.PtSessions.Add(PtSession("m2", session.ScheduledDate, session.StartTime, session.EndTime));
        repo.Waitlist.Add(new YogaWaitlist { MemberUserId = "m3", Position = 2, YogaClassScheduleId = 11 });

        Assert.True((await service.CancelAsync("m1", 5, new CancelYogaBookingRequest())).IsSuccess);

        Assert.Equal(YogaWaitlistStatus.Waiting, repo.Waitlist[0].WaitlistStatus);
        Assert.Equal(YogaWaitlistStatus.Promoted, repo.Waitlist[1].WaitlistStatus);
        Assert.Equal("m3", Assert.Single(yoga.Bookings.Where(b => b.BookingStatus == YogaBookingStatus.Confirmed)).MemberUserId);
    }
}
