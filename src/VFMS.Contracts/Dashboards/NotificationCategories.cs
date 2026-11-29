namespace VFMS.Contracts.Dashboards;

/// <summary>UC 6.1 filter: Bookings, Billing or System Alerts. A notification type outside the first two is a system alert.</summary>
public static class NotificationCategories
{
    public const string Bookings = nameof(Bookings);
    public const string Billing = nameof(Billing);
    public const string System = nameof(System);

    public static readonly string[] All = [Bookings, Billing, System];

    public static readonly string[] BookingTypes =
    [
        "YogaBookingConfirmed", "YogaSessionChanged", "YogaSessionCancelled", "YogaClassRequest", "PTSessionReminder",
        "PersonalTraining", "Locker", "CompetitionResult"
    ];

    public static readonly string[] BillingTypes = ["PaymentConfirmed", "Payment", "MembershipExpiry", "VoucherExpiry", "FreezeApproval"];

    public static string Label(string category) => category switch
    {
        Bookings => "Đặt lịch",
        Billing => "Thanh toán",
        System => "Hệ thống",
        _ => category
    };
}
