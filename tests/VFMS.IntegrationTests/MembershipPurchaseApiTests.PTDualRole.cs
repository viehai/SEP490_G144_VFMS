using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Contracts.Common;
using VFMS.Contracts.Dashboards;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    // member learns from pt-trainer, who also learns from buyer. Only PT is assigned to pt-trainer.
    private async Task<(PTBookingRequest Teaching, PTBookingRequest Learning)> DualRoleBookings(
        HttpClient pt, int teachingHour = 18, int credits = 12)
    {
        var learning = await PreparePTCheckout(credits);
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            db.TrainerProfiles.Add(new TrainerProfile
            {
                PTUserId = "pt-trainer", TrainerRoleId = _ptTrainerRole,
                Level = TrainerLevel.Senior, AcceptingNewMembers = true
            });
            await db.SaveChangesAsync();
        }

        var times = new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }
            .Select(day => new PTSlotInput(day, new TimeOnly(teachingHour, 0))).ToArray();
        using var publish = await pt.PutAsJsonAsync("/api/pt/availability", new PTPublishRequest(times));
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        var slots = await pt.GetFromJsonAsync<PTWeeklySlot[]>("/api/pt/trainers/pt-trainer/weekly-template");
        var teaching = learning with { TrainerId = "pt-trainer", TemplateIds = slots!.Select(s => s.TemplateId).ToArray() };
        return (teaching, learning);
    }

    [Theory]
    [InlineData(true, "PT_MEMBER_SCHEDULE_CONFLICT")]
    [InlineData(false, "PT_TRAINER_SLOT_UNAVAILABLE")]
    public async Task TeachingAndLearningCannotOverlapInEitherBookingOrder(bool teachesFirst, string error)
    {
        using var pt = Client("pt-trainer", "PT");
        using var member = Client("member", "Member");
        var (teaching, learning) = await DualRoleBookings(pt);
        await ActivatedPTContract(teachesFirst ? member : pt, teachesFirst ? teaching : learning);

        var client = teachesFirst ? pt : member;
        var request = teachesFirst ? learning : teaching;
        using var grid = await client.PostAsJsonAsync("/api/pt/schedule/booking-slots",
            new PTBookingSlotsRequest(request.TrainerId, request.PackageId, request.StartDate, request.TemplateIds));
        var slots = (await grid.Content.ReadFromJsonAsync<PTWeeklySlot[]>())!;
        Assert.All(request.TemplateIds, id => Assert.NotNull(slots.Single(slot => slot.TemplateId == id).BlockedReason));
        using var blocked = await client.PostAsJsonAsync("/api/pt/purchases", request);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains(error, await blocked.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AdjacentTeachingAndLearningAreAllowedButARescheduleIntoTeachingIsBlocked()
    {
        using var pt = Client("pt-trainer", "PT");
        using var member = Client("member", "Member");
        var (teaching, learning) = await DualRoleBookings(pt, teachingHour: 19);
        var (_, contract) = await ActivatedPTContract(pt, learning);
        using var adjacent = await member.PostAsJsonAsync("/api/pt/purchases", teaching);
        Assert.Equal(HttpStatusCode.Created, adjacent.StatusCode);

        var first = contract.Sessions.First();
        using var teacher = Client("buyer", "PT");
        var published = (await teacher.GetFromJsonAsync<PTSlotInput[]>("/api/pt/availability"))!;
        using var update = await teacher.PutAsJsonAsync("/api/pt/availability",
            new PTPublishRequest([.. published, new PTSlotInput(first.Date.DayOfWeek, first.EndTime)]));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var options = await pt.GetFromJsonAsync<PTRescheduleSlot[]>($"/api/pt/sessions/{first.Id}/reschedule-options");
        Assert.Contains(options!, s => s.Date == first.Date && s.StartTime == first.EndTime &&
            s.Status == "Busy" && s.Reason == "Bạn đã có lịch dạy PT");
        using var move = await pt.PostAsJsonAsync($"/api/pt/sessions/{first.Id}/reschedule-request",
            new PTRescheduleRequest(first.Date, first.EndTime));
        Assert.Equal(HttpStatusCode.Conflict, move.StatusCode);
        Assert.Contains("PT_MEMBER_SCHEDULE_CONFLICT", await move.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DelayedPTTransferCannotOverrideNewTeachingOrAnotherLearningContract(bool nowTeaching)
    {
        using var pt = Client("pt-trainer", "PT");
        using var member = Client("member", "Member");
        var (teaching, learning) = await DualRoleBookings(pt);
        using var hold = await pt.PostAsJsonAsync("/api/pt/purchases", learning);
        Assert.Equal(HttpStatusCode.Created, hold.StatusCode);
        var qr = await IssueQr(pt, (await hold.Content.ReadFromJsonAsync<PTCheckoutResponse>())!);
        var transferredAt = new DateTimeOffset(qr.ExpiresAt).AddMinutes(-14);
        _clock.Now = new DateTimeOffset(qr.HoldExpiresAt).AddMinutes(1);

        // The second learner booking has different dates, so only the one-contract rule can stop it.
        using var next = nowTeaching
            ? await member.PostAsJsonAsync("/api/pt/purchases", teaching)
            : await pt.PostAsJsonAsync("/api/pt/purchases", learning with { StartDate = learning.StartDate.AddDays(35) });
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        var replacement = (await next.Content.ReadFromJsonAsync<PTCheckoutResponse>())!;
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        // Order.CreatedAt uses wall time. Align the new hold with the advanced service clock.
        var until = _clock.Now.UtcDateTime.AddMinutes(15);
        await db.PTPurchases.Where(p => p.Id == replacement.ContractId)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.HoldExpiresAt, until));

        using var transfer = await NotifyTransferAsync(qr.VietQr!.TransferContent, qr.AmountDue, 141, transferredAt);
        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        var original = await db.PTPurchases.Include(p => p.Sessions).SingleAsync(p => p.Id == qr.ContractId);
        Assert.Equal(PTPurchaseStatus.Expired, original.Status);
        Assert.All(original.Sessions, s => Assert.Equal(PTSessionStatus.Cancelled, s.SessionStatus));
        Assert.Equal(qr.AmountDue, (await db.PaymentTransactions.SingleAsync()).RefundAmount);
        Assert.Equal(PTPurchaseStatus.PendingPayment, (await db.PTPurchases.SingleAsync(p => p.Id == replacement.ContractId)).Status);

        var inbox = (await pt.GetFromJsonAsync<DashboardInbox>(NotificationsRoute))!;
        var history = (await pt.GetFromJsonAsync<PagedResponse<DashboardNotice>>($"{NotificationsRoute}/history?page=1"))!;
        foreach (var notices in new[] { inbox.Recent.AsEnumerable(), history.Items.AsEnumerable() })
        {
            var refund = Assert.Single(notices, n => n.EntityType == nameof(PTPurchase) && n.EntityId == qr.ContractId);
            Assert.Equal(DashboardNoticeTargets.PTCheckout, refund.TargetType);
            Assert.Equal(qr.OrderNumber, refund.PTOrderNumber);
            Assert.Null(refund.ContractId);
        }
        var checkout = (await pt.GetFromJsonAsync<PTCheckoutResponse>($"/api/pt/purchases/{qr.OrderNumber}"))!;
        Assert.Equal("RefundPending", checkout.Status);
        Assert.Equal(qr.AmountDue, Assert.Single(checkout.Refunds!).Amount);
    }

    [SqlServerMigrationFact]
    public async Task DelayedPTTransferRechecksTheLearnersTeachingScheduleOnSqlServer()
    {
        await using var database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await _app.DisposeAsync();
        await StartApplicationAsync(database.ConnectionString);
        await DelayedPTTransferCannotOverrideNewTeachingOrAnotherLearningContract(nowTeaching: true);
    }

    [Fact]
    public async Task ATeachingHoldCanMoveOneOfFiveLearningSessions()
    {
        using var pt = Client("pt-trainer", "PT");
        using var member = Client("member", "Member");
        var (teaching, learning) = await DualRoleBookings(pt, credits: 5);
        using var hold = await member.PostAsJsonAsync("/api/pt/purchases", teaching);
        Assert.Equal(HttpStatusCode.Created, hold.StatusCode);
        var lastTeachingDay = teaching.StartDate.AddDays(9);
        using var preview = await pt.PostAsJsonAsync("/api/pt/schedule/preview", learning with { StartDate = lastTeachingDay });
        var plan = (await preview.Content.ReadFromJsonAsync<PTBookingPreview>())!;
        Assert.Equal(lastTeachingDay, Assert.Single(plan.Skipped).Date);
        Assert.Equal(5, plan.Sessions.Count);
        Assert.All(plan.Sessions, slot => Assert.True(slot.Date > lastTeachingDay));
    }

    [Fact]
    public async Task NotificationsResolveTheContractSideInInboxAndHistory()
    {
        using var learner = Client("pt-trainer", "PT");
        using var teacher = Client("buyer", "PT");
        using var manager = Client("manager", "Manager");
        var (id, contract) = await ActivatedPTContract(learner);
        using var request = await learner.SubmitFreezeAsync($"/api/pt/contracts/{id}/freezes",
            PTFreezeTestDocument.Request(contract.StartDate, contract.StartDate.AddDays(7), "Travel"));
        Assert.Equal(HttpStatusCode.Created, request.StatusCode);
        var freeze = (await request.Content.ReadFromJsonAsync<PTFreezeResponse>())!;
        using var reject = await manager.PostAsJsonAsync($"/api/pt/manager/freezes/{freeze.Id}/decision",
            new PTFreezeDecision(false, "Please choose another week"));
        Assert.Equal(HttpStatusCode.OK, reject.StatusCode);

        var session = contract.Sessions.Last();
        using var cancel = await teacher.PostAsync($"/api/pt/sessions/{session.Id}/cancellation-request", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var proposal = (await cancel.Content.ReadFromJsonAsync<PTSessionResponse>())!.Proposal!;
        using var decline = await learner.PostAsJsonAsync($"/api/pt/sessions/{session.Id}/proposal/decision",
            new PTProposalDecision(false, proposal.ExpiresAt));
        Assert.Equal(HttpStatusCode.OK, decline.StatusCode);

        foreach (var (client, target) in new[] { (learner, DashboardNoticeTargets.PTLearner), (teacher, DashboardNoticeTargets.PTTrainer) })
        {
            var inbox = (await client.GetFromJsonAsync<DashboardInbox>(NotificationsRoute))!;
            var history = (await client.GetFromJsonAsync<PagedResponse<DashboardNotice>>($"{NotificationsRoute}/history?page=1"))!;
            foreach (var entity in new[] { nameof(PTSession), nameof(PTFreeze), nameof(PTPurchase) })
            {
                Assert.Contains(inbox.Recent, n => n.EntityType == entity && n.TargetType == target && n.ContractId == id);
                Assert.Contains(history.Items, n => n.EntityType == entity && n.TargetType == target && n.ContractId == id);
            }
            Assert.All(inbox.Recent, n => Assert.Null(n.PTOrderNumber));
        }
        var managerInbox = (await manager.GetFromJsonAsync<DashboardInbox>(NotificationsRoute))!;
        var review = Assert.Single(managerInbox.Recent, n => n.EntityType == nameof(PTFreeze));
        Assert.Null(review.TargetType);
        Assert.Null(review.ContractId);
    }

    [SqlServerMigrationFact]
    public async Task PTLearnerSeesContractNotificationsAndFrozenPackageOnSqlServer()
    {
        await using var database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await _app.DisposeAsync();
        await StartApplicationAsync(database.ConnectionString);
        await NotificationsResolveTheContractSideInInboxAndHistory();

        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        (await db.PTPurchases.SingleAsync()).Status = PTPurchaseStatus.Frozen;
        await db.SaveChangesAsync();
        var profileId = await db.TrainerProfiles.Where(t => t.PTUserId == "buyer").Select(t => t.Id).SingleAsync();
        var detail = (await Trainers(scope).Public(profileId, default, "pt-trainer")).Data!;
        Assert.True(detail.HasActivePTContract);
        Assert.False(PTBookingAccess.CanBookWith(detail));
    }
}
