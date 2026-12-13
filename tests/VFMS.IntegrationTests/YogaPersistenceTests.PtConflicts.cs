using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

public sealed partial class YogaPersistenceTests
{
    // Cách 1: PT booking checks see a user's yoga load in both trades, as the class instructor and as a booked learner.
    [Fact]
    public async Task PtBookingSeesYogaSessionsAsInstructorAndAsLearnerForEitherSide()
    {
        await using var db = new SqliteTestContext(_options);
        var gym = await db.Gyms.FirstAsync();
        db.AddRange(new ApplicationUser
        {
            UserId = "pt-learner",
            Gym = gym,
            Email = "pt-learner@example.test",
            FullName = "PT Learner",
            PhoneNumber = "0901000096",
            PasswordHash = "x",
            AccountStatus = AccountStatus.Active
        }, TestSeed.Membership("pt-learner", ComponentType.YOGA));
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var membership = await db.MemberMemberships.SingleAsync(m => m.MemberUserId == "pt-learner");
        db.YogaBookings.Add(new YogaBooking
        {
            YogaClassId = classId,
            OrderItemId = membership.OrderItemId,
            MemberUserId = "pt-learner",
            MatNumber = 1,
            BookedAt = DateTime.UtcNow,
            BookingStatus = YogaBookingStatus.Confirmed
        });
        await db.SaveChangesAsync();
        var repo = new PersonalTrainingRepository(db);
        var from = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)); var through = from.AddDays(60);

        // The Yoga Instructor is busy as the client of a PT (member side) and as the PT's own load (trainer side).
        Assert.Single(await repo.GetYogaSessionsAsync(null, "yi-1", from, through));
        Assert.Single(await repo.GetYogaSessionsAsync("yi-1", null, from, through));
        // A PT trainer who booked the class is busy on the trainer side of someone else's PT booking too.
        Assert.Single(await repo.GetYogaSessionsAsync("pt-learner", null, from, through));
        Assert.Single(await repo.GetYogaSessionsAsync(null, "pt-learner", from, through));
        Assert.Empty(await repo.GetYogaSessionsAsync("nobody", "nobody-else", from, through));
    }

    // Cách 1: a Yoga Instructor who trains with a PT cannot be scheduled to teach in that hour.
    [Fact]
    public async Task YogaSessionIsRejectedWhileTheInstructorTrainsWithAPt()
    {
        await using var db = new SqliteTestContext(_options);
        var gym = await db.Gyms.FirstAsync();
        db.Add(new ApplicationUser
        {
            UserId = "pt-coach",
            Gym = gym,
            Email = "pt-coach@example.test",
            FullName = "PT Coach",
            PhoneNumber = "0901000095",
            PasswordHash = "x",
            AccountStatus = AccountStatus.Active
        });
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var existing = await db.YogaClassSchedules.SingleAsync(s => s.YogaClassId == classId);
        var date = existing.ScheduledDate.AddDays(1);
        db.PTSessions.Add(new PTSession
        {
            PTUserId = "pt-coach",
            SessionDate = date,
            StartTime = new(9, 0),
            EndTime = new(10, 0),
            SessionStatus = PTSessionStatus.Scheduled,
            PTPurchase = new PTPurchase
            {
                MemberUserId = "yi-1",
                PTUserId = "pt-coach",
                StartDate = date,
                EndDate = date,
                Status = PTPurchaseStatus.Active,
                Order = TestSeed.PaidPTOrder("yi-1", 1)
            }
        });
        await db.SaveChangesAsync();

        var classes = new YogaClassService(new YogaRepository(db), TimeProvider.System);
        var clash = await classes.CreateSessionAsync(new YogaSessionRequest(
            classId, existing.YogaStudioId, date, new(9, 30), new(10, 30)), "manager", null);
        var free = await classes.CreateSessionAsync(new YogaSessionRequest(
            classId, existing.YogaStudioId, date, new(10, 0), new(11, 0)), "manager", null);

        Assert.Equal((409, "YOGA_SESSION_CONFLICT"), (clash.StatusCode, clash.ErrorCode));
        Assert.True(free.IsSuccess, free.ErrorMessage);
    }

    private static async Task<YogaClassSchedule> SeedClassAndPtSession(SqliteTestContext db, int ptHour,
        int daysAfterYoga = 0)
    {
        var gym = await db.Gyms.FirstAsync();
        db.AddRange(new ApplicationUser
        {
            UserId = "pt-teacher",
            Gym = gym,
            Email = "pt-teacher@example.test",
            FullName = "PT Teacher",
            PhoneNumber = "0901000098",
            PasswordHash = "x",
            AccountStatus = AccountStatus.Active
        }, new ApplicationUser
        {
            UserId = "pt-client",
            Gym = gym,
            Email = "pt-client@example.test",
            FullName = "PT Client",
            PhoneNumber = "0901000097",
            PasswordHash = "x",
            AccountStatus = AccountStatus.Active
        }, TestSeed.Membership("pt-teacher", ComponentType.YOGA), TestSeed.Membership("pt-client", ComponentType.YOGA));
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var yoga = await db.YogaClassSchedules.SingleAsync(s => s.YogaClassId == classId);
        var ptDate = yoga.ScheduledDate.AddDays(daysAfterYoga);
        db.PTSessions.Add(new PTSession
        {
            PTUserId = "pt-teacher",
            SessionDate = ptDate,
            StartTime = new(ptHour, 0),
            EndTime = new(ptHour + 1, 0),
            SessionStatus = PTSessionStatus.Scheduled,
            PTPurchase = new PTPurchase
            {
                MemberUserId = "pt-client",
                PTUserId = "pt-teacher",
                StartDate = ptDate,
                EndDate = ptDate,
                Status = PTPurchaseStatus.Active,
                HoldExpiresAt = DateTime.UtcNow.AddMinutes(10),
                Order = TestSeed.PaidPTOrder("pt-client", 1)
            }
        });
        await db.SaveChangesAsync();
        return yoga;
    }

    [Fact]
    public async Task YogaBookingRejectsAPtTrainerWhoIsTeachingAtThatTime()
    {
        await using var db = new SqliteTestContext(_options);
        var classId = (await SeedClassAndPtSession(db, 9)).YogaClassId;

        var service = new YogaBookingService(new YogaBookingRepository(db), TimeProvider.System);
        var result = await service.BookAsync("pt-teacher", new YogaBookingRequest(classId));

        Assert.Equal((409, "YOGA_MEMBER_SCHEDULE_CONFLICT"), (result.StatusCode, result.ErrorCode));
        Assert.Equal(0, await db.YogaBookings.CountAsync());
        // The timetable greys the class out for both people in the PT session: the one teaching and the one learning.
        Assert.Equal([classId], (await service.GetMyPlanAsync("pt-teacher")).Data!.BusyClasses!.Keys);
        Assert.Equal([classId], (await service.GetMyPlanAsync("pt-client")).Data!.BusyClasses!.Keys);
    }

    [Theory]
    [InlineData("pt-teacher")]
    [InlineData("pt-client")]
    public async Task MovingYogaKeepsTheOriginalTimeWhenABookedParticipantHasPt(string user)
    {
        await using var db = new SqliteTestContext(_options);
        var session = await SeedClassAndPtSession(db, 11);
        var bookings = new YogaBookingService(new YogaBookingRepository(db), TimeProvider.System);
        Assert.True((await bookings.BookAsync(user, new(session.YogaClassId))).IsSuccess);
        db.ChangeTracker.Clear();
        var classes = new YogaClassService(new YogaRepository(db), TimeProvider.System);
        var clash = new YogaSessionRequest(session.YogaClassId, session.YogaStudioId, session.ScheduledDate,
            new(11, 30), new(12, 30));
        var blocked = await classes.UpdateSessionAsync(session.Id, clash, "manager", null);
        Assert.Equal((409, "YOGA_SESSION_CONFLICT"), (blocked.StatusCode, blocked.ErrorCode));
        Assert.Contains("1 học viên", blocked.ErrorMessage);
        Assert.Equal(new TimeOnly(9, 0), (await db.YogaClassSchedules.AsNoTracking().SingleAsync()).StartTime);
        Assert.Equal(YogaBookingStatus.Confirmed, (await db.YogaBookings.SingleAsync()).BookingStatus);
        var adjacent = clash with { StartTime = new(10, 0), EndTime = new(11, 0) };
        Assert.True((await classes.UpdateSessionAsync(session.Id, adjacent, "manager", null)).IsSuccess);
    }

    [Fact]
    public async Task AddingYogaSessionsChecksExistingBookingsAndRejectsTheWholeWeeklyBatch()
    {
        await using var db = new SqliteTestContext(_options);
        var session = await SeedClassAndPtSession(db, 11, daysAfterYoga: 7);
        var bookings = new YogaBookingService(new YogaBookingRepository(db), TimeProvider.System);
        Assert.True((await bookings.BookAsync("pt-teacher", new(session.YogaClassId))).IsSuccess);
        var classes = new YogaClassService(new YogaRepository(db), TimeProvider.System);
        var date = session.ScheduledDate.AddDays(7);
        var single = await classes.CreateSessionAsync(new(session.YogaClassId, session.YogaStudioId,
            date, new(11, 0), new(12, 0)), "manager", null);
        Assert.Equal("YOGA_SESSION_CONFLICT", single.ErrorCode);
        var weekly = await classes.CreateWeeklySessionsAsync(session.YogaClassId, new(session.YogaStudioId,
            [date.DayOfWeek, date.AddDays(1).DayOfWeek], new(11, 0)), "manager", null);
        Assert.Equal("YOGA_SESSION_CONFLICT", weekly.ErrorCode);
        Assert.Equal(session.Id, (await db.YogaClassSchedules.AsNoTracking().SingleAsync()).Id);
        var booking = await db.YogaBookings.SingleAsync();
        booking.BookingStatus = YogaBookingStatus.Cancelled;
        await db.SaveChangesAsync();
        Assert.True((await classes.CreateSessionAsync(new(session.YogaClassId, session.YogaStudioId,
            date, new(11, 0), new(12, 0)), "manager", null)).IsSuccess);
    }

    [Theory]
    [InlineData(PTSessionStatus.Scheduled, 10, false)]
    [InlineData(PTSessionStatus.RescheduleRequested, 10, false)]
    [InlineData(PTSessionStatus.FreezeHold, 10, false)]
    [InlineData(PTSessionStatus.CheckoutHold, 10, false)]
    [InlineData(PTSessionStatus.CheckoutHold, -1, true)]
    [InlineData(PTSessionStatus.Cancelled, 10, true)]
    public async Task YogaBookingChecksPersistedPtReservations(PTSessionStatus status, int holdMinutes, bool allowed)
    {
        await using var db = new SqliteTestContext(_options);
        var gym = await db.Gyms.FirstAsync();
        db.AddRange(new ApplicationUser
        {
            UserId = "pt-yoga-member",
            Gym = gym,
            Email = "pt-yoga@example.test",
            FullName = "Member",
            PhoneNumber = "0901000099",
            PasswordHash = "x",
            AccountStatus = AccountStatus.Active
        }, TestSeed.Membership("pt-yoga-member", ComponentType.YOGA));
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var yoga = await db.YogaClassSchedules.SingleAsync(s => s.YogaClassId == classId);
        db.PTSessions.Add(new PTSession
        {
            PTUserId = "yi-1",
            SessionDate = yoga.ScheduledDate,
            StartTime = yoga.StartTime,
            EndTime = yoga.EndTime,
            SessionStatus = status,
            PTPurchase = new PTPurchase
            {
                MemberUserId = "pt-yoga-member",
                PTUserId = "yi-1",
                StartDate = yoga.ScheduledDate,
                EndDate = yoga.ScheduledDate,
                Status = status == PTSessionStatus.CheckoutHold ? PTPurchaseStatus.PendingPayment : PTPurchaseStatus.Active,
                HoldExpiresAt = DateTime.UtcNow.AddMinutes(holdMinutes),
                Order = TestSeed.PaidPTOrder("pt-yoga-member", 1)
            }
        });
        await db.SaveChangesAsync();

        var service = new YogaBookingService(new YogaBookingRepository(db), TimeProvider.System);
        var result = await service.BookAsync("pt-yoga-member", new YogaBookingRequest(classId));

        Assert.Equal(allowed, result.IsSuccess);
        Assert.Equal(allowed ? 1 : 0, await db.YogaBookings.CountAsync());
        if (!allowed)
            Assert.Equal((409, "YOGA_MEMBER_SCHEDULE_CONFLICT"), (result.StatusCode, result.ErrorCode));
    }
}
