using System.Text.Json.Serialization;

namespace VFMS.Contracts.Announcements;

[JsonConverter(typeof(JsonStringEnumConverter<AnnouncementCategoryDto>))]
public enum AnnouncementCategoryDto { News, Holiday, Promotion, Event }

[JsonConverter(typeof(JsonStringEnumConverter<AnnouncementAudienceDto>))]
public enum AnnouncementAudienceDto { Everyone, Customers, Members, Staff }

/// <summary>Create/edit body (UC 6.2). Content is plain text; ExpiresAt is a UTC timestamp at most 60 days after publication (GBR-22).</summary>
public sealed record AnnouncementRequest(
    string? Title, string? Content, AnnouncementCategoryDto? Category, AnnouncementAudienceDto? TargetAudience,
    DateTime? ExpiresAt, bool? IsPinned, string? ImageUrl);

public sealed record AnnouncementResponse(
    int Id, string Title, string Content, string Category, string TargetAudience, string Status, bool IsPinned,
    DateTime PublishedAt, DateTime? ExpiresAt, string? ImageUrl, string? CreatedByName);

/// <summary>Public feed (UC 6.3): up to 3 pinned items first, then the other bulletins, newest first.</summary>
public sealed record AnnouncementFeedResponse(
    IReadOnlyList<AnnouncementResponse> Pinned, IReadOnlyList<AnnouncementResponse> Items);
