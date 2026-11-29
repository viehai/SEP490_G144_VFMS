using VFMS.Client.Components.Announcements;
using VFMS.Client.Components.Dashboards;
using VFMS.Contracts.Announcements;
using VFMS.Contracts.Dashboards;
using Xunit;

namespace VFMS.ClientTests;

public sealed class AnnouncementClientTests
{
    [Fact]
    public void FormSendsTheEndOfTheChosenGymDayAsUtc()
    {
        var form = new AnnouncementForm { Title = "t", Content = "c", ExpiryDate = new DateTime(2026, 12, 13) };

        var expires = form.ToRequest().ExpiresAt!.Value;

        Assert.Equal(new DateTime(2026, 12, 13, 16, 59, 0, DateTimeKind.Utc), expires);   // 23:59 UTC+7
    }

    [Fact]
    public void EditingKeepsTheGymDateOfTheStoredExpiry()
    {
        var row = new AnnouncementResponse(1, "t", "c", "Holiday", "Members", "Published", true,
            new DateTime(2026, 11, 29, 3, 0, 0), new DateTime(2026, 12, 13, 16, 59, 0), null, null);

        var form = AnnouncementForm.From(row);

        Assert.Equal(new DateTime(2026, 12, 13), form.ExpiryDate);
        Assert.Equal((AnnouncementCategoryDto.Holiday, AnnouncementAudienceDto.Members, true), (form.Category, form.Audience, form.Pinned));
    }

    [Theory]
    [InlineData("Order", "/my-transactions")]
    [InlineData("GymAnnouncement", "/announcements")]
    public void NewNotificationTypesOpenTheirPage(string entityType, string expected)
    {
        var notice = new DashboardNotice("t", "m", DateTime.UtcNow, false, 1, entityType, 1);

        Assert.Equal(expected, NotificationLinks.For(notice, _ => false));
    }

    [Fact]
    public void EveryNotificationCategoryHasALabelAndTypesNeverOverlap()
    {
        Assert.All(NotificationCategories.All, c => Assert.NotEqual(c, NotificationCategories.Label(c)));
        Assert.Empty(NotificationCategories.BookingTypes.Intersect(NotificationCategories.BillingTypes));
    }
}
