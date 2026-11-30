using VFMS.Application.Services;
using VFMS.Domain.Entities;

namespace VFMS.UnitTests;

// UC 5.6 step 8 / UC 5.7 Step 2.2 / GBR-106: 48 hours after payment, within opening hours (Vietnam time, UTC+7).
public class LockerKeyPickupDeadlineTests
{
    private static DateTime Vn(int day, int hour, int minute) => new DateTime(2026, 11, day, hour, minute, 0, DateTimeKind.Utc).AddHours(-7);

    [Theory]
    [InlineData(10, 9, 0, 12, 9, 0)]     // 48h lands inside 06:00-22:00: exactly paid + 48h
    [InlineData(10, 6, 0, 12, 6, 0)]     // opening-time boundary is allowed
    [InlineData(10, 22, 0, 12, 22, 0)]   // closing-time boundary is allowed
    [InlineData(10, 22, 1, 12, 22, 0)]   // just after closing: back to closing time that day
    [InlineData(10, 23, 30, 12, 22, 0)]
    [InlineData(10, 5, 59, 11, 22, 0)]   // before opening: back to previous day's closing time
    [InlineData(10, 0, 0, 11, 22, 0)]
    public void DeadlineIsPaidPlus48HoursWithinOpeningHours(int payDay, int payHour, int payMinute, int dueDay, int dueHour, int dueMinute)
    {
        var gym = new Gym { OpenTime = new(6, 0), CloseTime = new(22, 0) };
        Assert.Equal(Vn(dueDay, dueHour, dueMinute), LockerService.KeyPickupDeadline(Vn(payDay, payHour, payMinute), gym));
    }

    // Open 18:00 -> 02:00 next day (CloseTime < OpenTime): open hours wrap past midnight.
    [Theory]
    [InlineData(10, 20, 0, 12, 20, 0)]   // 48h lands inside the evening part
    [InlineData(10, 1, 0, 12, 1, 0)]     // ...or the after-midnight part
    [InlineData(10, 2, 0, 12, 2, 0)]     // closing boundary is allowed
    [InlineData(10, 12, 0, 12, 2, 0)]    // daytime gap: back to the closing time at 02:00 that day
    [InlineData(10, 17, 59, 12, 2, 0)]
    [InlineData(10, 2, 1, 12, 2, 0)]
    public void GymOpenPastMidnightKeepsTheDeadlineInsideItsOpeningHours(int payDay, int payHour, int payMinute, int dueDay, int dueHour, int dueMinute)
    {
        var gym = new Gym { OpenTime = new(18, 0), CloseTime = new(2, 0) };
        Assert.Equal(Vn(dueDay, dueHour, dueMinute), LockerService.KeyPickupDeadline(Vn(payDay, payHour, payMinute), gym));
    }

    [Fact]
    public void GymWithoutCloseTimeUsesTheEndOfTheDay()
    {
        var gym = new Gym();
        Assert.Equal(Vn(12, 14, 0), LockerService.KeyPickupDeadline(Vn(10, 14, 0), gym));
        Assert.Equal(Vn(12, 23, 59), LockerService.KeyPickupDeadline(Vn(10, 23, 59), gym));
    }
}
