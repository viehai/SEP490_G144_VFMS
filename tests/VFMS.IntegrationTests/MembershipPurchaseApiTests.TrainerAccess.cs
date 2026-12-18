using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Contracts.CheckIn;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    private const string TrainerAccessRoute = "/api/trainer-gym-access";

    [Theory]
    [InlineData("pt-trainer", "PT", false)]
    [InlineData("yoga-trainer", "YogaInstructor", true)]
    public async Task TrainerCanUseTheKioskWithoutAMembershipAndLeaveAfterAccessIsRevoked(
        string trainerId, string role, bool useFace)
    {
        using var trainer = Client(trainerId, role);
        using var manager = Client("manager", "Manager");
        using var staff = Client("staff", "Staff");
        var today = Today;
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            var gym = await db.Gyms.SingleAsync(g => g.GymName == "VFMS");
            gym.OpenTime = new TimeOnly(6, 0);
            gym.CloseTime = new TimeOnly(22, 0);
            await db.SaveChangesAsync();
        }

        _clock.Now = LocalTime(today, new TimeOnly(5, 59));
        var code = await trainer.GetFromJsonAsync<MemberQrResponse>("/api/my-qr");
        var descriptor = Enumerable.Repeat(0.01f, 128).ToArray();
        if (useFace)
        {
            using var enrolled = await trainer.PutAsJsonAsync("/api/face-profile", new RegisterFaceRequest(descriptor, true));
            Assert.Equal(HttpStatusCode.Created, enrolled.StatusCode);
        }
        var scan = useFace ? new KioskScanRequest(descriptor, null) : new KioskScanRequest(null, code!.Token);
        const string kiosk = "/api/kiosk/scan";
        using var tooEarly = await staff.PostAsJsonAsync(kiosk, scan);
        Assert.Equal(HttpStatusCode.Forbidden, tooEarly.StatusCode);
        Assert.Contains("TRAINER_ACCESS_GYM_CLOSED", await tooEarly.Content.ReadAsStringAsync());

        _clock.Now = LocalTime(today, new TimeOnly(6, 0));
        using var entered = await staff.PostAsJsonAsync(kiosk, scan);
        Assert.True(entered.StatusCode == HttpStatusCode.Created, await entered.Content.ReadAsStringAsync());
        var entry = (await entered.Content.ReadFromJsonAsync<KioskScanResultResponse>())!.CheckIn!;
        Assert.Equal(trainerId, entry.MemberUserId);
        Assert.Null(entry.ValidThrough);
        var active = await staff.GetFromJsonAsync<ActiveCheckInsResponse>("/api/check-ins/active");
        Assert.Equal(trainerId, Assert.Single(active!.Items).MemberUserId);
        Assert.Equal(1, active.CurrentOccupancy);

        var accessPath = $"{TrainerAccessRoute}/{trainerId}";
        using var forbidden = await staff.PutAsJsonAsync(accessPath, new SetTrainerGymAccessRequest(false));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var revoked = await manager.PutAsJsonAsync(accessPath, new SetTrainerGymAccessRequest(false));
        Assert.False((await revoked.Content.ReadFromJsonAsync<TrainerGymAccessResponse>())!.Enabled);
        using var again = await manager.PutAsJsonAsync(accessPath, new SetTrainerGymAccessRequest(false));
        again.EnsureSuccessStatusCode();
        _clock.Now = LocalTime(today, new TimeOnly(6, 20));
        using var left = await staff.PostAsJsonAsync(kiosk, scan);
        Assert.Equal(entry.CheckInId, (await left.Content.ReadFromJsonAsync<KioskScanResultResponse>())!.CheckOut!.CheckInId);
        Assert.Equal(0, (await staff.GetFromJsonAsync<ActiveCheckInsResponse>("/api/check-ins/active"))!.CurrentOccupancy);
        using var denied = await staff.PostAsJsonAsync(kiosk, scan);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("TRAINER_ACCESS_REVOKED", await denied.Content.ReadAsStringAsync());

        using var restored = await manager.PutAsJsonAsync(accessPath, new SetTrainerGymAccessRequest(true));
        Assert.True((await restored.Content.ReadFromJsonAsync<TrainerGymAccessResponse>())!.Enabled);
        _clock.Now = LocalTime(today, new TimeOnly(22, 0));
        using var closed = await staff.PostAsJsonAsync(kiosk, scan);
        Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);
        Assert.Contains("TRAINER_ACCESS_GYM_CLOSED", await closed.Content.ReadAsStringAsync());

        await using var stored = _app.Services.CreateAsyncScope();
        var persist = stored.ServiceProvider.GetRequiredService<VfmsDbContext>();
        var notices = await persist.Notifications.Where(n => n.RecipientUserId == trainerId && n.EntityType == "TrainerGymAccess")
            .OrderBy(n => n.Id).Select(n => n.NotificationType).ToListAsync();
        Assert.Equal(["TrainerAccessRevoked", "TrainerAccessRestored"], notices);
        var visit = await persist.CheckIns.SingleAsync(c => c.MemberUserId == trainerId);
        Assert.Null(visit.MemberMembershipId);
        Assert.Equal(CheckInStatus.CheckedOut, visit.Status);
        Assert.Equal(useFace ? CheckInMethod.FaceRecognition : CheckInMethod.QRCode, visit.CheckoutMethod);
    }

    [Theory]
    [InlineData("yoga-trainer", false, "Customer")]
    [InlineData("buyer", true, "Member")]
    public async Task EndingTrainerEmploymentRestoresTheRoleFromOwnedGymMembership(string trainerId, bool hasGym, string expectedRole)
    {
        using var manager = Client("manager", "Manager");
        using var staff = Client("staff", "Staff");
        if (hasGym)
        {
            using var purchaser = Client(trainerId, "Customer");
            var bought = await ReadAsync(await purchaser.PostAsJsonAsync(Route, Purchase([new(_basic)])), HttpStatusCode.Created);
            using var paid = await NotifyAsync(bought, id: 825);
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            var membership = Assert.Single(await ListOwnedMembershipsAsync(purchaser));
            await ActivateMembershipAsync(purchaser, membership.MembershipId, Today);
        }

        var path = $"{TrainerAccessRoute}/{trainerId}/end-employment";
        using var forbidden = await staff.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var ended = await manager.PostAsync(path, null);
        Assert.True(ended.StatusCode == HttpStatusCode.OK, await ended.Content.ReadAsStringAsync());
        Assert.Equal(expectedRole, (await ended.Content.ReadFromJsonAsync<EndTrainerEmploymentResponse>())!.Role);

        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        Assert.Equal([expectedRole], await RolesAsync(db, trainerId));
        Assert.True((await db.ApplicationUsers.SingleAsync(u => u.UserId == trainerId)).AccessVersion > 0);
        Assert.Equal(hasGym, await db.MemberMemberships.AnyAsync(m => m.MemberUserId == trainerId));
        Assert.DoesNotContain((await manager.GetFromJsonAsync<TrainerGymAccessResponse[]>(TrainerAccessRoute))!,
            t => t.UserId == trainerId);
    }
}
