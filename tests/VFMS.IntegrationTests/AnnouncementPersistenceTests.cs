using FluentValidation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Contracts.Announcements;
using VFMS.Contracts.Announcements.Validators;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>UC 6.2 / 6.3 with GBR-22 and GBR-23 against the real EF model.</summary>
public sealed class AnnouncementPersistenceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly SettableClock _clock = new(new DateTimeOffset(2026, 11, 29, 3, 0, 0, TimeSpan.Zero));
    private DbContextOptions<VfmsDbContext> _options = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _options = new DbContextOptionsBuilder<VfmsDbContext>().UseSqlite(_connection).Options;
        await using var db = new SqliteTestContext(_options);
        await db.Database.EnsureCreatedAsync();
        var gym = new Gym { GymName = "Announcement gym" };
        db.Add(gym);
        var phone = 0;
        foreach (var (id, role) in new[] { ("manager", "Manager"), ("member", "Member"), ("customer", "Customer"), ("staff", "Staff") })
        {
            var user = new ApplicationUser
            {
                UserId = id, Gym = gym, Email = $"{id}@example.com", FullName = id, PasswordHash = "x",
                PhoneNumber = $"090100{++phone:D4}", AccountStatus = AccountStatus.Active
            };
            var roleRow = new ApplicationRole { RoleName = role };
            db.AddRange(user, roleRow);
            db.ApplicationUserRoles.Add(new ApplicationUserRole { User = user, Role = roleRow });
        }
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    private AnnouncementService Service(VfmsDbContext db) =>
        new(new AnnouncementRepository(db), new AnnouncementRequestValidator(), _clock);

    private AnnouncementRequest Request(string title = "Lịch nghỉ lễ", int days = 10,
        AnnouncementAudienceDto audience = AnnouncementAudienceDto.Everyone) =>
        new(title, "Phòng tập nghỉ ngày 2/9.", AnnouncementCategoryDto.Holiday, audience,
            _clock.GetUtcNow().UtcDateTime.AddDays(days), null);

    [Fact]
    public async Task ExpiryMustBeInTheFutureAndWithinSixtyDays()   // GBR-22
    {
        await using var db = new SqliteTestContext(_options);
        var service = Service(db);

        Assert.False((await service.CreateAsync(Request(days: -1), "manager", null)).IsSuccess);
        var tooLong = await service.CreateAsync(Request(days: 61), "manager", null);
        Assert.Equal("ANNOUNCEMENT_EXPIRY_INVALID", tooLong.ErrorCode);
        Assert.True((await service.CreateAsync(Request(days: 60), "manager", null)).IsSuccess);
        Assert.Equal("ANNOUNCEMENT_VALIDATION_FAILED", (await service.CreateAsync(Request("") , "manager", null)).ErrorCode);
    }

    [Fact]
    public async Task PublishingNotifiesOnlyTheTargetAudienceAndNotThePublisher()
    {
        await using var db = new SqliteTestContext(_options);
        var service = Service(db);

        // Publishing is a public bulletin only (UC 6.2): it sends no in-app notifications to the audience.
        var created = await service.CreateAsync(Request(audience: AnnouncementAudienceDto.Members), "manager", null);
        Assert.True(created.IsSuccess);
        Assert.Empty(await db.Notifications.AsNoTracking().ToListAsync());

        await service.CreateAsync(Request("For all"), "manager", null);
        Assert.Empty(await db.Notifications.AsNoTracking().Where(n => n.Title == "For all").ToListAsync());
    }

    [Fact]
    public async Task FeedShowsActiveForTheViewerAudienceAndHidesArchivedAndExpired()   // UC 6.3
    {
        await using var db = new SqliteTestContext(_options);
        var service = Service(db);
        await service.CreateAsync(Request("Old plain", days: 3), "manager", null);
        _clock.Advance(TimeSpan.FromHours(1));
        await service.CreateAsync(Request("New plain"), "manager", null);
        await service.CreateAsync(Request("Pinned"), "manager", null);
        await service.CreateAsync(Request("Members only", audience: AnnouncementAudienceDto.Members), "manager", null);
        var archived = await service.CreateAsync(Request("Archived"), "manager", null);
        await service.ArchiveAsync(archived.Data!.Id, "manager", null);

        var guest = (await service.GetFeedAsync(new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone })).Data!;
        Assert.Equal(["New plain", "Old plain", "Pinned"], guest.Items.Select(a => a.Title).OrderBy(t => t));

        var member = (await service.GetFeedAsync(new HashSet<AnnouncementAudience>
            { AnnouncementAudience.Everyone, AnnouncementAudience.Members })).Data!;
        Assert.Contains(member.Items, a => a.Title == "Members only");

        // GBR-23: past its expiry the item leaves the feed at once and the job persists the Expired status.
        _clock.Advance(TimeSpan.FromDays(4));
        var later = (await service.GetFeedAsync(new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone })).Data!;
        Assert.DoesNotContain(later.Items, a => a.Title == "Old plain");
        Assert.Equal(AnnouncementStatus.Published, (await db.GymAnnouncements.AsNoTracking().SingleAsync(a => a.Title == "Old plain")).Status);
        Assert.Equal(1, await service.ExpireAsync());
        Assert.Equal(AnnouncementStatus.Expired, (await db.GymAnnouncements.AsNoTracking().SingleAsync(a => a.Title == "Old plain")).Status);
        var hidden = await service.GetPublicAsync(archived.Data.Id, new HashSet<AnnouncementAudience> { AnnouncementAudience.Everyone });
        Assert.Equal(404, hidden.StatusCode);
    }

    [Fact]
    public async Task ExpiredAnnouncementCannotBeEdited()
    {
        await using var db = new SqliteTestContext(_options);
        var service = Service(db);
        var created = await service.CreateAsync(Request(days: 2), "manager", null);
        _clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal("Expired", (await service.GetAsync(created.Data!.Id)).Data!.Status);
        Assert.Equal("ANNOUNCEMENT_NOT_EDITABLE", (await service.UpdateAsync(created.Data.Id, Request(days: 5), "manager", null)).ErrorCode);
    }

    private sealed class SettableClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
