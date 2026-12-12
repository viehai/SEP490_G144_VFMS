using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>
/// Report 5.2 "Yoga Booking" sheet, one test per IT-YBK case: book mats until the class is full,
/// put the next member on the waitlist, and place the first waiting member who can take it in a freed seat (GBR-82).
/// The class runs from tomorrow with one session in 10 days, so no cancellation here is late.
/// </summary>
public sealed partial class YogaPersistenceTests
{
    /// <summary>Members with an active yoga plan (no level, so it covers the Beginner class).</summary>
    private static async Task SeedYogaMembersAsync(VfmsDbContext db, params string[] ids)
    {
        var gym = await db.Gyms.FirstAsync();
        for (var i = 0; i < ids.Length; i++)
            db.AddRange(new ApplicationUser
            {
                UserId = ids[i],
                Gym = gym,
                Email = ids[i] + "@example.com",
                FullName = ids[i],
                PasswordHash = "x",
                PhoneNumber = $"09020000{i:D2}",
                AccountStatus = AccountStatus.Active
            }, TestSeed.Membership(ids[i], ComponentType.YOGA));
        await db.SaveChangesAsync();
    }

    private static YogaBookingService Bookings(VfmsDbContext db) => new(new YogaBookingRepository(db), TimeProvider.System);

    private static async Task<YogaClassStatus> ClassStatusAsync(VfmsDbContext db) =>
        (await db.YogaClasses.AsNoTracking().SingleAsync()).ClassStatus;

    [Fact]
    public async Task IT_YBK_01_MemberBooksAChosenMatAndTheBookingIsSaved()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1");
        var classId = await CreatePublishedClassAsync(db, max: 3);

        var result = await Bookings(db).BookAsync("b1", new YogaBookingRequest(classId, 2));

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(("Confirmed", 2), (result.Data!.Status, result.Data.MatNumber!.Value));
        var saved = await db.YogaBookings.AsNoTracking().SingleAsync();
        Assert.Equal((YogaBookingStatus.Confirmed, 2), (saved.BookingStatus, saved.MatNumber!.Value));
        Assert.Equal(await db.MemberMemberships.Where(m => m.MemberUserId == "b1").Select(m => m.OrderItemId).SingleAsync(),
            saved.OrderItemId);   // the booking is paid by the member's yoga plan
        Assert.Equal(YogaClassStatus.Open, await ClassStatusAsync(db));
    }

    [Fact]
    public async Task IT_YBK_02_BookingWithoutAMatChoiceGetsTheLowestFreeMat()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2");
        var classId = await CreatePublishedClassAsync(db, max: 3);
        var service = Bookings(db);
        Assert.True((await service.BookAsync("b1", new YogaBookingRequest(classId, 1))).IsSuccess);

        var result = await service.BookAsync("b2", new YogaBookingRequest(classId));

        Assert.Equal(2, result.Data!.MatNumber);
        Assert.Equal([1, 2], await db.YogaBookings.OrderBy(b => b.MatNumber).Select(b => b.MatNumber!.Value).ToListAsync());
    }

    [Fact]
    public async Task IT_YBK_03_LastSeatMakesTheClassFull()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2");
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var service = Bookings(db);
        Assert.True((await service.BookAsync("b1", new YogaBookingRequest(classId))).IsSuccess);

        var last = await service.BookAsync("b2", new YogaBookingRequest(classId));

        Assert.Equal("Confirmed", last.Data!.Status);
        Assert.Equal(YogaClassStatus.Full, await ClassStatusAsync(db));
        Assert.Equal(2, await db.YogaBookings.CountAsync(b => b.BookingStatus == YogaBookingStatus.Confirmed));
    }

    [Fact]
    public async Task IT_YBK_04_MembersBookingAFullClassJoinTheWaitlistInOrder()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2", "b3");
        var classId = await CreatePublishedClassAsync(db, max: 1);
        var service = Bookings(db);
        Assert.True((await service.BookAsync("b1", new YogaBookingRequest(classId))).IsSuccess);

        var second = await service.BookAsync("b2", new YogaBookingRequest(classId));
        var third = await service.BookAsync("b3", new YogaBookingRequest(classId));

        Assert.Equal(("Waitlisted", 1, (int?)null), (second.Data!.Status, second.Data.WaitlistPosition!.Value, second.Data.BookingId));
        Assert.Equal(("Waitlisted", 2), (third.Data!.Status, third.Data.WaitlistPosition!.Value));
        Assert.Equal(["b1"], await db.YogaBookings.Select(b => b.MemberUserId).ToListAsync());   // no seat for b2 or b3
        Assert.Equal(["b2", "b3"], await db.YogaWaitlists.OrderBy(w => w.Position).Select(w => w.MemberUserId).ToListAsync());
        Assert.Equal(YogaClassStatus.Full, await ClassStatusAsync(db));
    }

    [Fact]
    public async Task IT_YBK_05_CancellationPlacesTheFirstWaitingMemberInTheFreedSeat()   // GBR-82, MSG-60
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2", "b3");
        var classId = await CreatePublishedClassAsync(db, max: 1);
        var service = Bookings(db);
        var booked = (await service.BookAsync("b1", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        await service.BookAsync("b2", new YogaBookingRequest(classId));
        await service.BookAsync("b3", new YogaBookingRequest(classId));

        var cancelled = await service.CancelAsync("b1", booked, new CancelYogaBookingRequest());

        Assert.True(cancelled.IsSuccess, cancelled.ErrorMessage);
        var seat = await db.YogaBookings.AsNoTracking().SingleAsync(b => b.BookingStatus == YogaBookingStatus.Confirmed);
        Assert.Equal(("b2", 1), (seat.MemberUserId, seat.MatNumber!.Value));   // first in line, on the mat b1 gave up
        Assert.Equal(await db.MemberMemberships.Where(m => m.MemberUserId == "b2").Select(m => m.OrderItemId).SingleAsync(), seat.OrderItemId);
        Assert.Equal([YogaWaitlistStatus.Promoted, YogaWaitlistStatus.Waiting],
            await db.YogaWaitlists.AsNoTracking().OrderBy(w => w.Position).Select(w => w.WaitlistStatus).ToListAsync());
        Assert.Equal(YogaClassStatus.Full, await ClassStatusAsync(db));
        Assert.Equal("b2", (await db.Notifications.AsNoTracking().SingleAsync(n => n.Title == "Bạn đã có chỗ trong lớp yoga")).RecipientUserId);
    }

    [Fact]
    public async Task IT_YBK_06_NextCancellationPlacesTheNextMemberInLine()   // GBR-82: first come, first placed
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2", "b3");
        var classId = await CreatePublishedClassAsync(db, max: 1);
        var service = Bookings(db);
        var booked = (await service.BookAsync("b1", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        await service.BookAsync("b2", new YogaBookingRequest(classId));
        await service.BookAsync("b3", new YogaBookingRequest(classId));
        Assert.True((await service.CancelAsync("b1", booked, new CancelYogaBookingRequest())).IsSuccess);
        var placed = (await db.YogaBookings.AsNoTracking().SingleAsync(b => b.MemberUserId == "b2")).Id;

        var mine = (await service.GetMyBookingsAsync("b2")).Data!;
        Assert.Equal(("Morning Flow", "Lotus"), (Assert.Single(mine.Upcoming).ClassName, mine.Upcoming.Single().StudioName));
        Assert.Empty(mine.Waitlist);
        Assert.True((await service.CancelAsync("b2", placed, new CancelYogaBookingRequest())).IsSuccess);

        Assert.Equal("b3", (await db.YogaBookings.AsNoTracking().SingleAsync(b => b.BookingStatus == YogaBookingStatus.Confirmed)).MemberUserId);
        Assert.DoesNotContain(YogaWaitlistStatus.Waiting, await db.YogaWaitlists.AsNoTracking().Select(w => w.WaitlistStatus).ToListAsync());
        Assert.Equal(YogaClassStatus.Full, await ClassStatusAsync(db));
    }

    [Fact]
    public async Task IT_YBK_08_MemberCannotCancelOnceRegistrationHasClosed()   // GBR-83, MSG-62
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1");
        var classId = await CreatePublishedClassAsync(db, max: 1);
        var service = Bookings(db);
        var booked = (await service.BookAsync("b1", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        Assert.True(Assert.Single((await service.GetMyBookingsAsync("b1")).Data!.Upcoming).CanCancel);

        var yogaClass = await db.YogaClasses.SingleAsync();
        yogaClass.RegistrationDeadline = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.False(Assert.Single((await service.GetMyBookingsAsync("b1")).Data!.Upcoming).CanCancel);
        var refused = await service.CancelAsync("b1", booked, new CancelYogaBookingRequest());
        Assert.Equal((409, "YOGA_CANCEL_REGISTRATION_CLOSED"), (refused.StatusCode, refused.ErrorCode));
        Assert.Equal(YogaBookingStatus.Confirmed, (await db.YogaBookings.AsNoTracking().SingleAsync()).BookingStatus);
    }

    [Fact]
    public async Task IT_YBK_07_WaitingMemberWhosePlanEndedIsSkippedForTheNextOne()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "e2", "b3");
        var classId = await CreatePublishedClassAsync(db, max: 1);
        var service = Bookings(db);
        var booked = (await service.BookAsync("b1", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        await service.BookAsync("e2", new YogaBookingRequest(classId));
        await service.BookAsync("b3", new YogaBookingRequest(classId));
        var plan = await db.MemberMemberships.SingleAsync(m => m.MemberUserId == "e2");   // e2's plan ended yesterday
        (plan.EndDate, plan.MembershipStatus) = (DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(-1), MembershipStatus.Expired);
        await db.SaveChangesAsync();

        Assert.True((await service.CancelAsync("b1", booked, new CancelYogaBookingRequest())).IsSuccess);

        Assert.Null((await db.YogaWaitlists.AsNoTracking().SingleAsync(w => w.MemberUserId == "e2")).NotifiedAt);
        Assert.NotNull((await db.YogaWaitlists.AsNoTracking().SingleAsync(w => w.MemberUserId == "b3")).NotifiedAt);
        Assert.Equal("b3", (await db.Notifications.AsNoTracking().SingleAsync(n => n.Title == "Bạn đã có chỗ trong lớp yoga")).RecipientUserId);
    }
}
