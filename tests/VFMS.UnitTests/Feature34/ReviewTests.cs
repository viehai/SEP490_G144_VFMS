using VFMS.Application.Interfaces;
using VFMS.Contracts.Common;
using VFMS.Contracts.Trainers;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests.Feature34;

public sealed class ReviewTests
{
    private static (VFMS.Application.Services.TrainerService S, Stub<ITrainerRepository> R) Setup(TrainerApplication? app, string actor = "mgr")
    {
        var (s, r) = TrainerKit.Build();
        TrainerKit.Roles(r, ("mgr", "Manager"), ("staff", "Staff"));
        r.Returns("GetApplicationAsync", app);
        r.Returns("GetTrainerRoleNamesAsync", new Dictionary<int, string> { [1] = "PT" } as IReadOnlyDictionary<int, string>);
        return (s, r);
    }
    private static ReviewTrainerApplicationRequest Rq(string action, string? note = null, string? level = null, string? user = null) => new(action, note, level, user);
    private static void Ok(Result<TrainerApplicationResponse> x) { Assert.True(x.IsSuccess, x.ErrorCode); }
    private static void Fail(Result<TrainerApplicationResponse> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }
    private static TrainerApplication A(TrainerApplicationStatus st, string type = "Recruitment", string? applicant = null) => TrainerKit.App(st, type, applicant);

    [Fact]
    public async Task UTCID01()
    {
        var app = A(TrainerApplicationStatus.Pending); var (s, r) = Setup(app);
        Ok(await s.Review(1, Rq("Interview", "Good profile"), "mgr", default));
        Assert.Equal(TrainerApplicationStatus.Interviewing, app.ApplicationStatus); Assert.NotNull(app.InterviewedAt);
        Assert.Single(r.Added.OfType<AuditLog>());
    }

    [Fact]
    public async Task UTCID02()
    {
        var app = A(TrainerApplicationStatus.Pending); var (s, r) = Setup(app);
        Ok(await s.Review(1, Rq("Reject", "Not suitable"), "mgr", default));
        Assert.Equal(TrainerApplicationStatus.Rejected, app.ApplicationStatus); Assert.Equal("Not suitable", app.ReviewNote);
        Assert.Equal(1, r.Count("QueueEmail"));
    }

    [Fact]
    public async Task UTCID03()
    {
        var app = A(TrainerApplicationStatus.UnderReview); var (s, r) = Setup(app);
        r.Returns("GetTrainerRoleAsync", new TrainerRole { Id = 1, RoleName = "PT", Role = new ApplicationRole { Id = 7, RoleName = "PT" } })
         .Returns("GetDefaultGymAsync", new Gym { Id = 1 });
        Ok(await s.Review(1, Rq("Hire", null, "Junior"), "mgr", default));
        Assert.Equal(TrainerApplicationStatus.Hired, app.ApplicationStatus); Assert.NotNull(app.HiredUserId);
        Assert.Contains(r.Added, x => x is ApplicationUserRole ur && ur.RoleId == 7);
        Assert.Contains(r.Added, x => x is ApplicationUser);
        Assert.True(r.Count("QueueEmail") >= 1);
    }

    [Fact]
    public async Task UTCID04()
    {
        var app = A(TrainerApplicationStatus.Pending, "ProfileUpdate", "pt1"); var (s, r) = Setup(app);
        r.Returns("GetProfileByUserAsync", new TrainerProfile { PTUserId = "pt1", CertificatesJson = "[]" });
        Ok(await s.Review(1, Rq("Approve"), "mgr", default));
        Assert.Equal(TrainerApplicationStatus.Approved, app.ApplicationStatus);
    }

    [Fact] public async Task UTCID05() { var (s, _) = Setup(A(TrainerApplicationStatus.UnderReview)); Fail(await s.Review(1, Rq("Interview", "again"), "mgr", default), "TRAINER_INTERVIEW_ALREADY_RECORDED"); }

    [Fact]
    public async Task UTCID06()
    {
        var app = A(TrainerApplicationStatus.Hired); var (s, _) = Setup(app);
        Ok(await s.Review(1, Rq("Hire", null, "Junior"), "mgr", default));
        Assert.Equal(TrainerApplicationStatus.Hired, app.ApplicationStatus);
    }

    [Fact] public async Task UTCID07() { var (s, _) = Setup(A(TrainerApplicationStatus.Pending)); Fail(await s.Review(1, Rq("Hire", null, "Junior"), "mgr", default), "TRAINER_INTERVIEW_REQUIRED"); }
    [Fact] public async Task UTCID08() { var (s, _) = Setup(A(TrainerApplicationStatus.Pending)); Fail(await s.Review(1, Rq("Approve"), "mgr", default), "TRAINER_INVALID_STATE"); }
    [Fact] public async Task UTCID09() { var (s, _) = Setup(A(TrainerApplicationStatus.Hired)); Fail(await s.Review(1, Rq("Reject", "No"), "mgr", default), "TRAINER_INVALID_STATE"); }
    [Fact] public async Task UTCID10() { var (s, _) = Setup(A(TrainerApplicationStatus.Pending)); Fail(await s.Review(1, Rq("Interview", "ok"), "staff", default), "TRAINER_FORBIDDEN"); }
    [Fact] public async Task UTCID11() { var (s, _) = Setup(A(TrainerApplicationStatus.Pending)); Fail(await s.Review(1, Rq("Unknown"), "mgr", default), "TRAINER_VALIDATION"); }
    [Fact] public async Task UTCID12() { var (s, _) = Setup(null); Fail(await s.Review(999, Rq("Interview", "ok"), "mgr", default), "TRAINER_NOT_FOUND"); }

    [Fact]
    public async Task UTCID13()
    {
        var (s, r) = Setup(A(TrainerApplicationStatus.UnderReview, applicant: "u1"));
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", AccountStatus = AccountStatus.Active, IsBanned = true });
        Fail(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default), "TRAINER_IDENTITY_CONFLICT");
    }

    [Fact]
    public async Task UTCID14()
    {
        var (s, r) = Setup(A(TrainerApplicationStatus.UnderReview, applicant: "u1"));
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", Email = "applicant@example.com", AccountStatus = AccountStatus.Active })
         .Returns("FindProfileForHireAsync", new TrainerProfile { PTUserId = "u1", IsActive = true });
        Fail(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default), "TRAINER_PROFILE_EXISTS");
    }

    // UC 3.2 step 5: starting the interview needs no note; submitting the note from Interviewing is required.
    [Fact] public async Task UTCID15() { var app = A(TrainerApplicationStatus.Pending); var (s, _) = Setup(app); Ok(await s.Review(1, Rq("Interview", ""), "mgr", default)); Assert.Equal(TrainerApplicationStatus.Interviewing, app.ApplicationStatus); }
    [Fact] public async Task UTCID15b() { var (s, _) = Setup(A(TrainerApplicationStatus.Interviewing)); Fail(await s.Review(1, Rq("Interview", " "), "mgr", default), "TRAINER_VALIDATION"); }
    [Fact] public async Task UTCID16() { var (s, _) = Setup(A(TrainerApplicationStatus.Interviewing)); Fail(await s.Review(1, Rq("Hire", null, "Expert"), "mgr", default), "TRAINER_VALIDATION"); }

    // Hiring a known account: an unpaid gym order blocks it; a live gym membership (and its freeze) ends with no refund.
    [Fact]
    public async Task UTCID17()
    {
        var (s, r) = Setup(A(TrainerApplicationStatus.UnderReview, applicant: "u1"));
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", Email = "applicant@example.com", AccountStatus = AccountStatus.Active })
         .Returns("HasPendingGymOrderAsync", true);
        Fail(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default), "TRAINER_MEMBER_PENDING_ORDER");
        Assert.Empty(r.Added);
    }

    [Fact]
    public async Task UTCID18()
    {
        var freeze = new MembershipFreeze { RequestStatus = FreezeRequestStatus.Active };
        var membership = new MemberMembership { Id = 5, MemberUserId = "u1", MembershipStatus = MembershipStatus.Active, MembershipFreezes = [freeze] };
        var app = A(TrainerApplicationStatus.UnderReview, applicant: "u1");
        app.ConsentAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc); app.AcknowledgedGymMembershipIds = [5];
        var (s, r) = Setup(app);
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", Email = "applicant@example.com", AccountStatus = AccountStatus.Active })
         .Returns("GetLiveGymMembershipsAsync", new List<MemberMembership> { membership })
         .Returns("GetTrainerRoleAsync", new TrainerRole { Id = 1, RoleName = "PT", Role = new ApplicationRole { Id = 7, RoleName = "PT" } })
         .Returns("GetDefaultGymAsync", new Gym { Id = 1 });
        Ok(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default));
        Assert.Equal(MembershipStatus.Cancelled, membership.MembershipStatus); Assert.Equal(FreezeRequestStatus.Cancelled, freeze.RequestStatus);
        Assert.Equal(TrainerApplicationStatus.Hired, app.ApplicationStatus);
    }

    [Fact]
    public async Task UTCID19()
    {
        var membership = new MemberMembership { Id = 5, MemberUserId = "u1", MembershipStatus = MembershipStatus.Active };
        var (s, r) = Setup(A(TrainerApplicationStatus.UnderReview, applicant: "u1"));
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", Email = "applicant@example.com", AccountStatus = AccountStatus.Active })
         .Returns("GetLiveGymMembershipsAsync", new List<MemberMembership> { membership })
         .Returns("GetTrainerRoleAsync", new TrainerRole { Id = 1, RoleName = "PT", Role = new ApplicationRole { Id = 7, RoleName = "PT" } });
        Fail(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default), "TRAINER_MEMBERSHIP_RECONFIRM_REQUIRED");
        Assert.Equal(MembershipStatus.Active, membership.MembershipStatus);
    }

    [Fact]
    public async Task UTCID20()
    {
        var membership = new MemberMembership { Id = 6, MemberUserId = "u1", MembershipStatus = MembershipStatus.Active };
        var app = A(TrainerApplicationStatus.UnderReview, applicant: "u1");
        app.ConsentAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc); app.AcknowledgedGymMembershipIds = [5];
        var (s, r) = Setup(app);
        r.Returns("GetUserAsync", new ApplicationUser { UserId = "u1", Email = "applicant@example.com", AccountStatus = AccountStatus.Active })
         .Returns("GetLiveGymMembershipsAsync", new List<MemberMembership> { membership })
         .Returns("GetTrainerRoleAsync", new TrainerRole { Id = 1, RoleName = "PT", Role = new ApplicationRole { Id = 7, RoleName = "PT" } });
        Fail(await s.Review(1, Rq("Hire", null, "Junior", "u1"), "mgr", default), "TRAINER_MEMBERSHIP_RECONFIRM_REQUIRED");
        Assert.Equal(MembershipStatus.Active, membership.MembershipStatus);
    }
}
