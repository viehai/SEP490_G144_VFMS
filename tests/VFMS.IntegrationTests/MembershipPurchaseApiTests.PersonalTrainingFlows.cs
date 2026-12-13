using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

// Group 4 flows added for Report 3 (UC 4.6-4.13).
public sealed partial class MembershipPurchaseApiTests
{
    private async Task<(int ContractId, PTContractResponse Contract)> ActivatedPTContract(
        HttpClient member, PTBookingRequest? request = null)
    {
        request ??= await PreparePTCheckout();
        using var held = await member.PostAsJsonAsync("/api/pt/purchases", request);
        Assert.Equal(HttpStatusCode.Created, held.StatusCode);
        var order = await IssueQr(member, (await held.Content.ReadFromJsonAsync<PTCheckoutResponse>())!);
        var transfer = new DateTimeOffset(order.ExpiresAt).AddMinutes(-14);
        _clock.Now = transfer.AddSeconds(1);
        using var paid = await NotifyTransferAsync(order.VietQr!.TransferContent, order.AmountDue, 140, transfer);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        return (order.ContractId, (await member.GetFromJsonAsync<PTContractResponse[]>($"/api/pt/contracts/{order.ContractId}"))!.Single());
    }

    private static DateTimeOffset LocalTime(DateOnly date, TimeOnly time) =>
        new(date.ToDateTime(time), TimeSpan.FromHours(7));

    private async Task<PTContractResponse> ContractOf(HttpClient member, int id) =>
        (await member.GetFromJsonAsync<PTContractResponse[]>($"/api/pt/contracts/{id}"))!.Single();

    [Fact]
    public async Task PTAbsentReportsBecomeMakeUpsUnlessThePTRecordedPresentWhichTheManagerDecides()
    {
        using var member = Client("member", "Member");
        using var trainer = Client("buyer", "PT");
        using var manager = Client("manager", "Manager");
        var (id, contract) = await ActivatedPTContract(member);
        var first = contract.Sessions[0];
        var second = contract.Sessions[1];

        // Not recorded by the PT: the Member's report turns the session into a make-up unit.
        _clock.Now = LocalTime(first.Date, first.EndTime).AddMinutes(5);
        using var reported = await member.PostAsJsonAsync($"/api/pt/sessions/{first.Id}/trainer-absence",
            new PTTrainerAbsenceReportRequest());
        Assert.True(reported.StatusCode == HttpStatusCode.OK, await reported.Content.ReadAsStringAsync());
        Assert.Equal("Cancelled", (await reported.Content.ReadFromJsonAsync<PTSessionResponse>())!.Status);
        // GBR-103: the make-up unit is usable only after the PT's response period (end of the next day).
        var waiting = await ContractOf(member, id);
        Assert.Equal(0, waiting.MakeUpUnits);
        Assert.Equal(waiting.EndDate.AddDays(14), waiting.MakeUpDeadline);   // UC 4.5: shown while the unit waits too
        Assert.Equal(LocalTime(first.Date.AddDays(2), TimeOnly.MinValue).UtcDateTime,
            waiting.Sessions.Single(s => s.Id == first.Id).MakeUpAvailableAt);
        _clock.Now = LocalTime(first.Date.AddDays(2), new TimeOnly(0, 1));
        var afterFirst = await ContractOf(member, id);
        Assert.Equal(1, afterFirst.MakeUpUnits);
        Assert.Equal(afterFirst.EndDate.AddDays(14), afterFirst.MakeUpDeadline);

        // PT recorded Present: the report becomes a dispute and the Manager decides.
        _clock.Now = LocalTime(second.Date, second.EndTime).AddMinutes(5);
        using var present = await trainer.PostAsJsonAsync($"/api/pt/sessions/{second.Id}/attendance", true);
        Assert.True(present.StatusCode == HttpStatusCode.OK, await present.Content.ReadAsStringAsync());
        using var disputed = await member.PostAsJsonAsync($"/api/pt/sessions/{second.Id}/trainer-absence",
            new PTTrainerAbsenceReportRequest("PT did not come"));
        Assert.Equal("Disputed", (await disputed.Content.ReadFromJsonAsync<PTSessionResponse>())!.Status);
        var pending = (await manager.GetFromJsonAsync<PagedResponse<PTAttendanceDispute>>(
            "/api/pt/manager/attendance-disputes?processed=false&page=1"))!.Items;
        Assert.Equal(second.Id, Assert.Single(pending).SessionId);
        using var invalid = await manager.PostAsJsonAsync($"/api/pt/manager/attendance-disputes/{second.Id}/decision",
            new PTAttendanceDisputeDecision("Approve", "Checked camera"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var decided = await manager.PostAsJsonAsync($"/api/pt/manager/attendance-disputes/{second.Id}/decision",
            new PTAttendanceDisputeDecision(PTDisputeDecisions.PTAbsent, "Front desk confirmed the PT was away"));
        Assert.True(decided.StatusCode == HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        _clock.Now = LocalTime(second.Date.AddDays(2), new TimeOnly(0, 1));   // both units past the PT's response period
        Assert.Equal(2, (await ContractOf(member, id)).MakeUpUnits);
        var processed = (await manager.GetFromJsonAsync<PagedResponse<PTAttendanceDispute>>(
            "/api/pt/manager/attendance-disputes?processed=true&page=1"))!.Items;
        Assert.Equal(PTDisputeDecisions.PTAbsent, Assert.Single(processed).Decision);
    }

    [Fact]
    public async Task AttendanceIsRecordedAndCorrectedOnlyOnTheSessionDay()
    {
        using var member = Client("member", "Member");
        using var trainer = Client("buyer", "PT");
        var (id, contract) = await ActivatedPTContract(member);
        var session = contract.Sessions[0];

        _clock.Now = LocalTime(session.Date, session.StartTime).AddMinutes(10);
        using var early = await trainer.PostAsJsonAsync($"/api/pt/sessions/{session.Id}/attendance", true);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        _clock.Now = LocalTime(session.Date, session.EndTime).AddMinutes(10);
        var waiting = await ContractOf(member, id);
        var pending = waiting.Sessions.Single(s => s.Id == session.Id);
        Assert.True(pending.IsAwaitingAttendance);
        Assert.False(pending.CanRecordAttendance);   // member view
        Assert.True((await ContractOf(trainer, id)).Sessions.Single(s => s.Id == session.Id).CanRecordAttendance);
        Assert.Equal((contract.UsedCredits, contract.RemainingCredits), (waiting.UsedCredits, waiting.RemainingCredits));

        var route = $"/api/pt/sessions/{session.Id}/attendance";
        using var staff = Client("staff", "Staff");
        using var forbidden = await staff.PostAsJsonAsync(route, true);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var absent = await trainer.PostAsJsonAsync(route, false);
        Assert.Equal("NoShow", (await absent.Content.ReadFromJsonAsync<PTSessionResponse>())!.Status);
        using var corrected = await trainer.PostAsJsonAsync(route, true);
        Assert.Equal("Completed", (await corrected.Content.ReadFromJsonAsync<PTSessionResponse>())!.Status);
        var after = await ContractOf(member, id);
        Assert.False(after.Sessions.Single(s => s.Id == session.Id).IsAwaitingAttendance);
        Assert.Equal((1, contract.RemainingCredits - 1), (after.UsedCredits, after.RemainingCredits));
        _clock.Now = LocalTime(session.Date.AddDays(1), new TimeOnly(0, 1));
        using var tooLateToEdit = await trainer.PostAsJsonAsync(route, false);
        Assert.Equal(HttpStatusCode.Conflict, tooLateToEdit.StatusCode);

        // UC 4.6 step 9: the coaching note keeps its time and its author.
        using var noted = await trainer.PutAsJsonAsync($"/api/pt/sessions/{session.Id}/note", new PTNoteRequest("Giữ nhịp thở tốt."));
        Assert.True(noted.StatusCode == HttpStatusCode.OK, await noted.Content.ReadAsStringAsync());
        await using var check = _app.Services.CreateAsyncScope();
        var stored = await check.ServiceProvider.GetRequiredService<VfmsDbContext>().PTSessions.AsNoTracking()
            .SingleAsync(s => s.Id == session.Id);
        Assert.Equal(("buyer", "Giữ nhịp thở tốt."), (stored.NoteAuthorUserId, stored.Note));
        Assert.NotNull(stored.NoteUpdatedAt);
    }

    // UC 4.6 step 6.3 / GBR-103 and step 6: past the session day an unrecorded session is AutoCompleted and locked.
    [Fact]
    public async Task UnrecordedSessionIsAutoCompletedAfterItsDayAndCanNoLongerBeRecorded()
    {
        using var member = Client("member", "Member");
        using var trainer = Client("buyer", "PT");
        var (id, contract) = await ActivatedPTContract(member);
        var session = contract.Sessions[0];
        var route = $"/api/pt/sessions/{session.Id}/attendance";
        async Task Sweep()
        {
            await using var scope = _app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<VFMS.Application.Interfaces.IPersonalTrainingService>().AutoCompleteUnrecordedSessions(CancellationToken.None);
        }

        _clock.Now = LocalTime(session.Date, new TimeOnly(23, 30));
        await Sweep();   // still the session day: nothing happens
        Assert.Equal(0, (await ContractOf(member, id)).UsedCredits);

        _clock.Now = LocalTime(session.Date.AddDays(1), new TimeOnly(0, 1));
        Assert.Equal(HttpStatusCode.Conflict, (await trainer.PostAsJsonAsync(route, true)).StatusCode);   // locked even before the job runs
        await Sweep();
        await Sweep();   // idempotent
        var after = await ContractOf(member, id);
        Assert.Equal("AutoCompleted", after.Sessions.Single(s => s.Id == session.Id).Status);
        Assert.Equal((1, contract.RemainingCredits - 1), (after.UsedCredits, after.RemainingCredits));
        Assert.Equal(HttpStatusCode.Conflict, (await trainer.PostAsJsonAsync(route, false)).StatusCode);
    }

    // UC 4.6 AF 6.3 / GBR-103: a session with an unanswered reschedule/cancel proposal is awaiting attendance too; PendingFreeze is not.
    [Theory]
    [InlineData(PTSessionStatus.RescheduleRequested, "AutoCompleted")]
    [InlineData(PTSessionStatus.CancellationPending, "AutoCompleted")]
    [InlineData(PTSessionStatus.PendingFreeze, "PendingFreeze")]
    public async Task PastSessionWithAnUnansweredProposalIsAutoCompletedAndItsProposalCleared(PTSessionStatus status, string expected)
    {
        using var member = Client("member", "Member");
        var (id, contract) = await ActivatedPTContract(member);
        var session = contract.Sessions[0];
        await using (var seed = _app.Services.CreateAsyncScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<VfmsDbContext>();
            var row = await db.PTSessions.SingleAsync(s => s.Id == session.Id);
            row.SessionStatus = status;
            row.ProposedDate = session.Date.AddDays(3);
            row.ProposedStartTime = new TimeOnly(9, 0);
            row.ProposalExpiresAt = _clock.Now.UtcDateTime.AddDays(30);
            await db.SaveChangesAsync();
        }
        _clock.Now = LocalTime(session.Date.AddDays(1), new TimeOnly(0, 1));
        await using (var scope = _app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<VFMS.Application.Interfaces.IPersonalTrainingService>().AutoCompleteUnrecordedSessions(CancellationToken.None);
        await using var check = _app.Services.CreateAsyncScope();
        var stored = await check.ServiceProvider.GetRequiredService<VfmsDbContext>().PTSessions.AsNoTracking().SingleAsync(s => s.Id == session.Id);
        Assert.Equal(expected, stored.SessionStatus.ToString());
        Assert.Equal(expected == "AutoCompleted", stored.ProposedDate is null && stored.ProposalExpiresAt is null);
    }

    [Fact]
    public async Task EitherPartyCanAskToCancelAtLeast8HoursAheadAndAcceptanceReturnsAMakeUp()
    {
        using var member = Client("member", "Member");
        using var trainer = Client("buyer", "PT");
        var (id, contract) = await ActivatedPTContract(member);
        var first = contract.Sessions[0];
        var second = contract.Sessions[1];

        _clock.Now = LocalTime(first.Date, first.StartTime).AddHours(-8).AddSeconds(1);
        using var tooLate = await member.PostAsync($"/api/pt/sessions/{first.Id}/cancellation-request", null);
        Assert.Equal(HttpStatusCode.Conflict, tooLate.StatusCode);

        _clock.Now = LocalTime(first.Date, first.StartTime).AddHours(-8);
        using var requested = await member.PostAsync($"/api/pt/sessions/{first.Id}/cancellation-request", null);
        Assert.True(requested.StatusCode == HttpStatusCode.OK, await requested.Content.ReadAsStringAsync());
        var pending = (await requested.Content.ReadFromJsonAsync<PTSessionResponse>())!;
        Assert.Equal("RescheduleRequested", pending.Status);
        Assert.Equal("Cancellation", pending.Proposal!.Type);
        Assert.Equal(first.EndTime, pending.Proposal.EndTime);
        Assert.Equal(LocalTime(first.Date, first.StartTime).AddHours(-4).UtcDateTime, pending.Proposal.ExpiresAt);
        Assert.Equal(contract.ReservedCredits, (await ContractOf(member, id)).ReservedCredits);
        using var accepted = await trainer.PostAsJsonAsync($"/api/pt/sessions/{first.Id}/reschedule-request/decision",
            new PTRescheduleDecision(true, first.Date, first.StartTime, pending.Proposal.ExpiresAt));
        Assert.True(accepted.StatusCode == HttpStatusCode.OK, await accepted.Content.ReadAsStringAsync());

        using var trainerAsks = await trainer.PostAsync($"/api/pt/sessions/{second.Id}/cancellation-request", null);
        var trainerPending = (await trainerAsks.Content.ReadFromJsonAsync<PTSessionResponse>())!;
        using var declined = await member.PostAsJsonAsync($"/api/pt/sessions/{second.Id}/proposal/decision",
            new PTProposalDecision(false, trainerPending.Proposal!.ExpiresAt));
        Assert.Equal(HttpStatusCode.OK, declined.StatusCode);

        var after = await ContractOf(member, id);
        Assert.Equal("Cancelled", after.Sessions.Single(s => s.Id == first.Id).Status);
        Assert.Equal("Scheduled", after.Sessions.Single(s => s.Id == second.Id).Status);
        Assert.Equal(1, after.MakeUpUnits);
    }

    [Fact]
    public async Task FreezeRequestHoldsTheChosenSlotsAndWithdrawalWaitsForManagerDecisionBeforeReleasingThem()
    {
        using var member = Client("member", "Member");
        var (id, contract) = await ActivatedPTContract(member);
        var start = contract.StartDate;
        var freeze = PTFreezeTestDocument.Request(start, start.AddDays(7), "Travel");

        var preview = (await (await member.PostAsJsonAsync($"/api/pt/contracts/{id}/freezes/preview", freeze))
            .Content.ReadFromJsonAsync<PTFreezeProposal>())!;
        Assert.Equal(3, preview.Sessions.Count);
        Assert.Empty(preview.SessionsNeedingSlot);
        Assert.All(preview.Sessions, s => Assert.True(s.Date >= start.AddDays(7)));

        using var requested = await member.SubmitFreezeAsync($"/api/pt/contracts/{id}/freezes", freeze);
        Assert.True(requested.StatusCode == HttpStatusCode.Created, await requested.Content.ReadAsStringAsync());
        var created = (await requested.Content.ReadFromJsonAsync<PTFreezeResponse>())!;
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            Assert.Equal(3, await db.PTSessions.CountAsync(s => s.PTPurchaseId == id && s.SessionStatus == PTSessionStatus.FreezeHold));
            Assert.Equal(3, await db.PTSessions.CountAsync(s => s.PTPurchaseId == id && s.SessionStatus == PTSessionStatus.PendingFreeze));
        }

        // The Member first sees what the schedule would be if the Manager approves.
        var outcome = (await member.GetFromJsonAsync<PTWithdrawPreview>($"/api/pt/freezes/{created.Id}/withdraw-preview"))!;
        Assert.Empty(outcome.Items);
        Assert.Equal(contract.Sessions.Count, outcome.Schedule.Count);

        using var withdrawn = await member.PostAsync($"/api/pt/freezes/{created.Id}/withdraw", null);
        Assert.True(withdrawn.StatusCode == HttpStatusCode.OK, await withdrawn.Content.ReadAsStringAsync());
        var requestedWithdraw = (await withdrawn.Content.ReadFromJsonAsync<PTFreezeResponse>())!;
        Assert.Equal("Pending", requestedWithdraw.Status); // nothing changes until the Manager decides
        Assert.Equal("Pending", requestedWithdraw.ChangeRequestStatus);
        Assert.Equal("Withdraw", requestedWithdraw.ChangeRequestType);
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            Assert.Equal(3, await db.PTSessions.CountAsync(s => s.PTPurchaseId == id && s.SessionStatus == PTSessionStatus.FreezeHold));
        }
        using var twice = await member.PostAsync($"/api/pt/freezes/{created.Id}/withdraw", null);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        using var manager = Client("manager", "Manager");
        using var blocked = await manager.PostAsJsonAsync($"/api/pt/manager/freezes/{created.Id}/decision", new PTFreezeDecision(true, null));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        // A rejection needs a reason and leaves the freeze as it was; the Member may ask again.
        using var noReason = await manager.PostAsJsonAsync($"/api/pt/manager/freezes/{created.Id}/change-decision", new PTFreezeDecision(false, " "));
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using var rejected = await manager.PostAsJsonAsync($"/api/pt/manager/freezes/{created.Id}/change-decision", new PTFreezeDecision(false, "Đã duyệt xong"));
        Assert.True(rejected.IsSuccessStatusCode, await rejected.Content.ReadAsStringAsync());
        var rejectedFreeze = (await rejected.Content.ReadFromJsonAsync<PTFreezeResponse>())!;
        Assert.Equal("Rejected", rejectedFreeze.ChangeRequestStatus);
        Assert.Equal("Pending", rejectedFreeze.Status);
        using var asked = await member.PostAsync($"/api/pt/freezes/{created.Id}/withdraw", null);
        Assert.True(asked.IsSuccessStatusCode, await asked.Content.ReadAsStringAsync());
        var list = (await manager.GetFromJsonAsync<PagedResponse<PTFreezeResponse>>("/api/pt/manager/freezes/page?processed=false&page=1"))!;
        Assert.Contains(list.Items, f => f.Id == created.Id && f.ChangeRequestStatus == "Pending");

        using var approvedWithdraw = await manager.PostAsJsonAsync($"/api/pt/manager/freezes/{created.Id}/change-decision", new PTFreezeDecision(true, null));
        Assert.True(approvedWithdraw.IsSuccessStatusCode, await approvedWithdraw.Content.ReadAsStringAsync());
        Assert.Equal("Withdrawn", (await approvedWithdraw.Content.ReadFromJsonAsync<PTFreezeResponse>())!.Status);
        var after = await ContractOf(member, id);
        Assert.Equal(contract.Sessions.Count, after.Sessions.Count);
        Assert.All(after.Sessions, s => Assert.Equal("Scheduled", s.Status));
        Assert.False(after.FreezeUsed);
        using var again = await member.SubmitFreezeAsync($"/api/pt/contracts/{id}/freezes", freeze);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task FreezeSlotOptionsShowTheTrainersTableWithFreeBusyAndUnusableSlots()
    {
        using var member = Client("member", "Member");
        var (id, contract) = await ActivatedPTContract(member);
        var from = contract.StartDate.AddDays(8);

        using var response = await member.PostAsJsonAsync($"/api/pt/contracts/{id}/freeze-slot-options", new PTFreezeSlotOptionsRequest(from));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var slots = (await response.Content.ReadFromJsonAsync<PTRescheduleSlot[]>())!;
        Assert.NotEmpty(slots);
        Assert.All(slots.Where(s => s.Date < from), s => Assert.Equal("Unavailable", s.Status));
        Assert.Contains(slots, s => s.Date >= from && s.Status == "Available");
        // A day that already carries a session of the contract cannot take another one.
        var taken = contract.Sessions.First(s => s.Date >= from).Date;
        Assert.DoesNotContain(slots, s => s.Date == taken && s.Status == "Available");

        using var other = Client("gift", "Customer");
        using var forbidden = await other.PostAsJsonAsync($"/api/pt/contracts/{id}/freeze-slot-options", new PTFreezeSlotOptionsRequest(from));
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }
}
