using Microsoft.EntityFrameworkCore;
using VFMS.Application.Services;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>GBR-21: read notifications older than 90 days are archived; unread and recent ones stay.</summary>
public sealed class NotificationRetentionTests(SqlServerTestDatabase testDb) : IClassFixture<SqlServerTestDatabase>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 3, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await testDb.ResetAsync();
        await using var db = testDb.Context();
        var gym = new Gym { GymName = "Retention gym" };
        db.Add(new ApplicationUser
        {
            UserId = "u1",
            Gym = gym,
            Email = "u1@example.com",
            FullName = "U1",
            PasswordHash = "x",
            PhoneNumber = "0901000001",
            AccountStatus = AccountStatus.Active
        });
        foreach (var (title, ageDays, read) in new[] { ("old read", 91, true), ("old unread", 91, false), ("recent read", 89, true) })
            db.Notifications.Add(new Notification
            {
                RecipientUserId = "u1",
                NotificationType = "SystemAlert",
                Title = title,
                Message = "m",
                IsRead = read,
                NotifiedAt = Now.UtcDateTime.AddDays(-ageDays)
            });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task OnlyReadNotificationsOlderThanNinetyDaysAreArchived()
    {
        await using var db = testDb.Context();
        var service = new NotificationRetentionService(new NotificationRetentionRepository(db), new FixedClock());

        Assert.Equal(1, await service.ArchiveAsync());
        Assert.Equal(0, await service.ArchiveAsync());   // idempotent

        var archived = await db.Notifications.AsNoTracking().Where(n => n.ArchivedAt != null).Select(n => n.Title).ToListAsync();
        Assert.Equal(["old read"], archived);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
