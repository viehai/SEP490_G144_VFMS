using MapsterMapper;
using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Trainers;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

internal static class TrainerKit
{
    public static (TrainerService Service, Stub<ITrainerRepository> Repo) Build()
    {
        var (repo, control) = Stub<ITrainerRepository>.Create();
        control.On("RunExclusiveAsync", a => ((Delegate)a[0]!).DynamicInvoke());
        var (hasher, _) = Stub<IPasswordHasher>.Create();
        return (new TrainerService(repo, hasher, new Mapper()), control);
    }
    public static void Roles(Stub<ITrainerRepository> repo, params (string User, string Role)[] roles) =>
        repo.On("UserHasActiveRoleAsync", a => roles.Any(r => r.User == (string)a[0]! && r.Role == (string)a[1]!));

    public static SubmitTrainerApplicationRequest Req(Func<SubmitTrainerApplicationRequest, SubmitTrainerApplicationRequest>? edit = null)
    {
        var r = new SubmitTrainerApplicationRequest("Nguyen Van A", "applicant@example.com", "0912345678", new DateOnly(1995, 1, 1),
            "Male", "Strength", 3, "Experienced coach.", true,
            [new TrainerFileInput("cert.pdf", "%PDF-1.4 test"u8.ToArray())], "Recruitment", null, null, "PT");
        return edit?.Invoke(r) ?? r;
    }
    public static TrainerApplication App(TrainerApplicationStatus status, string type = "Recruitment", string? applicant = null) => new()
    {
        Id = 1,
        ApplicationType = type,
        ApplicationStatus = status,
        ApplicantUserId = applicant,
        TrainerRoleId = 1,
        FullName = "Nguyen Van A",
        Email = "applicant@example.com",
        PhoneNumber = "0912345678",
        Specialty = "Strength",
        Bio = "Coach",
        TrackingCode = "TR-1",
        Gender = "Male",
        DateOfBirth = new DateOnly(1995, 1, 1),
        SubmittedAt = DateTime.UtcNow
    };
}

public sealed class SubmitTests
{
    private static (TrainerService S, Stub<ITrainerRepository> R) Setup(bool recruiting = true)
    {
        var (s, r) = TrainerKit.Build();
        r.Returns("IsAnyGymRecruitingAsync", recruiting).Returns("GetActiveTrainerRoleIdAsync", 1)
         .Returns("SaveFileAsync", new TrainerStoredFile { FileName = "cert.pdf", ContentType = "application/pdf" });
        return (s, r);
    }
    private static int Saved(Stub<ITrainerRepository> r) => r.Added.OfType<TrainerApplication>().Count();
    private static void Ok(Result<TrainerApplicationReceipt> x, Stub<ITrainerRepository> r, int attempt)
    {
        Assert.True(x.IsSuccess); Assert.StartsWith("TR-", x.Data!.TrackingCode); Assert.Equal(attempt, x.Data.SubmissionAttempt);
        Assert.Equal(1, Saved(r));
    }
    private static void Fail(Result<TrainerApplicationReceipt> x, Stub<ITrainerRepository> r, string code)
    {
        Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); Assert.Equal(0, Saved(r));
    }
    private static TrainerApplication Old(int minutesAgo, double extraSeconds = 0) =>
        new() { SubmittedAt = DateTime.UtcNow.AddMinutes(-minutesAgo).AddSeconds(-extraSeconds), ApplicationType = "Recruitment" };

    [Fact] public async Task UTCID01() { var (s, r) = Setup(); Ok(await s.Submit(TrainerKit.Req(), null, default), r, 1); }

    [Fact]
    public async Task UTCID02()
    {
        var (s, r) = Setup(); TrainerKit.Roles(r, ("u1", "Customer"));
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", FullName = "Tran Thi B", Email = "account@example.com", PhoneNumber = "0987654321" });
        Ok(await s.Submit(TrainerKit.Req(), "u1", default), r, 1);
        var a = r.Added.OfType<TrainerApplication>().Single();
        Assert.Equal("Tran Thi B", a.FullName); Assert.Equal("account@example.com", a.Email); Assert.Equal("0987654321", a.PhoneNumber);
    }

    [Fact]
    public async Task UTCID03()
    {
        var (s, r) = Setup(); r.Returns("GetRecruitmentHistoryAsync", new List<TrainerApplication> { Old(60), Old(10, 1) } as IReadOnlyList<TrainerApplication>);
        Ok(await s.Submit(TrainerKit.Req(), null, default), r, 3);
    }

    [Fact]
    public async Task UTCID04()
    {
        var (s, r) = Setup(); r.Returns("GetRecruitmentHistoryAsync", new List<TrainerApplication> { Old(9, 59 - 0) } as IReadOnlyList<TrainerApplication>);
        Fail(await s.Submit(TrainerKit.Req(), null, default), r, "RECRUITMENT_COOLDOWN");
    }

    [Fact] public async Task UTCID05() { var (s, r) = Setup(); Fail(await s.Submit(TrainerKit.Req(x => x with { FullName = "" }), null, default), r, "TRAINER_VALIDATION"); }

    [Fact]
    public async Task UTCID06()
    {
        var (s, r) = Setup(); r.Returns("GetActiveBannedWordsAsync", new[] { "badword" } as IReadOnlyList<string>);
        Fail(await s.Submit(TrainerKit.Req(x => x with { Bio = "This is badword here" }), null, default), r, "TRAINER_CONTENT_REJECTED");
    }

    [Fact] public async Task UTCID07() { var (s, r) = Setup(recruiting: false); Fail(await s.Submit(TrainerKit.Req(), null, default), r, "TRAINER_RECRUITMENT_CLOSED"); }

    [Fact]
    public async Task UTCID08()
    {
        var (s, r) = Setup(); TrainerKit.Roles(r, ("staff", "Staff"));
        r.On("GetUsersWithAnyRoleAsync", a => ((IReadOnlyCollection<string>)a[0]!).ToList() as IReadOnlyList<string>);
        Fail(await s.Submit(TrainerKit.Req(), "staff", default), r, "TRAINER_NOT_ELIGIBLE");
    }

    [Fact] public async Task UTCID09() { var (s, r) = Setup(); Fail(await s.Submit(TrainerKit.Req(), "nobody", default), r, "TRAINER_FORBIDDEN"); }

    [Fact]
    public async Task UTCID10()
    {
        var (s, r) = Setup(); TrainerKit.Roles(r, ("u1", "Customer"));
        Fail(await s.Submit(TrainerKit.Req(x => x with { ApplicationType = "ProfileUpdate" }), "u1", default), r, "TRAINER_FORBIDDEN");
    }

    [Fact] public async Task UTCID11() { var (s, r) = Setup(); r.Returns("IsStaffOrActiveTrainerAsync", true); Fail(await s.Submit(TrainerKit.Req(), null, default), r, "TRAINER_NOT_ELIGIBLE"); }

    [Fact]
    public async Task UTCID12()
    {
        var (s, r) = Setup();
        var bad = TrainerKit.Req(x => x with { Certificates = [new TrainerFileInput("cert.pdf", "%PDF-1.4 test"u8.ToArray(), "cert-1")] });
        Fail(await s.Submit(bad, null, default), r, "TRAINER_CERTIFICATE_TARGET_INVALID");
    }

    [Fact] public async Task UTCID13() { var (s, r) = Setup(); r.Returns("GetActiveTrainerRoleIdAsync", null); Fail(await s.Submit(TrainerKit.Req(), null, default), r, "TRAINER_CONFIGURATION"); }

    [Fact] public async Task UTCID14() { var (s, r) = Setup(); Fail(await s.Submit(TrainerKit.Req(x => x with { TrainerRole = "Unknown" }), null, default), r, "TRAINER_VALIDATION"); }
}
