using System.Reflection;
using Mapster;
using MapsterMapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Application.Mappings;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Trainers;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Identity;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

public class TrainerContactIdentityTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:;Foreign Keys=True");
    private ContactContext db = null!;
    private TrainerService service = null!;
    private Gym gym = null!;

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        db = new(new DbContextOptionsBuilder<VfmsDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        gym = new Gym { GymName = "Contact identity tests", IsAcceptingTrainerApplications = true };
        db.Add(gym);
        db.AddRange(new[] { "Manager", "Customer", "PT", "Staff", "YogaInstructor" }.Select(role => new ApplicationRole { RoleName = role }));
        await db.SaveChangesAsync();
        db.Add(new TrainerRole { RoleName = "PT", RoleId = await db.ApplicationRoles.Where(r => r.RoleName == "PT").Select(r => r.Id).SingleAsync() });
        await AddUser("manager", "manager@example.test", "0900000099", "Manager");
        var repository = new TrainerRepository(db, new EphemeralDataProtectionProvider());
        var proxy = DispatchProxy.Create<ITrainerRepository, SqliteRecruitmentRepository>();
        ((SqliteRecruitmentRepository)(object)proxy).Repository = repository;
        ((SqliteRecruitmentRepository)(object)proxy).Db = db;
        var config = new TypeAdapterConfig();
        config.Scan(typeof(TrainerMapping).Assembly);
        service = new(proxy, new PasswordHasher(), new Mapper(config));
    }

    [Fact]
    public async Task ChangedEmailCannotBypassCooldownWithTheSameNormalizedPhone()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        var result = await service.Submit(Request("different@example.test", "0900 000 010"), null, default);
        Assert.Equal("RECRUITMENT_COOLDOWN", result.ErrorCode);
        Assert.Equal(1, await db.TrainerApplications.CountAsync());
    }

    [Fact]
    public async Task SameEmailCannotBypassCooldownWithAnotherPhone()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(
            Request("FIRST@example.test", "0900000011"), null, default)).ErrorCode);
    }

    [Fact]
    public async Task DifferentContactsCanSubmitAsDifferentApplicants()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        Success(await service.Submit(Request("different@example.test", "0900000011"), null, default));
        Assert.Equal(2, await db.TrainerApplications.CountAsync());
    }

    [Fact]
    public async Task KnownApplicantKeepsCooldownWhenBothSubmittedContactsChange()
    {
        await AddUser("applicant", "first@example.test", "0900000010", "Customer");
        Success(await service.Submit(Request("first@example.test", "0900000010"), "applicant", default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(
            Request("different@example.test", "0900000011"), "applicant", default)).ErrorCode);
    }

    [Theory]
    [InlineData("Staff")]
    [InlineData("Manager")]
    [InlineData("PT")]
    [InlineData("YogaInstructor")]
    public async Task EmployeePhoneCannotBeReusedWithADifferentEmail(string role)
    {
        await AddUser("employee", "staff@example.test", "0900000010", role);
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(
            Request("different@example.test", "0900 000 010"), null, default)).ErrorCode);
        Assert.Empty(await db.TrainerApplications.ToListAsync());
    }

    [Fact]
    public async Task PlusEightyFourAndLocalPhoneSpellingsAreTheSameNumber()
    {
        await AddUser("employee", "staff@example.test", "+84900000077", "Staff");
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(Request("different@example.test", "+84900000010"), null, default)).ErrorCode);
        Assert.Equal("TRAINER_NOT_ELIGIBLE", (await service.Submit(Request("other@example.test", "0900000077"), null, default)).ErrorCode);
        Assert.Equal("0900000010", (await db.TrainerApplications.SingleAsync()).PhoneNumber);
    }

    [Fact]
    public async Task SignedInCustomerApplicationUsesAccountDetailsNotTheForm()
    {
        var user = await AddUser("customer", "owner@example.test", "+84900000020", "Customer");
        Success(await service.Submit(Request("typed@example.test", "0900000098") with { FullName = "Typed Name" }, user.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal(("customer", "owner@example.test", "0900000020"), (application.FullName, application.Email, application.PhoneNumber));
    }

    [Fact]
    public async Task SignedInCustomerWithAnAccountNameOver50CharactersMustFixItFirst()
    {
        var user = await AddUser("customer", "owner@example.test", "0900000020", "Customer");
        user.FullName = new string('a', 51);
        await db.SaveChangesAsync();
        Assert.Equal("TRAINER_ACCOUNT_DETAILS_INVALID", (await service.Submit(Request("typed@example.test", "0900000098"), user.UserId, default)).ErrorCode);
        Assert.Empty(await db.TrainerApplications.ToListAsync());
    }

    [Fact]
    public async Task ApplicantPrefillTakesDateOfBirthAndGenderFromThePhysicalProfile()
    {
        var user = await AddUser("customer", "owner@example.test", "0900000020", "Customer");
        db.Add(new PhysicalProfile { MemberUserId = user.UserId, DateOfBirth = new DateOnly(1995, 5, 6), Gender = "Female" });
        await db.SaveChangesAsync();
        var prefill = (await service.ApplicantPrefill(user.UserId, default)).Data!;
        Assert.Equal(("owner@example.test", "0900000020", new DateOnly(1995, 5, 6), "Female"), (prefill.Email, prefill.PhoneNumber, prefill.DateOfBirth, prefill.Gender));
        Success(await service.Submit(Request("typed@example.test", "0900000098") with { DateOfBirth = new DateOnly(2001, 1, 1), Gender = "Male" }, user.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal((new DateOnly(1995, 5, 6), "Female"), (application.DateOfBirth, application.Gender));
        Assert.Equal("TRAINER_FORBIDDEN", (await service.ApplicantPrefill("manager", default)).ErrorCode);
    }

    [Fact]
    public async Task TrackingCodeShowsStatusAndRejectionReasonButNeverTheInterviewNote()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        var application = await db.TrainerApplications.SingleAsync();
        var code = application.TrackingCode;
        Assert.Equal(("Pending", null), ((await service.Track(code, default)).Data!.Status, (await service.Track(code, default)).Data!.RejectionReason));

        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        var interviewing = (await service.Track(code, default)).Data!;
        Assert.Equal("Interviewing", interviewing.Status);
        Assert.Null(interviewing.RejectionReason);

        Success(await service.Review(application.Id, new("Interview", "Private interview note"), "manager", default));
        var underReview = (await service.Track(code, default)).Data!;
        Assert.Equal("UnderReview", underReview.Status);
        Assert.Null(underReview.RejectionReason);

        Success(await service.Review(application.Id, new("Reject", "Thiếu chứng chỉ"), "manager", default));
        var rejected = (await service.Track(" " + code + " ", default)).Data!;
        Assert.Equal(("Rejected", "Thiếu chứng chỉ", "PT"), (rejected.Status, rejected.RejectionReason, rejected.TrainerRole));

        Assert.Equal("TRAINER_APPLICATION_NOT_FOUND", (await service.Track("TR-unknown", default)).ErrorCode);
        Assert.Equal("TRAINER_APPLICATION_NOT_FOUND", (await service.Track(new string('x', 200), default)).ErrorCode);
    }

    [Theory]
    [InlineData(1982)]
    [InlineData(2000)]
    public async Task InterviewStoresTheFullEnteredNoteWithoutTimestampPrefix(int length)
    {
        Success(await service.Submit(Request("interview@example.test", "0900000042"), null, default));
        var application = await db.TrainerApplications.SingleAsync();
        var note = " " + new string('a', length - 2) + " ";
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        var before = DateTime.UtcNow;
        var review = await service.Review(application.Id, new("Interview", note), "manager", default);
        Success(review);
        var reviewed = review.Data!;
        Assert.Equal(note, reviewed.InterviewNote);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(reviewed);
        var timestamp = json.GetProperty("InterviewedAt").GetDateTime();
        Assert.InRange(timestamp, before, DateTime.UtcNow);
        db.ChangeTracker.Clear();
        var stored = await db.TrainerApplications.SingleAsync();
        Assert.Equal(note, stored.InterviewNote);
        Assert.Equal(timestamp, stored.InterviewedAt);
        var detail = (await service.Application(application.Id, "manager", default)).Data!;
        Assert.Equal((note, (DateTime?)timestamp), (detail.InterviewNote, detail.InterviewedAt));
        var rejection = await service.Review(application.Id, new("Reject", "Not selected"), "manager", default);
        Success(rejection);
        var rejected = rejection.Data!;
        Assert.Equal(note, rejected.InterviewNote);
        Assert.Equal(timestamp, System.Text.Json.JsonSerializer.SerializeToElement(rejected).GetProperty("InterviewedAt").GetDateTime());
        Assert.False(System.Text.Json.JsonSerializer.SerializeToElement((await service.Track(application.TrackingCode, default)).Data).TryGetProperty("InterviewedAt", out _));
    }

    [Fact]
    public async Task HiringRequiresStartingTheInterviewAndSubmittingItsNonblankNote()
    {
        Success(await service.Submit(Request("workflow@example.test", "0900000044"), null, default));
        var id = (await db.TrainerApplications.SingleAsync()).Id;
        Assert.Equal("TRAINER_INTERVIEW_REQUIRED", (await service.Review(id, new("Hire", null, "Junior"), "manager", default)).ErrorCode);
        Assert.Equal(TrainerApplicationStatus.Pending, (await db.TrainerApplications.AsNoTracking().SingleAsync()).ApplicationStatus);

        Success(await service.Review(id, new("Interview", null), "manager", default));
        Assert.Equal("Interviewing", (await service.Track((await db.TrainerApplications.SingleAsync()).TrackingCode, default)).Data!.Status);
        Assert.Equal("TRAINER_INTERVIEW_REQUIRED", (await service.Review(id, new("Hire", null, "Junior"), "manager", default)).ErrorCode);
        Assert.Equal("TRAINER_VALIDATION", (await service.Review(id, new("Interview", " "), "manager", default)).ErrorCode);
        Assert.Equal(TrainerApplicationStatus.Interviewing, (await db.TrainerApplications.AsNoTracking().SingleAsync()).ApplicationStatus);
        Assert.Empty(await db.TrainerProfiles.ToListAsync());

        var recorded = await service.Review(id, new("Interview", "Interview completed"), "manager", default);
        Success(recorded);
        Assert.Equal(("UnderReview", "Interview completed"), (recorded.Data!.Status, recorded.Data.InterviewNote));
        Assert.NotNull(recorded.Data.InterviewedAt);
        Assert.Equal("TRAINER_INTERVIEW_ALREADY_RECORDED", (await service.Review(id, new("Interview", "Second interview"), "manager", default)).ErrorCode);
        Success(await service.Review(id, new("Hire", null, "Junior"), "manager", default));
        var stored = await db.TrainerApplications.AsNoTracking().SingleAsync();
        Assert.Equal((TrainerApplicationStatus.Hired, "Interview completed"), (stored.ApplicationStatus, stored.InterviewNote));
        Assert.Single(await db.TrainerProfiles.ToListAsync());
    }

    [Fact]
    public async Task LegacyInterviewNoteKeepsItsPrefixWithoutInventingAnInterviewTime()
    {
        Success(await service.Submit(Request("legacy@example.test", "0900000043"), null, default));
        var application = await db.TrainerApplications.SingleAsync();
        const string legacyNote = "[25/11/2026 10:15] Existing interview note";
        application.InterviewNote = legacyNote;
        application.ApplicationStatus = TrainerApplicationStatus.Interviewing;
        await db.SaveChangesAsync();

        var detail = (await service.Application(application.Id, "manager", default)).Data!;
        Assert.Equal(legacyNote, detail.InterviewNote);
        Assert.Null(detail.InterviewedAt);
        var rejected = await service.Review(application.Id, new("Reject", "Not selected"), "manager", default);
        Success(rejected);
        Assert.Equal(legacyNote, rejected.Data!.InterviewNote);
        Assert.Null(rejected.Data.InterviewedAt);
        db.ChangeTracker.Clear();
        var stored = await db.TrainerApplications.SingleAsync();
        Assert.Equal(legacyNote, stored.InterviewNote);
        Assert.Null(stored.InterviewedAt);
    }

    [Fact]
    public async Task ManagerFindsAnApplicationByItsTrackingCode()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        Success(await service.Submit(Request("second@example.test", "0900000011"), null, default));
        var code = (await db.TrainerApplications.OrderBy(a => a.Id).FirstAsync()).TrackingCode;
        var page = (await service.Applications(new TrainerApplicationFilter(TrackingCode: code), "manager", default)).Data!;
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(code, page.Items.Single().TrackingCode);
    }

    [Fact]
    public async Task GmailAliasesCannotBypassCooldownWithAnotherPhone()
    {
        Success(await service.Submit(Request("trainer.test@gmail.com", "0900000010"), null, default));
        Assert.Equal("RECRUITMENT_COOLDOWN", (await service.Submit(
            Request("TRAINERTEST@gmail.com", "0900000011"), null, default)).ErrorCode);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task ContactMatchesKeepExplicitManagerSelection(bool conflictingEmail, int expectedCandidates)
    {
        await AddUser("first", "first@example.test", "0900000010", "Customer");
        await AddUser("second", "second@example.test", "0900000011", "Customer");
        Success(await service.Submit(Request(conflictingEmail ? "first@example.test" : "unmatched@example.test", "0900000011"), null, default));
        var application = await db.TrainerApplications.SingleAsync();
        var detail = await service.Application(application.Id, "manager", default);
        Success(detail);
        Assert.Equal("Ambiguous", detail.Data!.AccountMatch!.Status);
        Assert.Equal(expectedCandidates, detail.Data.AccountMatch.Matches!.Count);
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        Assert.Equal("TRAINER_IDENTITY_CONFLICT", (await service.Review(application.Id,
            new("Hire", null, "Junior"), "manager", default)).ErrorCode);
        Success(await service.Review(application.Id, new("Hire", null, "Junior", "second"), "manager", default));
        Assert.Equal("second", (await db.TrainerProfiles.SingleAsync()).PTUserId);
        Assert.Equal(3, await db.ApplicationUsers.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedApplicantCannotBeReplacedByAnotherContactMatch(bool contactsReassigned)
    {
        var owner = await AddUser("owner", "first@example.test", "0900000010", "Customer");
        var other = await AddUser("other", "second@example.test", "0900000011", "Customer");
        Success(await service.Submit(Request(owner.Email, contactsReassigned ? owner.PhoneNumber : other.PhoneNumber), owner.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        if (contactsReassigned)
        {
            owner.Email = "changed@example.test";
            owner.PhoneNumber = "0900000012";
            await db.SaveChangesAsync();
            other.Email = "first@example.test";
            other.PhoneNumber = "0900000010";
            await db.SaveChangesAsync();
        }
        var detail = await service.Application(application.Id, "manager", default);
        Success(detail);
        Assert.Equal(("Matched", "owner"), (detail.Data!.AccountMatch!.Status, detail.Data.AccountMatch.UserId));
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        Assert.Equal("TRAINER_IDENTITY_CONFLICT", (await service.Review(application.Id,
            new("Hire", null, "Junior", "other"), "manager", default)).ErrorCode);
        Success(await service.Review(application.Id, new("Hire", null, "Junior", "owner"), "manager", default));
        Assert.Equal("owner", (await db.TrainerProfiles.SingleAsync()).PTUserId);
    }

    [Fact]
    public async Task DeletedLinkedApplicantCannotBeHiredAsANewAccount()
    {
        var owner = await AddUser("owner", "first@example.test", "0900000010", "Customer");
        Success(await service.Submit(Request(owner.Email, owner.PhoneNumber), owner.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        owner.IsDeleted = true;
        await db.SaveChangesAsync();
        var detail = await service.Application(application.Id, "manager", default);
        Success(detail);
        Assert.Equal("Ineligible", detail.Data!.AccountMatch!.Status);
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        Assert.Equal("TRAINER_IDENTITY_CONFLICT", (await service.Review(application.Id,
            new("Hire", null, "Junior"), "manager", default)).ErrorCode);
        Assert.Empty(await db.TrainerProfiles.ToListAsync());
    }

    [Fact]
    public async Task HiringDoesNotCloseAnotherKnownUsersContactMatchedApplication()
    {
        await AddUser("owner", "first@example.test", "0900000010", "Customer");
        await AddUser("other", "second@example.test", "0900000011", "Customer");
        Success(await service.Submit(Request("second@example.test", "0900000011"), "other", default));
        var otherApplication = await db.TrainerApplications.SingleAsync();
        otherApplication.SubmittedAt = DateTime.UtcNow.AddMinutes(-11);
        await db.SaveChangesAsync();
        Success(await service.Submit(Request("first@example.test", "0900000011"), "owner", default));
        var ownApplication = await db.TrainerApplications.SingleAsync(a => a.ApplicantUserId == "owner");
        Success(await service.Review(ownApplication.Id, new("Interview", null), "manager", default));
        Success(await service.Review(ownApplication.Id, new("Interview", "Interview done"), "manager", default));
        Success(await service.Review(ownApplication.Id, new("Hire", null, "Junior", "owner"), "manager", default));
        Assert.Equal(TrainerApplicationStatus.Pending, (await db.TrainerApplications.AsNoTracking()
            .SingleAsync(a => a.Id == otherApplication.Id)).ApplicationStatus);
    }

    [Fact]
    public async Task ProfileUpdateUsesUserIdWithoutAnIdentityDocument()
    {
        await AddUser("trainer", "trainer@example.test", "0900000010", "PT");
        db.Add(new TrainerProfile { PTUserId = "trainer", TrainerRoleId = await db.TrainerRoles.Select(r => r.Id).SingleAsync() });
        await db.SaveChangesAsync();
        Success(await service.Submit(Request("", "", "ProfileUpdate"), "trainer", default));
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal(("trainer", "trainer@example.test", "0900000010"),
            (application.ApplicantUserId, application.Email, application.PhoneNumber));
    }

    [Fact]
    public async Task RehireUsesTheSameUserIdWhenAccountContactsChangeAfterSubmission()
    {
        var user = await AddUser("former", "first@example.test", "0900000010", "Customer");
        user.TrainerGymAccessRevoked = true;
        var profile = new TrainerProfile { PTUserId = user.UserId, IsActive = false };
        db.Add(profile);
        await db.SaveChangesAsync();
        var profileId = profile.Id;
        Success(await service.Submit(Request(user.Email, user.PhoneNumber), user.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        user.Email = "different@example.test";
        user.PhoneNumber = "0900000011";
        await db.SaveChangesAsync();
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        Success(await service.Review(application.Id, new("Hire", null, "Junior", user.UserId), "manager", default));
        var reactivated = await db.TrainerProfiles.SingleAsync();
        Assert.Equal((profileId, user.UserId, true), (reactivated.Id, reactivated.PTUserId, reactivated.IsActive));
        Assert.True((await db.ApplicationUsers.AsNoTracking().SingleAsync(u => u.UserId == user.UserId)).TrainerGymAccessRevoked);
        Assert.Contains("chưa được cấp lại", (await db.Notifications.SingleAsync(n => n.NotificationType == "TrainerRoleGranted")).Message);
        Assert.Equal(2, await db.ApplicationUsers.CountAsync());
    }

    [Fact]
    public async Task HiringClosesOtherApplicationsWithTheSamePhone()
    {
        Success(await service.Submit(Request("first@example.test", "0900000010"), null, default));
        var first = await db.TrainerApplications.SingleAsync();
        first.SubmittedAt = DateTime.UtcNow.AddMinutes(-11);
        await db.SaveChangesAsync();
        Success(await service.Submit(Request("different@example.test", "0900000010"), null, default));
        var second = await db.TrainerApplications.OrderBy(a => a.Id).LastAsync();
        Assert.Equal(2, second.SubmissionAttempt);
        Success(await service.Review(second.Id, new("Interview", null), "manager", default));
        Success(await service.Review(second.Id, new("Interview", "Interview done"), "manager", default));
        Success(await service.Review(second.Id, new("Hire", null, "Junior"), "manager", default));
        Assert.Equal(TrainerApplicationStatus.Rejected, (await db.TrainerApplications.AsNoTracking().SingleAsync(a => a.Id == first.Id)).ApplicationStatus);
    }

    [Theory]
    [InlineData("GYM.OWNER@gmail.com", "0900000012", MembershipStatus.Active)]
    [InlineData("other@example.test", "+84 900 000 010", MembershipStatus.AwaitingActivation)]
    [InlineData("other@example.test", "0900-000-010", MembershipStatus.Frozen)]
    [InlineData("gymowner@gmail.com", "0900000012", MembershipStatus.Scheduled)]
    [InlineData("gymowner@gmail.com", "0900000012", MembershipStatus.Suspended)]
    public async Task GuestMustSignInForEitherContactEvenWhenSendingAcknowledgement(
        string email, string phone, MembershipStatus status)
    {
        var owner = await AddUser("applicant", "gymowner@gmail.com", "0900000010", "Customer");
        await AddPlan(owner, ComponentType.GYM, status);
        var request = Request(email, phone) with { AcknowledgeMembershipEnd = true };
        var result = await service.Submit(request, null, default);
        Assert.Equal("TRAINER_LOGIN_REQUIRED", result.ErrorCode);
        Assert.DoesNotContain("Gym", result.ErrorMessage!);
        Assert.Empty(await db.TrainerApplications.ToListAsync());
        Assert.Empty(await db.Notifications.ToListAsync());
        Assert.Equal("TRAINER_MEMBERSHIP_CONFIRM_REQUIRED",
            (await service.Submit(request with { AcknowledgeMembershipEnd = false }, owner.UserId, default)).ErrorCode);
        var prefill = (await service.ApplicantPrefill(owner.UserId, default)).Data!;
        Assert.Equal("TRAINER_MEMBERSHIP_CONFIRM_REQUIRED",
            (await service.Submit(request with { AcknowledgedGymMembershipIds = [0] }, owner.UserId, default)).ErrorCode);
        Success(await service.Submit(request with
            { AcknowledgedGymMembershipIds = [Assert.Single(prefill.GymMemberships!).MembershipId] }, owner.UserId, default));
        Assert.Equal(owner.UserId, (await db.TrainerApplications.SingleAsync()).ApplicantUserId);
        Assert.Equal(status, (await db.MemberMemberships.SingleAsync()).MembershipStatus);
    }

    [Fact]
    public async Task YogaAndExpiredGymPlansDoNotPromptGuestForGymConsent()
    {
        var owner = await AddUser("applicant", "owner@example.test", "0900000010", "Customer");
        await AddPlan(owner, ComponentType.YOGA, MembershipStatus.Active);
        await AddPlan(owner, ComponentType.GYM, MembershipStatus.Expired);
        Success(await service.Submit(Request(owner.Email, owner.PhoneNumber), null, default));
        Assert.Null((await db.TrainerApplications.SingleAsync()).ApplicantUserId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HireCannotCancelGymPlansAcquiredAfterSubmission(bool guest)
    {
        var owner = await AddUser("applicant", "owner@example.test", "0900000010", "Customer");
        Success(await service.Submit(Request(owner.Email, owner.PhoneNumber), guest ? null : owner.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        application.ConsentAt = DateTime.UtcNow.AddMinutes(-1);
        await AddPlan(owner, ComponentType.GYM, MembershipStatus.Active);
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        var result = await service.Review(application.Id, new("Hire", null, "Junior", owner.UserId), "manager", default);
        Assert.Equal("TRAINER_MEMBERSHIP_RECONFIRM_REQUIRED", result.ErrorCode);
        Assert.Equal(MembershipStatus.Active, (await db.MemberMemberships.SingleAsync()).MembershipStatus);
        Assert.Empty(await db.TrainerProfiles.ToListAsync());
    }

    [Fact]
    public async Task YogaHireRetainsPaidPlanAndExplainsHowToManageExistingBookings()
    {
        var loginRole = await db.ApplicationRoles.SingleAsync(r => r.RoleName == "YogaInstructor");
        db.Add(new TrainerRole { RoleName = TrainerRole.Yoga, RoleId = loginRole.Id });
        var owner = await AddUser("applicant", "owner@example.test", "0900000010", "Customer");
        await AddPlan(owner, ComponentType.YOGA, MembershipStatus.Active);
        var request = Request(owner.Email, owner.PhoneNumber) with { TrainerRole = TrainerRole.Yoga };
        Success(await service.Submit(request, owner.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        Success(await service.Review(application.Id, new("Hire", null, "Junior", owner.UserId), "manager", default));

        db.ChangeTracker.Clear();
        var role = await db.ApplicationUserRoles.SingleAsync(r => r.UserId == owner.UserId);
        Assert.Equal(loginRole.Id, role.RoleId);
        Assert.Equal(MembershipStatus.Active, (await db.MemberMemberships.SingleAsync()).MembershipStatus);
        var notice = await db.Notifications.SingleAsync(n => n.RecipientUserId == owner.UserId &&
            n.NotificationType == "TrainerRoleGranted");
        Assert.Contains("Lịch học Yoga", notice.Message);
        Assert.Contains("không đăng ký thêm lớp Yoga", notice.Message);
    }

    [Fact]
    public async Task GymConsentMustCoverExactlyThePlansShownAndSurviveReload()
    {
        var owner = await AddUser("applicant", "owner@example.test", "0900000010", "Customer");
        await AddPlan(owner, ComponentType.GYM, MembershipStatus.Active);
        var first = Assert.Single((await service.ApplicantPrefill(owner.UserId, default)).Data!.GymMemberships!).MembershipId;
        await AddPlan(owner, ComponentType.GYM, MembershipStatus.AwaitingActivation);
        var request = Request(owner.Email, owner.PhoneNumber) with { AcknowledgeMembershipEnd = true };
        foreach (var ids in new int[]?[] { null, [], [first], [first, first] })
        {
            var rejected = await service.Submit(request with { AcknowledgedGymMembershipIds = ids }, owner.UserId, default);
            Assert.Equal("TRAINER_MEMBERSHIP_CONFIRM_REQUIRED", rejected.ErrorCode);
        }
        Assert.Empty(await db.TrainerApplications.ToListAsync());
        var plans = (await service.ApplicantPrefill(owner.UserId, default)).Data!.GymMemberships!;
        var confirmed = plans.Select(m => m.MembershipId).OrderDescending().ToArray();
        Assert.Equal(2, confirmed.Length);
        Success(await service.Submit(request with { AcknowledgedGymMembershipIds = confirmed }, owner.UserId, default));
        db.ChangeTracker.Clear();
        var application = await db.TrainerApplications.SingleAsync();
        Assert.Equal(confirmed.Order(), application.AcknowledgedGymMembershipIds);
    }

    [Fact]
    public async Task LegacyApplicationWithOnlyConsentTimeCannotCancelGymMembership()
    {
        var owner = await AddUser("applicant", "owner@example.test", "0900000010", "Customer");
        await AddPlan(owner, ComponentType.GYM, MembershipStatus.Active);
        var gym = await db.MemberMemberships.SingleAsync();
        Success(await service.Submit(Request(owner.Email, owner.PhoneNumber) with
            { AcknowledgeMembershipEnd = true, AcknowledgedGymMembershipIds = [gym.Id] }, owner.UserId, default));
        var application = await db.TrainerApplications.SingleAsync();
        application.AcknowledgedGymMembershipIds = null;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Success(await service.Review(application.Id, new("Interview", null), "manager", default));
        Success(await service.Review(application.Id, new("Interview", "Interview done"), "manager", default));
        var result = await service.Review(application.Id, new("Hire", null, "Junior", owner.UserId), "manager", default);
        Assert.Equal("TRAINER_MEMBERSHIP_RECONFIRM_REQUIRED", result.ErrorCode);
        Assert.Equal(MembershipStatus.Active, (await db.MemberMemberships.SingleAsync()).MembershipStatus);
        Assert.Empty(await db.TrainerProfiles.ToListAsync());
    }

    private async Task AddPlan(ApplicationUser owner, ComponentType type, MembershipStatus status)
    {
        var component = new PackageComponent { ComponentType = type, DurationMonths = 1 };
        var plan = new Package { Name = type.ToString(), Components = [component], Price = 100000 };
        var order = new Order { Purchaser = owner, OrderNumber = Guid.NewGuid().ToString("N"), OrderStatus = OrderStatus.Paid };
        var item = new OrderItem { Order = order, Package = plan, Beneficiary = owner, PackageNameSnapshot = plan.Name };
        var today = TrainerApplicantRules.Today();
        db.Add(new MemberMembership
        {
            Member = owner, OrderItem = item, PackageComponent = component, MembershipStatus = status,
            StartDate = today.AddDays(-7), EndDate = status == MembershipStatus.Expired ? today.AddDays(-1) : today.AddDays(23)
        });
        await db.SaveChangesAsync();
    }

    private async Task<ApplicationUser> AddUser(string id, string email, string phone, string role)
    {
        var user = new ApplicationUser
        {
            UserId = id,
            Gym = gym,
            FullName = id,
            Email = email,
            PhoneNumber = phone,
            AccountStatus = AccountStatus.Active,
            PasswordHash = "Synthetic test password hash"
        };
        db.Add(user);
        db.Add(new ApplicationUserRole { User = user, RoleId = await db.ApplicationRoles.Where(r => r.RoleName == role).Select(r => r.Id).SingleAsync() });
        await db.SaveChangesAsync();
        return user;
    }

    private static SubmitTrainerApplicationRequest Request(string email, string phone, string type = "Recruitment") =>
        new("Contact Applicant", email, phone, new DateOnly(2000, 1, 1), "Other", "Strength", 3,
            "Strength coach", true, [], type,
            CertificateLinks: [new("https://certificates.example.test/verified")], TrainerRole: "PT");

    private static void Success<T>(Result<T> result) => Assert.True(result.IsSuccess, $"{result.ErrorCode}: {result.ErrorMessage}");

    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    private sealed class ContactContext(DbContextOptions<VfmsDbContext> options) : VfmsDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<FaceData>().Property(f => f.FaceNetEmbedding).HasColumnType("BLOB");
            builder.Entity<Voucher>().Property(v => v.Code).UseCollation("NOCASE");
        }
    }

    // Retain real queries, persistence and transactions; only SQL Server's sp_getapplock is unavailable in SQLite.
    public class SqliteRecruitmentRepository : DispatchProxy
    {
        public ITrainerRepository Repository { get; set; } = null!;
        public VfmsDbContext Db { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name == "RunExclusiveAsync"
            ? typeof(SqliteRecruitmentRepository).GetMethod(nameof(Execute))!.MakeGenericMethod(method.GetGenericArguments()).Invoke(this, args)
            : method.Invoke(Repository, args);
        public async Task<Result<T>> Execute<T>(Func<Task<Result<T>>> work, CancellationToken ct)
        {
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            var result = await work();
            if (result.IsSuccess) { await Db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); }
            else { await transaction.RollbackAsync(ct); Db.ChangeTracker.Clear(); }
            return result;
        }
    }
}
