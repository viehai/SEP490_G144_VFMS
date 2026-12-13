using VFMS.Client.Components.Announcements;
using VFMS.Client.Components.Dashboards;
using VFMS.Contracts.Announcements;
using VFMS.Contracts.Dashboards;
using Xunit;

namespace VFMS.ClientTests;

public sealed class AnnouncementClientTests
{
    [Fact]
    public void TransferReviewNotificationOpensTheBuyersOriginalOrder()
    {
        var notice = new DashboardNotice("Đã xử lý", "m", DateTime.UtcNow, false, 1, "Order", 78)
        {
            TargetType = DashboardNoticeTargets.OrderReview
        };
        Assert.Equal("/my-transactions/78", NotificationLinks.For(notice, role => role == "Member"));
    }

    [Fact]
    public void ExpiryPickerNeverOffersAnEndOfDayBeyondSixtyDaysFromPublication()
    {
        var form = new AnnouncementForm { SchedulePublication = true, PublishAtLocal = new(2026, 12, 5, 10, 30, 0) };
        Assert.Equal(new DateTime(2027, 2, 2), form.MaxExpiryDate);
        var live = AnnouncementForm.From(new(1, "t", "c", "News", "Everyone", "Published",
            new DateTime(2026, 12, 1, 3, 30, 0, DateTimeKind.Utc), new DateTime(2026, 12, 20), null, null));
        Assert.Equal(new DateTime(2027, 1, 29), live.MaxExpiryDate);
    }

    // MSG-02 / MSG-06: each bad field gets its own message so the page can show it under that field.
    [Fact]
    public void ValidateReportsEmptyAndTooLongFieldsPerField()
    {
        var empty = new AnnouncementForm { Title = " ", Content = null }.Validate();
        Assert.Equal(["Content", "Title"], empty.Keys.Order());

        var tooLong = new AnnouncementForm { Title = new string('a', 257), Content = new string('b', 8001), ImageUrl = new string('c', 513) }.Validate();
        Assert.Equal(["Content", "ImageUrl", "Title"], tooLong.Keys.Order());

        Assert.Empty(new AnnouncementForm { Title = "t", Content = "c" }.Validate());
    }

    [Fact]
    public void ScheduledFormRoundTripsVietnamPublicationTimeAndCanSwitchToImmediate()
    {
        var publishAt = new DateTime(2026, 12, 5, 3, 30, 0, DateTimeKind.Utc);
        var form = AnnouncementForm.From(new(1, "t", "c", "News", "Everyone", "Scheduled",
            publishAt, publishAt.AddDays(10), null, null));
        Assert.True(form.CanSchedule);
        Assert.True(form.SchedulePublication);
        Assert.Equal(new DateTime(2026, 12, 5, 10, 30, 0), form.PublishAtLocal);
        Assert.Equal(publishAt, form.ToRequest().PublishAt);
        form.SchedulePublication = false;
        Assert.Null(form.ToRequest().PublishAt);
    }

    [Theory]
    [InlineData("PTSession")]
    [InlineData("PTFreeze")]
    [InlineData("PTPurchase")]
    public void PTNoticeOpensTheCorrectSideOfTheContractWithOnlyThePTRole(string entity)
    {
        var notice = new DashboardNotice("PT", "m", DateTime.UtcNow, false, 1, entity, 7)
        {
            ContractId = 42, TargetType = DashboardNoticeTargets.PTLearner
        };
        Assert.Equal("/my-pt-packages?contract=42", NotificationLinks.For(notice, role => role == "PT"));
        var teaching = notice with { TargetType = DashboardNoticeTargets.PTTrainer };
        Assert.Equal("/pt/assigned-members/42", NotificationLinks.For(teaching, role => role == "PT"));
    }

    [Fact]
    public void UnappliedPtTransferOpensItsOrderInsteadOfAnExpiredContract()
    {
        var notice = new DashboardNotice("PT", "m", DateTime.UtcNow, false, 1, "PTPurchase", 7)
        {
            PTOrderNumber = "PT-0123", TargetType = DashboardNoticeTargets.PTCheckout
        };
        Assert.Equal("/pt-checkout/PT-0123", NotificationLinks.For(notice, role => role == "PT"));
        Assert.Equal("/pt-checkout/PT-0123", NotificationLinks.For(notice, role => role == "Member"));
    }

    [Fact]
    public void YogaInstructorCanOpenBothTeachingNoticesAndExistingLearnerBookings()
    {
        var notice = new DashboardNotice("Yoga", "m", DateTime.UtcNow, false, 1, "YogaClassSchedule", 7);
        Assert.Equal("/pt/yoga", NotificationLinks.For(notice, r => r == "YogaInstructor"));
        Assert.Equal("/yoga/my-bookings", NotificationLinks.For(notice with
            { TargetType = DashboardNoticeTargets.YogaLearner }, r => r == "YogaInstructor"));
        Assert.Equal("/yoga/my-bookings", NotificationLinks.For(notice, r => r == "PT"));
    }

    [Fact]
    public void TrainerAccessNoticeOpensTheAccountProfile()
    {
        var notice = new DashboardNotice("Trainer Access", "m", DateTime.UtcNow, false, 1, "TrainerGymAccess", 7);
        Assert.Equal("/profile", NotificationLinks.For(notice, role => role == "PT"));
        Assert.Equal("/profile", NotificationLinks.For(notice, role => role == "YogaInstructor"));
    }

    [Fact]
    public void ManagerOpensTheAttendanceDisputesFromAPtSessionNotification()
    {
        var notice = new DashboardNotice("Tranh chấp điểm danh PT", "m", DateTime.UtcNow, false, 1, "PTSession", 7);
        Assert.Equal("/manager/pt-attendance-disputes", NotificationLinks.For(notice, role => role == "Manager"));
    }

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
        var row = new AnnouncementResponse(1, "t", "c", "Holiday", "Members", "Published",
            new DateTime(2026, 11, 29, 3, 0, 0), new DateTime(2026, 12, 13, 16, 59, 0), null, null);

        var form = AnnouncementForm.From(row);

        Assert.Equal(new DateTime(2026, 12, 13), form.ExpiryDate);
        Assert.Equal((AnnouncementCategoryDto.Holiday, AnnouncementAudienceDto.Members), (form.Category, form.Audience));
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
