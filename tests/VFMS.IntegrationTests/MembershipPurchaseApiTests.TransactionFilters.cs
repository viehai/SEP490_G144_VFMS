using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Contracts.Common;
using VFMS.Contracts.Memberships;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    [Fact]
    public async Task TransactionFiltersApplyBeforeCountAndPagingAndKeepComboCategories()
    {
        using var buyer = Client("buyer", "Customer");
        using var other = Client("member", "Member");
        await CreateAsync(buyer, Purchase([new(_basic)]));
        var combo = await CreateAsync(buyer, Purchase([new(_combo)]));
        await CreateAsync(other, Purchase([new(_combo)]));
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            // Historical categories must survive later catalog changes.
            await db.PackageComponents.Where(c => c.PackageId == _combo)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ComponentType, VFMS.Domain.Enums.ComponentType.PT));
        }
        var page = await ListTransactionsAsync(buyer, "?category=yoga&pageSize=1");
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(combo.OrderNumber, Assert.Single(page.Items).OrderNumber);
        Assert.Equal(2, (await ListTransactionsAsync(buyer, "?category=membership")).TotalCount);
        Assert.Empty((await ListTransactionsAsync(buyer, "?category=pt")).Items);
        var json = await buyer.GetFromJsonAsync<System.Text.Json.JsonElement>(TransactionsRoute + "?category=yoga");
        Assert.Equal(3, json.GetProperty("items")[0].GetProperty("categories").GetInt32());
    }

    [Fact]
    public async Task TransactionLockerFilterIncludesOrdersWithoutPackageItems()
    {
        var (lockerId, policyId) = await PrepareLocker();
        using var member = Client("member", "Member");
        var locker = await CreateOnlineLockerCheckout(member, new { lockerId, policyId });
        var page = await ListTransactionsAsync(member, "?category=locker");
        Assert.Equal(locker.GetProperty("orderNumber").GetString(), Assert.Single(page.Items).OrderNumber);
        Assert.Equal(TransactionCategory.Locker, Assert.Single(page.Items).Categories);
        Assert.Empty((await ListTransactionsAsync(member, "?category=membership")).Items);
    }

    [Fact]
    public async Task TransactionDateFilterIncludesWholeVietnamDaysAndExcludesTheNextMidnight()
    {
        using var buyer = Client("buyer", "Customer");
        var dates = new[] { new DateTime(2026, 12, 3, 16, 59, 59), new DateTime(2026, 12, 3, 17, 0, 0),
            new DateTime(2026, 12, 4, 16, 59, 59), new DateTime(2026, 12, 4, 17, 0, 0) };
        foreach (var date in dates)
        {
            var order = await CreateAsync(buyer, Purchase([new(_basic)]));
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            await db.Orders.Where(o => o.OrderNumber == order.OrderNumber)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.CreatedAt, date));
        }
        var page = await ListTransactionsAsync(buyer, "?from=2026-12-04&to=2026-12-04&pageSize=1");
        Assert.Equal(2, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(dates[2], Assert.Single(page.Items).CreatedAt.UtcDateTime);
    }

    [Theory]
    [InlineData("?category=invalid")]
    [InlineData("?from=2026-12-05&to=2026-12-04")]
    public async Task TransactionInvalidFiltersReturnBadRequest(string query)
    {
        using var buyer = Client("buyer", "Customer");
        using var response = await buyer.GetAsync(TransactionsRoute + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
