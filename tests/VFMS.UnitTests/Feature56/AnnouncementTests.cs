using VFMS.Application.Interfaces;
using VFMS.Application.Services;
using VFMS.Contracts.Announcements;
using VFMS.Contracts.Announcements.Validators;
using VFMS.Contracts.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.UnitTests.Feature34;

namespace VFMS.UnitTests.Feature56;

internal static class AnnouncementKit
{
    // 2026-12-10 10:00 Vietnam time
    public static readonly DateTime Now = new(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc);

    public static (AnnouncementService S, Stub<IAnnouncementRepository> R) Build(int? gymId = 1)
    {
        var (repo, r) = Stub<IAnnouncementRepository>.Create();
        r.Returns("GetGymIdAsync", gymId);
        r.On("ExecuteInSerializableTransactionAsync", a => ((Func<Task>)a[0]!)());
        r.On("ExecuteInTransactionAsync", a => ((Func<Task>)a[0]!)());
        r.On("GetAsync", _ => r.Added.OfType<GymAnnouncement>().FirstOrDefault());
        return (new AnnouncementService(repo, new AnnouncementRequestValidator(), new FixedClock(new DateTimeOffset(Now))), r);
    }

    public static AnnouncementRequest Rq(string? title = "Holiday hours", string? content = "The gym closes at 18:00.",
        AnnouncementCategoryDto? category = AnnouncementCategoryDto.News, AnnouncementAudienceDto? audience = AnnouncementAudienceDto.Everyone,
        DateTime? expires = null, string? image = null, DateTime? publishAt = null) =>
        new(title, content, category, audience, expires ?? Now.AddDays(14), image, publishAt);

    public static GymAnnouncement Row(int id, AnnouncementStatus status, DateTime publishedAt, DateTime? expires, AnnouncementAudience audience = AnnouncementAudience.Everyone) =>
        new() { Id = id, Title = $"Post {id}", Content = "Body", Status = status, PublishedAt = publishedAt, ExpiresAt = expires, TargetAudience = audience, IsActive = status == AnnouncementStatus.Published };
}

/// <summary>UC-42 Manage Gym Announcements, create (GBR-22 audience and 60-day expiry).</summary>
public sealed class CreateAnnouncementTests
{

    private static void Fail(Result<AnnouncementResponse> x, string code) { Assert.False(x.IsSuccess); Assert.Equal(code, x.ErrorCode); }

    [Fact]
    public async Task UTCID01()
    {
        var (s, r) = AnnouncementKit.Build(); var x = await s.CreateAsync(AnnouncementKit.Rq(), "m1", null);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Equal(201, x.StatusCode);
        var row = Assert.Single(r.Added.OfType<GymAnnouncement>());
        Assert.Equal(AnnouncementStatus.Published, row.Status); Assert.Equal(AnnouncementKit.Now, row.PublishedAt); Assert.Equal(1, row.GymId);
        Assert.Equal("Published", x.Data!.Status); Assert.Equal(AnnouncementAudience.Everyone, row.TargetAudience);
    }

    [Fact]
    public async Task UTCID02()
    {
        var (s, r) = AnnouncementKit.Build(); var at = AnnouncementKit.Now.AddDays(2);
        var x = await s.CreateAsync(AnnouncementKit.Rq(publishAt: at, expires: at.AddDays(10)), "m1", null);
        Assert.True(x.IsSuccess, x.ErrorMessage);
        Assert.Equal(at, Assert.Single(r.Added.OfType<GymAnnouncement>()).PublishedAt); Assert.Equal("Scheduled", x.Data!.Status);
    }

    [Fact] public async Task UTCID03() { var (s, r) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(title: " "), "m1", null), "ANNOUNCEMENT_VALIDATION_FAILED"); Assert.Empty(r.Added); }
    [Fact] public async Task UTCID04() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(content: ""), "m1", null), "ANNOUNCEMENT_VALIDATION_FAILED"); }
    [Fact] public async Task UTCID05() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(title: new string('a', 257)), "m1", null), "ANNOUNCEMENT_VALIDATION_FAILED"); }
    [Fact] public async Task UTCID06() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(image: "http://example.com/a.png"), "m1", null), "ANNOUNCEMENT_VALIDATION_FAILED"); }
    [Fact] public async Task UTCID07() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(expires: AnnouncementKit.Now.AddDays(-1)), "m1", null), "ANNOUNCEMENT_EXPIRY_INVALID"); }
    [Fact] public async Task UTCID08() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(expires: AnnouncementKit.Now.AddDays(61)), "m1", null), "ANNOUNCEMENT_EXPIRY_INVALID"); }

    [Fact]
    public async Task UTCID09()
    {
        var (s, r) = AnnouncementKit.Build(); var x = await s.CreateAsync(AnnouncementKit.Rq(expires: AnnouncementKit.Now.AddDays(60)), "m1", null);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Single(r.Added.OfType<GymAnnouncement>());
    }

    [Fact] public async Task UTCID10() { var (s, _) = AnnouncementKit.Build(); Fail(await s.CreateAsync(AnnouncementKit.Rq(publishAt: AnnouncementKit.Now.AddMinutes(-1)), "m1", null), "ANNOUNCEMENT_PUBLISH_INVALID"); }

    [Fact]
    public async Task UTCID11()
    {
        var (s, r) = AnnouncementKit.Build(gymId: null);
        var x = await s.CreateAsync(AnnouncementKit.Rq(), "m1", null);
        Assert.Equal(409, x.StatusCode); Assert.Equal("ANNOUNCEMENT_GYM_NOT_FOUND", x.ErrorCode); Assert.Empty(r.Added);
    }
    [Fact]
    public async Task UTCID12()
    {
        var (s, r) = AnnouncementKit.Build(); var at = AnnouncementKit.Now.AddDays(2);
        var x = await s.CreateAsync(AnnouncementKit.Rq(publishAt: at, expires: AnnouncementKit.Now.AddDays(61)), "m1", null);
        Assert.True(x.IsSuccess, x.ErrorMessage); Assert.Single(r.Added.OfType<GymAnnouncement>());
    }

    [Fact]
    public async Task UTCID13()
    {
        var (s, r) = AnnouncementKit.Build();
        Fail(await s.CreateAsync(AnnouncementKit.Rq(publishAt: AnnouncementKit.Now.AddDays(5), expires: AnnouncementKit.Now.AddDays(3)), "m1", null), "ANNOUNCEMENT_EXPIRY_INVALID");
        Assert.Empty(r.Added);
    }
}

/// <summary>UC-41 View Gym Announcements: the feed and a single article follow the viewer's audience, status and expiry (GBR-20, GBR-21, GBR-23).</summary>
public sealed class AnnouncementFeedTests
{
    private static readonly IReadOnlySet<AnnouncementAudience> Guest = new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone };
    private static readonly IReadOnlySet<AnnouncementAudience> Member = new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone, AnnouncementAudience.Members };

    [Fact]
    public async Task UTCID01()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("ListActiveAsync", new[] { AnnouncementKit.Row(1, AnnouncementStatus.Published, AnnouncementKit.Now.AddDays(-1), AnnouncementKit.Now.AddDays(5)) });
        var x = await s.GetFeedAsync(Guest);
        Assert.True(x.IsSuccess); Assert.Equal("Post 1", Assert.Single(x.Data!.Items).Title);
    }

    [Fact] public async Task UTCID02() { var (s, _) = AnnouncementKit.Build(); var x = await s.GetFeedAsync(Guest); Assert.True(x.IsSuccess); Assert.Empty(x.Data!.Items); }

    [Fact]
    public async Task UTCID03()
    {
        var (s, r) = AnnouncementKit.Build();
        await s.GetFeedAsync(Member);
        var call = Assert.Single(r.Calls, c => c.Name == "ListActiveAsync");
        Assert.Equal(AnnouncementKit.Now, call.Args[0]); Assert.Contains(AnnouncementAudience.Members, (IEnumerable<AnnouncementAudience>)call.Args[1]!);
    }

    [Fact]
    public async Task UTCID04()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("GetAsync", AnnouncementKit.Row(7, AnnouncementStatus.Published, AnnouncementKit.Now.AddDays(-1), AnnouncementKit.Now.AddDays(5)));
        var x = await s.GetPublicAsync(7, Guest); Assert.True(x.IsSuccess); Assert.Equal(7, x.Data!.Id);
    }

    [Fact] public async Task UTCID05() { var (s, _) = AnnouncementKit.Build(); Assert.Equal(404, (await s.GetPublicAsync(99, Guest)).StatusCode); }

    [Fact]
    public async Task UTCID06()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("GetAsync", AnnouncementKit.Row(7, AnnouncementStatus.Published, AnnouncementKit.Now.AddDays(-9), AnnouncementKit.Now.AddSeconds(-1)));
        Assert.Equal(404, (await s.GetPublicAsync(7, Guest)).StatusCode);
    }

    [Fact]
    public async Task UTCID07()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("GetAsync", AnnouncementKit.Row(7, AnnouncementStatus.Published, AnnouncementKit.Now.AddHours(2), AnnouncementKit.Now.AddDays(5)));
        Assert.Equal(404, (await s.GetPublicAsync(7, Guest)).StatusCode);
    }

    [Fact]
    public async Task UTCID08()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("GetAsync", AnnouncementKit.Row(7, AnnouncementStatus.Archived, AnnouncementKit.Now.AddDays(-1), AnnouncementKit.Now.AddDays(5)));
        Assert.Equal(404, (await s.GetPublicAsync(7, Guest)).StatusCode);
    }

    [Fact]
    public async Task UTCID09()
    {
        var (s, r) = AnnouncementKit.Build();
        r.Returns("GetAsync", AnnouncementKit.Row(7, AnnouncementStatus.Published, AnnouncementKit.Now.AddDays(-1), AnnouncementKit.Now.AddDays(5), AnnouncementAudience.Members));
        Assert.Equal(404, (await s.GetPublicAsync(7, Guest)).StatusCode); Assert.True((await s.GetPublicAsync(7, Member)).IsSuccess);
    }
}
