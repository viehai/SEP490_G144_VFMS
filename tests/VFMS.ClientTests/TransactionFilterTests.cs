using System.Net;
using VFMS.Client.Pages.Customer;
using VFMS.Contracts.Common;
using VFMS.Contracts.Memberships;
using Xunit;

namespace VFMS.ClientTests;

public sealed partial class MembershipPlanApiClientTests
{
    [Fact]
    public async Task TransactionClientSendsCategoryAndDatesWithPagination()
    {
        using var api = CreateClient(request =>
        {
            Assert.Equal("/api/membership-transactions?page=2&pageSize=10&category=yoga&from=2026-09-04&to=2026-12-04", request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json(new PagedResponse<MembershipTransactionSummaryResponse>(2, 10, 0, [])));
        }, role: "Customer");
        await api.ListTransactionsAsync(2, filter: new("yoga", new(2026, 9, 4), new(2026, 12, 4)));
    }

    [Theory]
    [InlineData(TransactionCategory.PT, "PT", "Mua gói PT")]
    [InlineData(TransactionCategory.Yoga, "Yoga", "Mua gói Yoga")]
    [InlineData(TransactionCategory.Membership | TransactionCategory.Yoga, "Yoga", "Mua gói kết hợp")]
    public async Task TransactionHistoryShowsServiceBadgesAndAccuratePurchaseDescription(TransactionCategory categories, string badge, string description)
    {
        var row = Transaction() with { Categories = categories };
        var html = WebUtility.HtmlDecode(await RenderTransactionPageAsync<MyTransactions>(
            new PagedResponse<MembershipTransactionSummaryResponse>(1, 10, 1, [row])));
        Assert.Matches(">\\s*" + badge + "\\s*</span>", html);
        Assert.Contains(description, html);
        if (categories.HasFlag(TransactionCategory.Membership)) Assert.Matches(">\\s*Membership\\s*</span>", html);
    }

    [Fact]
    public async Task EmptyTransactionHistoryStillOffersCategoryAndDateFilters()
    {
        var html = WebUtility.HtmlDecode(await RenderTransactionPageAsync<MyTransactions>(
            new PagedResponse<MembershipTransactionSummaryResponse>(1, 10, 0, [])));
        Assert.Contains("Loại giao dịch", html);
        Assert.Contains("3 tháng gần nhất", html);
        Assert.Contains("6 tháng gần nhất", html);
        Assert.Contains("Chọn thời gian", html);
        Assert.Contains("Xóa bộ lọc", html);
    }
}
