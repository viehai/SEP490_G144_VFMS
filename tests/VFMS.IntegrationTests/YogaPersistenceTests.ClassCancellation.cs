using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>GBR-146: a member whose class the Manager cancelled sees the reason in My Yoga Bookings, through real EF saves.</summary>
public sealed partial class YogaPersistenceTests
{
    [Fact]
    public async Task MemberSeesTheReasonForAClassTheManagerCancelled()
    {
        await using var db = new SqliteTestContext(_options);
        await SeedYogaMembersAsync(db, "b1", "b2");
        var classId = await CreatePublishedClassAsync(db, max: 3);
        var bookings = Bookings(db);
        async Task<string?> ListedPhase() => (await new YogaClassService(new YogaRepository(db), TimeProvider.System).GetClassesAsync()).Data!.Single().Phase;
        Assert.Equal(YogaClassPhase.Published, await ListedPhase());    // waiting for its one-member minimum
        Assert.True((await bookings.BookAsync("b1", new YogaBookingRequest(classId))).IsSuccess);
        Assert.Equal(YogaClassPhase.NotStarted, await ListedPhase());   // the list query counts the confirmed booking
        var gaveUp = (await bookings.BookAsync("b2", new YogaBookingRequest(classId))).Data!.BookingId!.Value;
        Assert.True((await bookings.CancelAsync("b2", gaveUp, new CancelYogaBookingRequest())).IsSuccess);
        var own = await db.YogaBookings.SingleAsync(b => b.Id == gaveUp);   // b2 gave the seat up ten minutes earlier
        own.CancelledAt = own.CancelledAt!.Value.AddMinutes(-10);
        await db.SaveChangesAsync();

        var result = await new YogaClassService(new YogaRepository(db), TimeProvider.System)
            .CancelClassAsync(classId, new CancelYogaClassRequest("Phòng tập bảo trì"), "manager", null);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        var cancelled = Assert.Single((await bookings.GetMyBookingsAsync("b1")).Data!.Cancelled!);
        Assert.Equal(("Morning Flow", "Phòng tập bảo trì"), (cancelled.ClassName, cancelled.Reason));
        Assert.Empty((await bookings.GetMyBookingsAsync("b2")).Data!.Cancelled!);
        Assert.Equal(YogaClassStatus.Cancelled, await ClassStatusAsync(db));
    }
}
