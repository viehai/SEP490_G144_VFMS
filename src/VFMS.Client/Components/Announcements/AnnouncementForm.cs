using VFMS.Contracts.Announcements;

namespace VFMS.Client.Components.Announcements;

/// <summary>Editable state of the announcement form. The expiry is a gym-time date; the request carries the end of that day in UTC.</summary>
public sealed class AnnouncementForm
{
    private static readonly TimeSpan GymOffset = TimeSpan.FromHours(7);

    public string? Title { get; set; }
    public string? Content { get; set; }
    public AnnouncementCategoryDto Category { get; set; } = AnnouncementCategoryDto.News;
    public AnnouncementAudienceDto Audience { get; set; } = AnnouncementAudienceDto.Everyone;
    public DateTime ExpiryDate { get; set; }
    public string? ImageUrl { get; set; }
    public bool SchedulePublication { get; set; }
    public DateTime PublishAtLocal { get; set; } = DateTime.UtcNow.Add(GymOffset).AddHours(1);
    public bool CanSchedule { get; set; } = true;
    private DateTime? OriginalPublicationLocal { get; set; }
    public DateTime MaxExpiryDate
    {
        get
        {
            var limit = (SchedulePublication ? PublishAtLocal : OriginalPublicationLocal ?? DateTime.UtcNow.Add(GymOffset))
                .AddDays(AnnouncementText.MaxLifetimeDays);
            // The request expires at 23:59, so the final partial day is not selectable.
            return limit.TimeOfDay < new TimeSpan(23, 59, 0) ? limit.Date.AddDays(-1) : limit.Date;
        }
    }

    public static AnnouncementForm From(AnnouncementResponse row) => new()
    {
        Title = row.Title,
        Content = row.Content,
        Category = Enum.Parse<AnnouncementCategoryDto>(row.Category),
        Audience = Enum.Parse<AnnouncementAudienceDto>(row.TargetAudience),
        ExpiryDate = (row.ExpiresAt ?? DateTime.UtcNow).Add(GymOffset).Date,
        ImageUrl = row.ImageUrl,
        SchedulePublication = row.Status == "Scheduled",
        PublishAtLocal = row.PublishedAt.Add(GymOffset),
        OriginalPublicationLocal = row.Status == "Published" ? row.PublishedAt.Add(GymOffset) : null,
        CanSchedule = row.Status == "Scheduled"
    };

    /// <summary>MSG-02 / MSG-06: the message to show under each field, keyed by field name. Empty when the form can be sent.</summary>
    public Dictionary<string, string> Validate()
    {
        var errors = new Dictionary<string, string>();
        Check(errors, nameof(Title), "Tiêu đề", Title, 256);
        Check(errors, nameof(Content), "Nội dung", Content, 8000);
        if (ImageUrl is { Length: > 512 }) errors[nameof(ImageUrl)] = "Vượt quá độ dài tối đa 512 ký tự.";
        return errors;
    }

    private static void Check(Dictionary<string, string> errors, string key, string label, string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) errors[key] = $"Vui lòng nhập {label.ToLowerInvariant()}.";
        else if (value.Length > max) errors[key] = $"Vượt quá độ dài tối đa {max} ký tự.";
    }

    public AnnouncementRequest ToRequest() => new(
        Title, Content, Category, Audience,
        DateTime.SpecifyKind(ExpiryDate.Date.AddHours(23).AddMinutes(59) - GymOffset, DateTimeKind.Utc), ImageUrl,
        SchedulePublication ? DateTime.SpecifyKind(PublishAtLocal - GymOffset, DateTimeKind.Utc) : null);
}
