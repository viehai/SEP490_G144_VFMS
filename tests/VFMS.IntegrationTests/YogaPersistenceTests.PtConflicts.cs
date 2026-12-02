using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

public sealed partial class YogaPersistenceTests
{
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
            UserId = "pt-yoga-member", Gym = gym, Email = "pt-yoga@example.test", FullName = "Member",
            PhoneNumber = "0901000099", PasswordHash = "x", AccountStatus = AccountStatus.Active
        }, TestSeed.Membership("pt-yoga-member", ComponentType.YOGA));
        await db.SaveChangesAsync();
        var classId = await CreatePublishedClassAsync(db, max: 2);
        var yoga = await db.YogaClassSchedules.SingleAsync(s => s.YogaClassId == classId);
        db.PTSessions.Add(new PTSession
        {
            PTUserId = "yi-1", SessionDate = yoga.ScheduledDate, StartTime = yoga.StartTime, EndTime = yoga.EndTime,
            SessionStatus = status,
            PTPurchase = new PTPurchase
            {
                MemberUserId = "pt-yoga-member", PTUserId = "yi-1",
                StartDate = yoga.ScheduledDate, EndDate = yoga.ScheduledDate,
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
