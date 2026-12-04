namespace VFMS.Client.Components.Announcements;

/// <summary>Vietnamese labels and gym-time helpers shared by the announcement pages (UC 6.2, UC 6.3).</summary>
public static class AnnouncementText
{
    public const int MaxLifetimeDays = 60;
    private static readonly TimeSpan GymOffset = TimeSpan.FromHours(7);

    public static DateTime Today() => DateTime.UtcNow.Add(GymOffset).Date;

    public static string Date(DateTime? utc) => utc is { } value ? value.Add(GymOffset).ToString("dd/MM/yyyy") : "—";

    public static string Category(string name) => name switch
    {
        "News" => "Tin tức",
        "Holiday" => "Lịch nghỉ lễ",
        "Promotion" => "Khuyến mãi",
        "Event" => "Sự kiện",
        _ => name
    };

    public static string Audience(string name) => name switch
    {
        "Everyone" => "Tất cả mọi người",
        "Customers" => "Khách hàng",
        "Members" => "Hội viên",
        "Staff" => "Nhân viên",
        _ => name
    };

    public static string Status(string name) => name switch
    {
        "Published" => "Đang hiển thị",
        "Scheduled" => "Đã hẹn giờ",
        "Expired" => "Hết hạn",
        "Archived" => "Đã lưu trữ",
        _ => name
    };
}
