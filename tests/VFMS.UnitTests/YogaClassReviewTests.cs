using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.SystemAdministration;
using VFMS.Contracts.Yoga;
using VFMS.Contracts.Yoga.Validators;
using VFMS.Domain.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests;

/// <summary>GBR-148 / UC-91: members who attended a yoga class rate it 1–5 stars with an optional comment.</summary>
public sealed class YogaClassReviewTests
{
    // 2026-11-10 03:00 UTC = 10:00 at the gym (UTC+7).
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 10, 3, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Today = new(2026, 11, 10);

    private readonly ReviewFake _repo = new();
    private readonly BannedWordsFake _banned = new();
    private readonly YogaClassReviewService _service;

    public YogaClassReviewTests()
    {
        _repo.Classes.Add(Class(1, YogaClassStatus.Open));
        _repo.Attended.Add((1, "m-present"));
        _service = new YogaClassReviewService(_repo, _banned, Clock);
    }

    private static YogaClass Class(int id, YogaClassStatus status, params (DateOnly Date, YogaScheduleStatus Status)[] sessions)
    {
        var c = new YogaClass
        {
            Id = id,
            ClassName = "Hatha Morning",
            InstructorUserId = "yi-1",
            ClassStatus = status,
            MaxParticipants = 10,
            MinParticipants = 2,
            DifficultyLevel = "Beginner",
            StartDate = Today.AddDays(-14),
            EndDate = Today.AddDays(14),
            RegistrationDeadline = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            Instructor = new ApplicationUser { UserId = "yi-1", FullName = "Hương", AccountStatus = AccountStatus.Active },
            YogaClassType = new YogaClassType { TypeName = "Hatha" },
        };
        var n = id * 100;
        foreach (var (date, st) in sessions)
            c.Schedules.Add(new YogaClassSchedule
            {
                Id = n++,
                YogaClassId = id,
                ScheduledDate = date,
                StartTime = new TimeOnly(7, 0),
                EndTime = new TimeOnly(8, 0),
                ScheduleStatus = st,
                YogaStudio = new YogaStudio { StudioName = "Lotus", FloorNumber = 3 },
            });
        return c;
    }

    // ── Who may review ───────────────────────────────────────────

    [Fact]
    public async Task Member_marked_present_can_create_a_review()
    {
        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(5, "  Rất tốt  "));

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("Rất tốt", result.Data!.Comment);
        Assert.True(result.Data.IsMine);
        Assert.Single(_repo.Reviews);
    }

    [Fact]
    public async Task Member_who_never_attended_is_refused_with_msg63()
    {
        var result = await _service.SaveMyReviewAsync(1, "m-absent", new YogaClassReviewRequest(4, "ok"));

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal("YOGA_REVIEW_ATTENDANCE_REQUIRED", result.ErrorCode);
        Assert.Equal(YogaClassReviewService.AttendFirstMessage, result.ErrorMessage);
        Assert.Empty(_repo.Reviews);
    }

    [Theory]
    [InlineData(YogaClassStatus.Draft)]
    public async Task Draft_class_is_not_found(YogaClassStatus status)
    {
        _repo.Classes.Add(Class(2, status));
        _repo.Attended.Add((2, "m-present"));

        Assert.Equal(404, (await _service.SaveMyReviewAsync(2, "m-present", new YogaClassReviewRequest(5, "ok"))).StatusCode);
        Assert.Equal(404, (await _service.GetDetailAsync(2, null)).StatusCode);
    }

    [Fact]
    public async Task Cancelled_class_can_still_be_reviewed_by_an_attendee()
    {
        _repo.Classes.Add(Class(3, YogaClassStatus.Cancelled));
        _repo.Attended.Add((3, "m-present"));

        Assert.True((await _service.SaveMyReviewAsync(3, "m-present", new YogaClassReviewRequest(3, "ok"))).IsSuccess);
    }

    // ── Content rules ────────────────────────────────────────────

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task Rating_outside_1_to_5_is_refused(int rating)
    {
        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(rating, "ok"));

        Assert.Equal("YOGA_REVIEW_INVALID_RATING", result.ErrorCode);
        Assert.Empty(_repo.Reviews);
    }

    [Fact]
    public async Task Comment_over_500_characters_is_refused_and_500_is_allowed()
    {
        var tooLong = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(4, new string('a', 501)));
        var max = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(4, new string('a', 500)));

        Assert.Equal("YOGA_REVIEW_COMMENT_TOO_LONG", tooLong.ErrorCode);
        Assert.True(max.IsSuccess);
    }

    [Fact]
    public async Task Comment_with_a_banned_word_is_refused()
    {
        _banned.Words.Add("xấu");

        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(1, "lớp xấu"));

        Assert.Equal("CONTENT_BANNED_WORD", result.ErrorCode);
        Assert.Contains("xấu", result.ErrorMessage);
        Assert.Empty(_repo.Reviews);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Comment_is_required(string? comment)
    {
        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(5, comment!));

        Assert.Equal("YOGA_REVIEW_COMMENT_REQUIRED", result.ErrorCode);
        Assert.Empty(_repo.Reviews);
    }

    [Fact]
    public void Validator_matches_the_service_rules()
    {
        var validator = new YogaClassReviewRequestValidator();

        Assert.True(validator.Validate(new YogaClassReviewRequest(1, "ok")).IsValid);
        Assert.False(validator.Validate(new YogaClassReviewRequest(1, " ")).IsValid);
        Assert.False(validator.Validate(new YogaClassReviewRequest(0, "ok")).IsValid);
        Assert.False(validator.Validate(new YogaClassReviewRequest(5, new string('a', 501))).IsValid);
    }

    // ── One review per member: edit and delete ───────────────────

    [Fact]
    public async Task Saving_again_updates_the_same_review()
    {
        await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(3, "ổn"));
        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(5, "tuyệt"));

        Assert.Equal(200, result.StatusCode);
        var review = Assert.Single(_repo.Reviews);
        Assert.Equal(5, review.Rating);
        Assert.Equal("tuyệt", review.Comment);
    }

    [Fact]
    public async Task Concurrent_duplicate_insert_returns_409()
    {
        _repo.LoseNextInsertRace = true;

        var result = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(4, "ok"));

        Assert.Equal(409, result.StatusCode);
        Assert.Equal("YOGA_REVIEW_EXISTS", result.ErrorCode);
    }

    [Fact]
    public async Task Member_can_delete_their_review_and_review_again()
    {
        await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(2, "ok"));

        var deleted = await _service.DeleteMyReviewAsync(1, "m-present");
        var again = await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(4, "ok"));

        Assert.True(deleted.IsSuccess);
        Assert.Equal(201, again.StatusCode);
        Assert.Equal(4, Assert.Single(_repo.Reviews).Rating);
    }

    [Fact]
    public async Task Deleting_without_a_review_is_404()
    {
        Assert.Equal(404, (await _service.DeleteMyReviewAsync(1, "m-present")).StatusCode);
    }

    // ── Class page ───────────────────────────────────────────────

    [Fact]
    public async Task Detail_shows_average_reviews_and_the_members_own_review()
    {
        _repo.Attended.Add((1, "m-2"));
        await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(5, "ok"));
        await _service.SaveMyReviewAsync(1, "m-2", new YogaClassReviewRequest(4, "khá"));

        var mine = (await _service.GetDetailAsync(1, "m-present")).Data!;
        var anonymous = (await _service.GetDetailAsync(1, null)).Data!;

        Assert.Equal(4.5, mine.AverageRating);
        Assert.Equal(2, mine.ReviewCount);
        Assert.Equal(5, mine.MyReview!.Rating);
        Assert.True(mine.CanReview);
        Assert.Null(mine.ReviewHint);
        Assert.Null(anonymous.MyReview);
        Assert.False(anonymous.CanReview);
        Assert.Null(anonymous.ReviewHint);
        Assert.DoesNotContain(anonymous.Reviews, r => r.IsMine);
    }

    [Fact]
    public async Task Detail_tells_a_member_who_has_not_attended_why_they_cannot_review()
    {
        var detail = (await _service.GetDetailAsync(1, "m-absent")).Data!;

        Assert.False(detail.CanReview);
        Assert.Equal(YogaClassReviewService.AttendFirstMessage, detail.ReviewHint);
        Assert.Null(detail.AverageRating);
    }

    [Fact]
    public async Task Detail_lists_only_upcoming_sessions_that_are_not_cancelled()
    {
        _repo.Classes.Add(Class(4, YogaClassStatus.Open,
            (Today.AddDays(-1), YogaScheduleStatus.Scheduled), (Today.AddDays(1), YogaScheduleStatus.Cancelled), (Today.AddDays(2), YogaScheduleStatus.Scheduled)));

        var detail = (await _service.GetDetailAsync(4, null)).Data!;

        Assert.Equal(Today.AddDays(2), Assert.Single(detail.UpcomingSessions).ScheduledDate);
        Assert.Equal(YogaClassPhase.InProgress, detail.Phase);
    }

    // ── GBR-149: all runs of a reopened class share one set of reviews ──

    [Fact]
    public async Task Reopened_run_shows_and_edits_the_review_written_on_the_first_run()
    {
        var run2 = Class(20, YogaClassStatus.Open);
        run2.OriginalClassId = 1;
        _repo.Classes.Add(run2);
        await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(3, "đợt 1"));

        var detail = (await _service.GetDetailAsync(20, "m-present")).Data!;
        var edited = await _service.SaveMyReviewAsync(20, "m-present", new YogaClassReviewRequest(5, "đợt 2 hay hơn"));

        Assert.Equal(3, detail.MyReview!.Rating);
        Assert.True(detail.CanReview);
        Assert.Equal(200, edited.StatusCode);   // the same review, not a second one
        var review = Assert.Single(_repo.Reviews);
        Assert.Equal((1, 5), (review.YogaClassId, review.Rating));
    }

    [Fact]
    public async Task Attending_only_the_new_run_is_enough_to_review_the_class()
    {
        var run2 = Class(21, YogaClassStatus.Open);
        run2.OriginalClassId = 1;
        _repo.Classes.Add(run2);
        _repo.Attended.Add((1, "m-run2"));   // the fake keys attendance by the root, like the repository query

        var result = await _service.SaveMyReviewAsync(21, "m-run2", new YogaClassReviewRequest(4, "ok"));

        Assert.Equal(201, result.StatusCode);
        Assert.Equal(1, Assert.Single(_repo.Reviews, r => r.MemberUserId == "m-run2").YogaClassId);
    }

    // ── Manager / Staff list (/manager/feedback) ─────────────────

    [Fact]
    public async Task Management_list_filters_by_rating_and_pages()
    {
        _repo.Attended.Add((1, "m-2"));
        await _service.SaveMyReviewAsync(1, "m-present", new YogaClassReviewRequest(5, "tuyệt"));
        await _service.SaveMyReviewAsync(1, "m-2", new YogaClassReviewRequest(3, "ổn"));

        var all = (await _service.ListForManagementAsync(new YogaClassReviewListRequest())).Data!;
        var three = (await _service.ListForManagementAsync(new YogaClassReviewListRequest(Rating: 3))).Data!;
        var bad = await _service.ListForManagementAsync(new YogaClassReviewListRequest(Rating: 6));

        Assert.Equal(2, all.TotalCount);
        Assert.Equal("Hatha Morning", all.Items.First().ClassName);
        Assert.Equal("Name m-2", Assert.Single(three.Items).MemberName);
        Assert.Equal("INVALID_REVIEW_FILTER", bad.ErrorCode);
    }

    // ── Completed phase ──────────────────────────────────────────

    [Fact]
    public void Class_is_completed_once_its_last_active_session_has_ended()
    {
        var localNow = Today.ToDateTime(new TimeOnly(10, 0));
        var ended = Class(5, YogaClassStatus.Open, (Today.AddDays(-2), YogaScheduleStatus.Scheduled), (Today.AddDays(3), YogaScheduleStatus.Cancelled));
        var running = Class(6, YogaClassStatus.Open, (Today.AddDays(-2), YogaScheduleStatus.Scheduled), (Today.AddDays(3), YogaScheduleStatus.Scheduled));
        var empty = Class(7, YogaClassStatus.Open);

        Assert.Equal(YogaClassPhase.Completed, YogaClassService.PhaseOf(ended, localNow));
        Assert.Equal(YogaClassPhase.InProgress, YogaClassService.PhaseOf(running, localNow));
        Assert.NotEqual(YogaClassPhase.Completed, YogaClassService.PhaseOf(empty, localNow));
        Assert.Null(YogaClassService.PhaseOf(Class(8, YogaClassStatus.Cancelled, (Today.AddDays(-2), YogaScheduleStatus.Scheduled)), localNow));
    }

    // ── Fakes ────────────────────────────────────────────────────

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ReviewFake : IYogaClassReviewRepository
    {
        public List<YogaClass> Classes { get; } = [];
        public List<YogaClassReview> Reviews { get; } = [];
        public HashSet<(int ClassId, string MemberId)> Attended { get; } = [];
        public bool LoseNextInsertRace { get; set; }
        private int _nextId = 1;

        public void Add<TEntity>(TEntity entity) where TEntity : BaseEntity { }
        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            foreach (var r in Reviews) r.UpdatedAt = DateTime.UtcNow.AddMinutes(1);
            return Task.CompletedTask;
        }
        public Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken cancellationToken = default) => work();
        public Task<IReadOnlyList<string>> GetActiveUserIdsInRoleAsync(string roleName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<YogaClass?> GetClassAsync(int classId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Classes.FirstOrDefault(c => c.Id == classId));
        public Task<IReadOnlyList<YogaClassReview>> GetReviewsAsync(int classId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<YogaClassReview>>(Reviews.Where(r => r.YogaClassId == classId).OrderByDescending(r => r.Id).ToArray());
        public Task<YogaClassReview?> GetReviewAsync(int classId, string memberUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Reviews.FirstOrDefault(r => r.YogaClassId == classId && r.MemberUserId == memberUserId));
        public Task<bool> AttendedAsync(int classId, string memberUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Attended.Contains((classId, memberUserId)));
        public Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(userIds.Distinct().ToDictionary(id => id, id => "Name " + id));

        public Task<bool> TryAddAsync(YogaClassReview review, CancellationToken cancellationToken = default)
        {
            if (LoseNextInsertRace)
            {
                LoseNextInsertRace = false;
                return Task.FromResult(false);
            }
            review.Id = _nextId++;
            review.Member = new ApplicationUser { UserId = review.MemberUserId, FullName = "Name " + review.MemberUserId };
            Reviews.Add(review);
            return Task.FromResult(true);
        }

        public void Remove(YogaClassReview review) => Reviews.Remove(review);

        public Task<(IReadOnlyList<YogaClassReview> Items, int Total)> SearchAsync(
            string? search, int? rating, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var found = Reviews
                .Where(r => search is null || r.Comment.Contains(search) || r.Member.FullName.Contains(search))
                .Where(r => rating is null || r.Rating == rating)
                .OrderByDescending(r => r.Id).ToArray();
            foreach (var r in found) r.YogaClass ??= Classes.First(c => c.Id == r.YogaClassId);
            return Task.FromResult<(IReadOnlyList<YogaClassReview>, int)>((found.Skip((page - 1) * pageSize).Take(pageSize).ToArray(), found.Length));
        }
    }

    private sealed class BannedWordsFake : IBannedWordService
    {
        public List<string> Words { get; } = [];

        public Task<IReadOnlyList<string>> FindBannedWordsAsync(string? text, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(text is null ? [] : Words.Where(w => text.Contains(w, StringComparison.OrdinalIgnoreCase)).ToArray());

        public Task<Result<PagedResponse<BannedWordResponse>>> GetWordsAsync(BannedWordListRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Result<BannedWordResponse>> GetWordAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Result<BannedWordResponse>> CreateAsync(BannedWordRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Result<BannedWordResponse>> UpdateAsync(int id, BannedWordRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<Result<BannedWordResponse>> SetActiveAsync(int id, bool isActive, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
