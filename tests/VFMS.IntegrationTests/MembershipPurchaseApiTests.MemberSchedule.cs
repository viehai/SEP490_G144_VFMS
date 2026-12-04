using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    [Fact]
    public async Task MemberScheduleCombinesOwnPtAndYogaWithinTheRequestedWeek()
    {
        _clock.Now = new DateTimeOffset(2026, 12, 2, 5, 0, 0, TimeSpan.Zero);
        var monday = Today.AddDays(-((int)Today.DayOfWeek + 6) % 7);
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            var gym = await db.Gyms.FirstAsync();
            var contract = new PTPurchase
            {
                MemberUserId = "member", PTUserId = "buyer", StartDate = monday, EndDate = monday.AddDays(30),
                Order = TestSeed.PaidPTOrder("member", 6)
            };
            foreach (var (date, status) in new[]
            {
                (monday, PTSessionStatus.Scheduled), (monday.AddDays(1), PTSessionStatus.Cancelled),
                (monday.AddDays(2), PTSessionStatus.CheckoutHold), (monday.AddDays(7), PTSessionStatus.Scheduled),
                (monday.AddDays(3), PTSessionStatus.MakeUpPending), (monday.AddDays(4), PTSessionStatus.FreezeHold)
            })
                contract.Sessions.Add(new PTSession { PTUserId = "buyer", SessionDate = date,
                    StartTime = new(9, 0), EndTime = new(10, 0), SessionStatus = status });
            db.PTPurchases.Add(contract);
            var membership = TestSeed.Membership("member", ComponentType.YOGA);
            db.MemberMemberships.Add(membership);
            var yoga = new YogaClass
            {
                ClassName = "Member Flow", InstructorUserId = "buyer", ClassStatus = YogaClassStatus.Open,
                YogaClassType = new YogaClassType { TypeName = "Flow" }
            };
            yoga.Bookings.Add(new YogaBooking { MemberUserId = "member", OrderItem = membership.OrderItem,
                BookingStatus = YogaBookingStatus.Confirmed, StartDate = monday.AddDays(1), EndDate = monday.AddDays(6) });
            var studio = new YogaStudio { Gym = gym, StudioName = "Lotus" };
            foreach (var (date, status) in new[]
            {
                (monday, YogaScheduleStatus.Scheduled), (monday.AddDays(1), YogaScheduleStatus.Scheduled),
                (monday.AddDays(3), YogaScheduleStatus.Cancelled), (monday.AddDays(4), YogaScheduleStatus.Rescheduled),
                (monday.AddDays(6), YogaScheduleStatus.Scheduled),
                (monday.AddDays(7), YogaScheduleStatus.Scheduled)
            })
                yoga.Schedules.Add(new YogaClassSchedule { YogaStudio = studio, ScheduledDate = date,
                    StartTime = new(17, 30), EndTime = new(18, 30), ScheduleStatus = status,
                    InstructorUserId = date == monday.AddDays(6) ? "gift" : null });
            db.YogaClasses.Add(yoga);
            await db.SaveChangesAsync();
        }
        using var member = Client("member", "Member");
        using var response = await member.GetAsync($"/api/pt/member-schedule?from={monday:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var slots = (await response.Content.ReadFromJsonAsync<JsonElement[]>())!;
        Assert.Equal(3, slots.Length);
        Assert.Equal(new[] { "PT", "Yoga", "Yoga" }, slots.Select(s => s.GetProperty("serviceType").GetString()));
        Assert.Equal(new[] { monday, monday.AddDays(1), monday.AddDays(6) },
            slots.Select(s => DateOnly.Parse(s.GetProperty("date").GetString()!)));
        Assert.All(slots, s => Assert.False(string.IsNullOrWhiteSpace(s.GetProperty("trainerName").GetString())));
        Assert.Equal("Lotus", slots[1].GetProperty("location").GetString());
        Assert.Equal("gift", slots[2].GetProperty("trainerName").GetString());
        Assert.Equal("AwaitingAttendance", slots[0].GetProperty("status").GetString());

        using var other = Client("gift", "Customer");
        Assert.Empty((await other.GetFromJsonAsync<JsonElement[]>($"/api/pt/member-schedule?from={monday:yyyy-MM-dd}"))!);
        using var invalid = await member.GetAsync($"/api/pt/member-schedule?from={monday.AddDays(1):yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Theory]
    [InlineData(null, null, HttpStatusCode.Unauthorized)]
    [InlineData("staff", "Staff", HttpStatusCode.Forbidden)]
    [InlineData("locked", "Customer", HttpStatusCode.Forbidden)]
    public async Task MemberScheduleRequiresAnActiveLearner(string? user, string? role, HttpStatusCode status)
    {
        using var client = Client(user, role);
        using var response = await client.GetAsync("/api/pt/member-schedule?from=2026-11-23");
        Assert.Equal(status, response.StatusCode);
    }
}
