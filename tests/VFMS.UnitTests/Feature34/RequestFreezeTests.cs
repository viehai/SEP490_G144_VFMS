using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

public sealed class RequestFreezeTests
{
    private static readonly DateOnly Start = PtKit.Today.AddDays(2); // the freeze must be submitted at least 2 days before it starts
    private static readonly DateOnly ContractEnd = new(2026, 9, 30);

    private static PTPurchase Contract(PTPurchaseStatus status = PTPurchaseStatus.Active, PTFreeze? freeze = null)
    {
        var p = new PTPurchase
        {
            Id = 10,
            MemberUserId = "m1",
            PTUserId = "pt1",
            Status = status,
            StartDate = new DateOnly(2026, 6, 1),
            EndDate = ContractEnd,
            FreezeMinimumDaysSnapshot = 3,
            FreezeMaxTotalDaysSnapshot = 14,
            WeeklyPatternJson = System.Text.Json.JsonSerializer.Serialize(new[] { new PTSlotInput(DayOfWeek.Wednesday, new TimeOnly(6, 0)) }),
            PTUser = PtKit.User("pt1"),
            Member = PtKit.User("m1")
        };
        // one scheduled session inside the freeze window (Wed 2026-06-17)
        p.Sessions.Add(new PTSession { Id = 100, PTUserId = "pt1", SessionDate = new DateOnly(2026, 6, 17), StartTime = new TimeOnly(6, 0), EndTime = new TimeOnly(7, 0), SessionStatus = PTSessionStatus.Scheduled, PTPurchase = p });
        if (freeze is not null) p.PTFreezes.Add(freeze);
        return p;
    }

    private static (PersonalTrainingService S, Stub<IPersonalTrainingRepository> R) Setup(PTPurchase? contract, bool freeSlots = true)
    {
        var (s, r, _) = PtKit.Build();
        PtKit.Users(r, ("m1", "Member"));
        r.On("GetContractAsync", a => (int)a[0]! == 10 ? contract : null);
        r.On("GetContractTrainerIdAsync", a => (int)a[0]! == 10 ? "pt1" : null);
        r.Returns("GetPublishedSlotsAsync", freeSlots ? PtKit.Slots(PtKit.Slot(1, DayOfWeek.Wednesday, 6)) : PtKit.Slots());
        return (s, r);
    }

    private static PTFreezeRequest Rq(DateOnly? start = null, int days = 7)
    {
        var st = start ?? Start;
        return new PTFreezeRequest(st, st.AddDays(days), "Travel", null, null, new("evidence.pdf", "application/pdf", "%PDF-1.4\n%%EOF"u8.ToArray()));
    }
    // M1: a freeze is submitted only after its preview returned the same schedule.
    private static async Task<Result<PTFreezeResponse>> Submit(PersonalTrainingService s, string actor, int id, PTFreezeRequest rq, CancellationToken ct)
    {
        var preview = await s.PreviewFreezeRequest(actor, id, rq, ct);
        if (!preview.IsSuccess) return Result<PTFreezeResponse>.Failure(preview.ErrorMessage!, preview.ErrorCode!, preview.StatusCode);
        return await s.RequestFreeze(actor, id, rq with { PreviewToken = preview.Data!.PreviewToken }, ct);
    }
    private static void Ok(Result<PTFreezeResponse> x) { Assert.True(x.IsSuccess, x.ErrorCode); Assert.Equal(201, x.StatusCode); Assert.Equal("Pending", x.Data!.Status); }
    private static void Fail(Result<PTFreezeResponse> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }

    [Fact]
    public async Task UTCID01()
    {
        var c = Contract(); var (s, r) = Setup(c);
        Ok(await Submit(s, "m1", 10, Rq(), default));
        Assert.Single(r.Added.OfType<PTFreeze>());
        Assert.Equal(PTSessionStatus.PendingFreeze, c.Sessions.First(e => e.Id == 100).SessionStatus);
        Assert.Contains(c.Sessions, e => e.SessionStatus == PTSessionStatus.FreezeHold);
        Assert.Contains(r.Added, x => x is Notification);
    }
    [Fact] public async Task UTCID02() { var (s, _) = Setup(Contract()); Ok(await Submit(s, "m1", 10, Rq(days: 3), default)); }
    [Fact] public async Task UTCID03() { var (s, _) = Setup(Contract()); Ok(await Submit(s, "m1", 10, Rq(days: 14), default)); }
    [Fact] public async Task UTCID04() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "m1", 10, Rq(PtKit.Today.AddDays(1)), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID05() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "m1", 10, Rq(days: 2), default), "PT_FREEZE_DURATION"); }
    [Fact] public async Task UTCID06() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "m1", 10, Rq(days: 15), default), "PT_FREEZE_DURATION"); }
    [Fact] public async Task UTCID07() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "m1", 10, Rq(PtKit.Today.AddDays(-1)), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "m1", 10, Rq(ContractEnd.AddDays(1)), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(Contract(PTPurchaseStatus.Completed)); Fail(await Submit(s, "m1", 10, Rq(), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(Contract(freeze: new PTFreeze { RequestStatus = PTFreezeRequestStatus.Pending })); Fail(await Submit(s, "m1", 10, Rq(), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID12() { var (s, _) = Setup(Contract(freeze: new PTFreeze { RequestStatus = PTFreezeRequestStatus.Approved, RequestedStartDate = new DateOnly(2026, 7, 1), RequestedEndDate = new DateOnly(2026, 7, 8), ActualEndDate = new DateOnly(2026, 7, 8) })); Fail(await Submit(s, "m1", 10, Rq(), default), "PT_CONFLICT"); }
    [Fact] public async Task UTCID13() { var (s, _) = Setup(Contract(), freeSlots: false); Fail(await Submit(s, "m1", 10, Rq(), default), "PT_FREEZE_SLOT_REQUIRED"); }
    [Fact] public async Task UTCID14() { var (s, _) = Setup(Contract()); Fail(await Submit(s, "nobody", 10, Rq(), default), "PT_FORBIDDEN"); }
    [Fact] public async Task UTCID15() { var (s, _) = Setup(null); Fail(await Submit(s, "m1", 999, Rq(), default), "PT_NOT_FOUND"); }
}
