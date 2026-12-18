using System.Globalization;
using VFMS.Client.Services;
using VFMS.Contracts.Memberships;

namespace VFMS.Client.Components.Memberships;

public static class TransactionDisplay
{
    public static readonly TransactionCategory[] Categories = [TransactionCategory.Locker, TransactionCategory.Yoga, TransactionCategory.PT, TransactionCategory.Membership];

    public static string CategoryLabel(TransactionCategory category) => category switch
    {
        TransactionCategory.Locker => "Tủ",
        TransactionCategory.Yoga => "Yoga",
        TransactionCategory.PT => "PT",
        TransactionCategory.Membership => "Membership",
        _ => "Gói dịch vụ"
    };

    public static string PurchaseType(MembershipTransactionSummaryResponse transaction)
    {
        if (transaction.IsLocker) return "Thuê tủ đồ";
        var name = transaction.Categories switch
        {
            TransactionCategory.PT => "gói PT",
            TransactionCategory.Yoga => "gói Yoga",
            TransactionCategory.Membership or TransactionCategory.None => "gói hội viên",
            _ => "gói kết hợp"
        };
        return (transaction.IsRenewal ? "Gia hạn " : "Mua ") + name;
    }

    public static string PurchaseLabel(MembershipTransactionSummaryResponse transaction)
    {
        var type = PurchaseType(transaction);
        return transaction.IsLocker ? type : type + " · " + transaction.PurchaseSummary +
            (transaction.ItemCount > 1 ? $" (+{transaction.ItemCount - 1} gói khác)" : "");
    }

    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    public static string Money(decimal amount) => Vnd.Format(amount);

    public static string Date(DateTimeOffset timestamp) =>
        timestamp.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm", VietnameseCulture);

    public static string Method(string method) => method switch
    {
        "VietQR" => "VietQR / SePay",
        "Cash" => "Tiền mặt tại quầy",
        "BankTransfer" => "Chuyển khoản",
        "NoCharge" => "Không thu tiền",
        _ => string.IsNullOrWhiteSpace(method) ? "Chưa ghi nhận" : method
    };

    public static string Status(string status) => status switch
    {
        "Pending" => "Chờ thanh toán",
        "Paid" => "Đã thanh toán",
        "Failed" => "Thất bại",
        "Cancelled" => "Đã hủy",
        "Expired" => "Hết hạn",
        "Refunded" => "Đã hoàn tiền",
        "Issued" => "Đã phát hành",
        "Voided" => "Đã hủy",
        "Reserved" => "Đã giữ mã",
        "Confirmed" => "Đã sử dụng",
        "Released" => "Đã giải phóng",
        _ => status
    };
}
