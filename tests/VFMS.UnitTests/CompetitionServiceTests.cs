using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Competitions;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.UnitTests.Feature34;

namespace VFMS.UnitTests;

public sealed class CompetitionServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetCompetitionsUsesActualParticipantCountForEveryItem()
    {
        var first = Competition(1, "First");
        var second = Competition(2, "Second");
        var (service, repository) = Create();
        repository.Returns("SearchCompetitionsAsync", ((IReadOnlyList<Competition>)[first, second], 2))
            .On("CountActiveParticipantsAsync", args => (int)args[0]! * 10);

        var result = await service.GetCompetitionsAsync(new CompetitionListRequest(Page: 1, PageSize: 10));

        Assert.True(result.IsSuccess);
        Assert.Equal(new[] { 10, 20 }, result.Data!.Items.Select(item => item.ParticipantCount));
    }

    [Fact]
    public async Task GetCompetitionsRejectsUnknownStatusBeforeSearching()
    {
        var (service, repository) = Create();

        var result = await service.GetCompetitionsAsync(new CompetitionListRequest(Status: "not-a-status"));

        Assert.False(result.IsSuccess);
        Assert.Equal("COMPETITION_INVALID_STATUS", result.ErrorCode);
        Assert.Equal(0, repository.Count("SearchCompetitionsAsync"));
    }

    [Fact]
    public async Task RegisterCreatesJoinAndAuditWithinRegistrationWindow()
    {
        var competition = Competition(8, "Winter Challenge", CompetitionStatus.Published);
        competition.RegistrationStart = Now.AddDays(-1);
        competition.RegistrationEnd = Now.AddDays(1);
        competition.StartDate = Now.AddDays(2);
        var (service, repository) = Create();
        repository.Returns("GetCompetitionAsync", competition)
            .Returns("IsParticipantAsync", false)
            .Returns("CountActiveParticipantsAsync", 0)
            .Returns("GetParticipantAsync", null)
            .On("ExecuteInTransactionAsync", args => ((Func<Task>)args[0]!).Invoke());

        var result = await service.RegisterAsync(competition.Id, "member-1", "192.0.2.5");

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        var join = Assert.Single(repository.Added.OfType<CompetitionJoin>());
        Assert.Equal(competition.Id, join.CompetitionId);
        Assert.Equal("member-1", join.MemberUserId);
        Assert.Equal(Now, join.RegisteredAt);
        Assert.Equal(CompetitionJoinStatus.Registered, join.Status);
        var audit = Assert.Single(repository.Added.OfType<AuditLog>());
        Assert.Equal("member-1", audit.ActorUserId);
        Assert.Equal(AuditActionType.Create, audit.ActionType);
        Assert.Single(repository.Added.OfType<Notification>());
        Assert.Equal(1, repository.Count("ExecuteInTransactionAsync"));
    }

    [Fact]
    public async Task RegisterRejectsFullCompetitionWithoutCreatingRecords()
    {
        var competition = Competition(8, "Full", CompetitionStatus.Published);
        competition.RegistrationStart = Now.AddDays(-1);
        competition.RegistrationEnd = Now.AddDays(1);
        competition.MaxParticipants = 1;
        var (service, repository) = Create();
        repository.Returns("GetCompetitionAsync", competition)
            .Returns("IsParticipantAsync", false)
            .Returns("CountActiveParticipantsAsync", 1);

        var result = await service.RegisterAsync(competition.Id, "member-1", null);

        Assert.False(result.IsSuccess);
        Assert.Equal("COMPETITION_FULL", result.ErrorCode);
        Assert.Equal(0, repository.Count("ExecuteInTransactionAsync"));
        Assert.Empty(repository.Added);
    }

    [Fact]
    public async Task CreateTrimsCompetitionFieldsAndAuditsDraftCreation()
    {
        var (service, repository) = Create();
        repository.Returns("CompetitionNameExistsAsync", false)
            .Returns("GetCompetitionWithDetailsAsync", null)
            .On("ExecuteInTransactionAsync", args => ((Func<Task>)args[0]!).Invoke());

        var result = await service.CreateAsync(
            new CompetitionRequest(
                "  Spring Event  ", Now.AddDays(-1), Now.AddDays(1), Now.AddDays(2), Now.AddDays(3),
                Description: "  A description  "),
            "manager", "192.0.2.7");

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("Spring Event", result.Data!.Name);
        Assert.Equal("A description", result.Data.Description);
        Assert.Equal(nameof(Competition), Assert.Single(repository.Added.OfType<AuditLog>()).AuditEntity);
        Assert.Equal(CompetitionStatus.Draft.ToString(), result.Data.Status);
    }

    [Fact]
    public async Task GetLeaderboardExcludesDisqualifiedAndSortsRankedResultsFirst()
    {
        var competition = Competition(5, "Finals", CompetitionStatus.Completed);
        competition.Prizes.Add(new CompetitionPrize { Rank = 1, PrizeName = "Gold" });
        var ranked = Join(11, 1, CompetitionJoinStatus.Completed, score: 90);
        var unranked = Join(12, null, CompetitionJoinStatus.Registered, score: 80);
        var disqualified = Join(13, 2, CompetitionJoinStatus.Disqualified, score: 100);
        var (service, repository) = Create();
        repository.Returns("GetCompetitionWithDetailsAsync", competition)
            .On("SearchParticipantsAsync", args =>
            {
                var pageSize = (int)args[4]!;
                var entries = pageSize == 100
                    ? new[] { unranked, disqualified, ranked }
                    : new[] { unranked, disqualified, ranked };
                return ((IReadOnlyList<CompetitionJoin>)entries, 3);
            });

        var result = await service.GetLeaderboardAsync(competition.Id);

        Assert.True(result.IsSuccess);
        var entries = result.Data!;
        Assert.Equal(new[] { 11, 12 }, entries.Select(item => item.JoinId));
        Assert.Equal("Gold", entries.First().PrizeName);
    }

    [Fact]
    public async Task RecordResultUpdatesPreliminaryScoreAndCleansNote()
    {
        var join = Join(22, null, CompetitionJoinStatus.Registered);
        join.Competition = Competition(5, "Finals");
        join.Competition.StartDate = Now;
        var (service, repository) = Create();
        repository.Returns("GetParticipantAsync", join);

        var result = await service.RecordResultAsync(
            join.Id, new RecordCompetitionResultRequest(Score: 92.5m, Rank: 1, Note: "  Excellent  "),
            "staff-1", "192.0.2.3");

        Assert.True(result.IsSuccess);
        Assert.Equal(92.5m, join.Score);
        Assert.Equal(1, join.Rank);
        Assert.Equal("Excellent", join.Note);
        Assert.Equal(CompetitionJoinStatus.Registered, join.Status);
        var audit = Assert.Single(repository.Added.OfType<AuditLog>());
        Assert.Equal("staff-1", audit.ActorUserId);
        Assert.Equal(nameof(CompetitionJoin), audit.AuditEntity);
        Assert.Equal(1, repository.Count("SaveChangesAsync"));
    }

    [Fact]
    public async Task RecordResultRejectsCompetitionThatHasNotStarted()
    {
        var join = Join(22, null, CompetitionJoinStatus.Registered);
        join.Competition = Competition(5, "Upcoming");
        join.Competition.StartDate = Now.AddTicks(1);
        var (service, repository) = Create();
        repository.Returns("GetParticipantAsync", join);

        var result = await service.RecordResultAsync(
            join.Id, new RecordCompetitionResultRequest(Score: 92.5m, Rank: 1), "staff-1", null);

        Assert.False(result.IsSuccess);
        Assert.Equal("COMPETITION_NOT_STARTED", result.ErrorCode);
        Assert.Null(join.Score);
        Assert.Null(join.Rank);
        Assert.Empty(repository.Added);
        Assert.Equal(0, repository.Count("SaveChangesAsync"));
    }

    [Fact]
    public async Task RecordResultDoesNotAllowStaffToChangeConfirmedResult()
    {
        var join = Join(22, 1, CompetitionJoinStatus.Completed);
        join.Score = 92.5m;
        var (service, repository) = Create();
        repository.Returns("GetParticipantAsync", join);

        var result = await service.RecordResultAsync(
            join.Id, new RecordCompetitionResultRequest(Score: 10, Rank: 2), "staff-1", null);

        Assert.False(result.IsSuccess);
        Assert.Equal("COMPETITION_RESULT_ALREADY_CONFIRMED", result.ErrorCode);
        Assert.Equal(92.5m, join.Score);
        Assert.Equal(1, join.Rank);
        Assert.Empty(repository.Added);
    }

    [Fact]
    public async Task StaffCanDisqualifyAndReinstateAnUnconfirmedParticipant()
    {
        var join = Join(22, null, CompetitionJoinStatus.Registered);
        var (service, repository) = Create();
        repository.Returns("GetParticipantAsync", join);

        var disqualified = await service.DisqualifyAsync(join.Id, "staff-1", null);
        var reinstated = await service.ReinstateAsync(join.Id, "staff-1", null);

        Assert.True(disqualified.IsSuccess);
        Assert.Equal(CompetitionJoinStatus.Disqualified.ToString(), disqualified.Data!.Status);
        Assert.True(reinstated.IsSuccess);
        Assert.Equal(CompetitionJoinStatus.Registered.ToString(), reinstated.Data!.Status);
        Assert.Equal(2, repository.Added.OfType<AuditLog>().Count());
    }

    private static (CompetitionService Service, Stub<ICompetitionRepository> Repository) Create()
    {
        var (repository, _) = Stub<ICompetitionRepository>.Create();
        var control = (Stub<ICompetitionRepository>)(object)repository;
        control.On("WithResultsLockAsync", args => ((Delegate)args[0]!).DynamicInvoke());
        return (new CompetitionService(repository, new FixedClock(new DateTimeOffset(Now))), control);
    }

    private static Competition Competition(int id, string name, CompetitionStatus status = CompetitionStatus.Draft) => new()
    {
        Id = id,
        CompetitionName = name,
        Status = status,
        RegistrationStart = Now.AddDays(-1),
        RegistrationEnd = Now.AddDays(1),
        StartDate = Now.AddDays(2),
        EndDate = Now.AddDays(3),
        CreatedByUserId = "manager"
    };

    private static CompetitionJoin Join(int id, int? rank, CompetitionJoinStatus status, decimal? score = null) => new()
    {
        Id = id,
        CompetitionId = 5,
        MemberUserId = $"member-{id}",
        Member = new ApplicationUser { UserId = $"member-{id}", FullName = $"Member {id}" },
        Status = status,
        Rank = rank,
        Score = score
    };
}
