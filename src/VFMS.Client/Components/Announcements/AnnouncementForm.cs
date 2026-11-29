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
    public bool Pinned { get; set; }
    public string? ImageUrl { get; set; }

    public static AnnouncementForm From(AnnouncementResponse row) => new()
    {
        Title = row.Title,
        Content = row.Content,
        Category = Enum.Parse<AnnouncementCategoryDto>(row.Category),
        Audience = Enum.Parse<AnnouncementAudienceDto>(row.TargetAudience),
        ExpiryDate = (row.ExpiresAt ?? DateTime.UtcNow).Add(GymOffset).Date,
        Pinned = row.IsPinned,
        ImageUrl = row.ImageUrl
    };

    public AnnouncementRequest ToRequest() => new(
        Title, Content, Category, Audience,
        DateTime.SpecifyKind(ExpiryDate.Date.AddHours(23).AddMinutes(59) - GymOffset, DateTimeKind.Utc), Pinned, ImageUrl);
}
