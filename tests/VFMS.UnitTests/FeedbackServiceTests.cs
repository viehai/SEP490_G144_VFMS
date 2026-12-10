using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Feedback;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.UnitTests.Feature34;

namespace VFMS.UnitTests;

public sealed class FeedbackServiceTests
{
    [Fact]
    public async Task ListPublicRejectsInvalidPageWithoutQueryingRepository()
    {
        var (service, repository, _) = Create();

        var result = await service.ListPublicAsync(new FeedbackListRequest(Page: 0), "member");

        Assert.False(result.IsSuccess);
        Assert.Equal("INVALID_REVIEW_FILTER", result.ErrorCode);
        Assert.Equal(400, result.StatusCode);
        Assert.Equal(0, repository.Count("SearchPublicAsync"));
    }

    [Fact]
    public async Task ListPublicMapsFeedbackAndIdentifiesCurrentMember()
    {
        var review = Review("member-1", "Good", 4);
        review.Package = new Package { Name = "Gym plan" };
        var (service, repository, _) = Create();
        repository.Returns("SearchPublicAsync", ((IReadOnlyList<TrainerReview>)[review], 3));

        var result = await service.ListPublicAsync(
            new FeedbackListRequest(Search: " gym ", Rating: 4, Page: 2, PageSize: 5), "member-1");

        Assert.True(result.IsSuccess);
        var page = result.Data!;
        Assert.Equal(2, page.Page);
        Assert.Equal(3, page.TotalCount);
        var item = Assert.Single(page.Items);
        Assert.Equal("Member member-1", item.MemberName);
        Assert.Equal("Gym plan", item.PackageName);
        Assert.True(item.IsMine);
        var call = Assert.Single(repository.Calls.Where(c => c.Name == "SearchPublicAsync"));
        Assert.Equal(" gym ", call.Args[0]);
        Assert.Equal(4, call.Args[1]);
        Assert.Equal(2, call.Args[2]);
        Assert.Equal(5, call.Args[3]);
    }

    [Fact]
    public async Task ManagementAndMemberListsApplyDifferentRepositoryScopes()
    {
        var review = Review("member-1", "Helpful", 4);
        var (service, repository, _) = Create();
        repository.Returns("SearchAsync", ((IReadOnlyList<TrainerReview>)[review], 1));

        var managed = await service.ListForManagementAsync(new FeedbackListRequest(Status: "Approved"));
        var mine = await service.ListMineAsync(new FeedbackListRequest(Rating: 4), "member-1");

        Assert.True(managed.IsSuccess);
        Assert.True(mine.IsSuccess);
        Assert.Equal("Helpful", Assert.Single(managed.Data!.Items).Comment);
        Assert.Equal("member-1", Assert.Single(mine.Data!.Items).MemberUserId);
        var calls = repository.Calls.Where(c => c.Name == "SearchAsync").ToArray();
        Assert.Equal(2, calls.Length);
        Assert.Null(calls[0].Args[3]);
        Assert.Equal("member-1", calls[1].Args[3]);
    }

    [Fact]
    public async Task PackageReviewsAllowUsedMemberWithoutExistingReview()
    {
        var response = new PackageReviewsResponse(2, 4.5, new(1, 5, 2, []));
        var package = new Package
        {
            Components = [new PackageComponent { ComponentType = ComponentType.GYM }]
        };
        var (service, repository, _) = Create();
        repository.Returns("GetReviewablePackageAsync", package)
            .Returns("ListPackageReviewsAsync", response)
            .Returns("GetPackageReviewStatusAsync", null)
            .Returns("HasUsedPackageAsync", true);

        var result = await service.GetPackageReviewsAsync(7, "member-1", 1, null, default);

        Assert.True(result.IsSuccess);
        Assert.True(result.Data!.CanReview);
        Assert.Null(result.Data.MyReviewStatus);
        Assert.Equal(1, repository.Count("HasUsedPackageAsync"));
    }

    [Fact]
    public async Task SubmitTrimsCommentAndPersistsApprovedVisibleFeedback()
    {
        TrainerReview? saved = null;
        var (service, repository, bannedWords) = Create();
        repository.Returns("GetUserAsync", User("member-1"));
        repository.On("SaveAsync", args =>
        {
            saved = (TrainerReview)args[0]!;
            return Task.CompletedTask;
        });
        bannedWords.Returns("FindBannedWordsAsync", Array.Empty<string>());

        var result = await service.SubmitAsync(
            new FeedbackSubmitRequest(null, 5, "  Great gym  "), "member-1");

        Assert.True(result.IsSuccess);
        Assert.Equal(201, result.StatusCode);
        Assert.NotNull(saved);
        Assert.Equal("Great gym", saved.Comment);
        Assert.Equal(5, saved.Rating);
        Assert.Equal(TrainerReviewStatus.Approved, saved.ReviewStatus);
        Assert.True(saved.IsVisible);
        Assert.Equal("member-1", saved.TrainerUserId);
        Assert.Equal("member-1", saved.MemberUserId);
        Assert.Equal(1, repository.Count("SaveAsync"));
    }

    [Fact]
    public async Task SubmitRejectsBannedContentBeforeLookingUpMember()
    {
        var (service, repository, bannedWords) = Create();
        bannedWords.Returns("FindBannedWordsAsync", new[] { "blocked" });

        var result = await service.SubmitAsync(
            new FeedbackSubmitRequest(null, 5, "blocked content"), "member-1");

        Assert.False(result.IsSuccess);
        Assert.Equal("CONTENT_BANNED_WORD", result.ErrorCode);
        Assert.Equal(0, repository.Count("GetUserAsync"));
        Assert.Equal(0, repository.Count("SaveAsync"));
    }

    [Fact]
    public async Task SubmitPackageFeedbackRequiresPackageUsage()
    {
        var package = new Package
        {
            Id = 7,
            Components = [new PackageComponent { ComponentType = ComponentType.GYM }]
        };
        var (service, repository, bannedWords) = Create();
        repository.Returns("GetReviewablePackageAsync", package)
            .Returns("GetPackageReviewStatusAsync", null)
            .Returns("HasUsedPackageAsync", false);

        var result = await service.SubmitAsync(
            new FeedbackSubmitRequest(null, 5, "Good", package.Id), "member-1");

        Assert.False(result.IsSuccess);
        Assert.Equal("PACKAGE_USE_REQUIRED", result.ErrorCode);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, bannedWords.Count("FindBannedWordsAsync"));
        Assert.Equal(0, repository.Count("TryAddPackageReviewAsync"));
    }

    [Fact]
    public async Task UpdateRejectsAnotherMembersFeedbackWithoutScreeningOrSaving()
    {
        var (service, repository, bannedWords) = Create();
        repository.Returns("GetAsync", Review("owner"));

        var result = await service.UpdateAsync(4, new FeedbackUpdateRequest(3, "Edited"), "someone-else");

        Assert.False(result.IsSuccess);
        Assert.Equal("FEEDBACK_NOT_FOUND", result.ErrorCode);
        Assert.Equal(404, result.StatusCode);
        Assert.Equal(0, bannedWords.Count("FindBannedWordsAsync"));
        Assert.Equal(0, repository.Count("SaveAsync"));
    }

    [Fact]
    public async Task ReplyTrimsTextAndWritesAuditWithPreviousValue()
    {
        var review = Review("member-1", "Nice", 5);
        review.ManagerReply = "Previous";
        var (service, repository, bannedWords) = Create();
        repository.Returns("GetAsync", review);
        bannedWords.Returns("FindBannedWordsAsync", Array.Empty<string>());
        AuditLog? savedAudit = null;
        repository.On("SaveAsync", args =>
        {
            savedAudit = args[1] as AuditLog;
            return Task.CompletedTask;
        });

        var result = await service.ReplyAsync(4, new FeedbackReplyRequest("  Thank you  "), "manager", "192.0.2.1");

        Assert.True(result.IsSuccess);
        Assert.Equal("Thank you", review.ManagerReply);
        Assert.Equal("manager", review.ReviewedByUserId);
        Assert.NotNull(review.ReviewedAt);
        Assert.NotNull(savedAudit);
        Assert.Equal("Previous", savedAudit.OldValue);
        Assert.Equal("Thank you", savedAudit.NewValue);
        Assert.Equal("manager", savedAudit.ActorUserId);
        Assert.Equal("192.0.2.1", savedAudit.IpAddress);
        Assert.Equal(AuditActionType.Update, savedAudit.ActionType);
    }

    [Fact]
    public async Task DeleteRemovesOwnedFeedback()
    {
        var review = Review("member-1");
        var (service, repository, _) = Create();
        repository.Returns("GetAsync", review);

        var result = await service.DeleteAsync(4, "member-1");

        Assert.True(result.IsSuccess);
        Assert.True(result.Data);
        Assert.Equal(1, repository.Count("DeleteAsync"));
    }

    private static (FeedbackService Service, Stub<IFeedbackRepository> Repository, Stub<IBannedWordService> BannedWords) Create()
    {
        var (repository, _) = Stub<IFeedbackRepository>.Create();
        var (bannedWords, bannedStub) = Stub<IBannedWordService>.Create();
        return (new FeedbackService(repository, bannedWords), (Stub<IFeedbackRepository>)(object)repository, bannedStub);
    }

    private static TrainerReview Review(string memberId, string? comment = null, int rating = 5)
    {
        var member = User(memberId);
        return new TrainerReview
        {
            Id = 4,
            TrainerUserId = memberId,
            TrainerUser = member,
            MemberUserId = memberId,
            MemberUser = member,
            Rating = rating,
            Comment = comment,
            ReviewStatus = TrainerReviewStatus.Approved,
            IsVisible = true
        };
    }

    private static ApplicationUser User(string userId) => new()
    {
        UserId = userId,
        FullName = $"Member {userId}"
    };
}
