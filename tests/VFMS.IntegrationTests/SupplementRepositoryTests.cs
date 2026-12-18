using Microsoft.EntityFrameworkCore;
using VFMS.Application.Interfaces;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Repositories;

namespace VFMS.IntegrationTests;

/// <summary>Product search against a real SQL Server database.</summary>
public sealed class SupplementRepositoryTests(SqlServerTestDatabase testDb) : IClassFixture<SqlServerTestDatabase>, IAsyncLifetime
{
    private static readonly SupplementProductStatus[] Store = [SupplementProductStatus.Active, SupplementProductStatus.OutOfStock];

    public async Task InitializeAsync()
    {
        await testDb.ResetAsync();
        await using var db = testDb.Context();
        db.SupplementProducts.AddRange(
            Product("Gold Standard 100% Whey", "Optimum Nutrition", "Whey Protein", 1_850_000m),
            Product("Impact Whey Protein", "Myprotein", "Whey Protein", 1_250_000m),
            Product("Creatine Monohydrate", "Optimum Nutrition", "Creatine", 650_000m),
            Product("R1 Protein", "Rule 1", "Whey Protein", 1_700_000m, SupplementProductStatus.OutOfStock),
            Product("Old test product", null, null, 10_000m, SupplementProductStatus.Inactive));
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static SupplementProduct Product(string name, string? brand, string? category, decimal price,
        SupplementProductStatus status = SupplementProductStatus.Active) => new()
    {
        ProductName = name, Brand = brand, CatalogCategory = category, UnitPrice = price,
        Description = name, ImageUrl = "https://example.com/p.png", ProductStatus = status,
    };

    private static SupplementProductQuery Query(string? search = null, string? brand = null, decimal? min = null, decimal? max = null,
        SupplementProductSort sort = SupplementProductSort.Name, bool availableFirst = false) =>
        new(Store, null, search, brand, min, max, sort, availableFirst, 1, 20);

    private async Task<IReadOnlyList<SupplementProduct>> Search(SupplementProductQuery query)
    {
        await using var db = testDb.Context();
        return (await new SupplementRepository(db).SearchProductsAsync(query)).Items;
    }

    [Fact]
    public async Task SearchMatchesBrandAsWellAsName()
    {
        var items = await Search(Query("Optimum"));

        Assert.Equal(2, items.Count);
        Assert.All(items, p => Assert.Equal("Optimum Nutrition", p.Brand));
    }

    [Fact]
    public async Task SearchStillMatchesNameAndCategory()
    {
        Assert.Single(await Search(Query("Impact")));
        Assert.Single(await Search(Query("Creatine")));
    }

    [Fact]
    public async Task BrandFilterIsExact()
    {
        Assert.Equal(2, (await Search(Query(brand: "Optimum Nutrition"))).Count);
        Assert.Empty(await Search(Query(brand: "Optimum")));
    }

    [Fact]
    public async Task PriceRangeIsInclusive()
    {
        var items = await Search(Query(min: 650_000m, max: 1_250_000m));

        Assert.Equal(["Creatine Monohydrate", "Impact Whey Protein"], items.Select(p => p.ProductName));
    }

    [Fact]
    public async Task SortsByPriceBothWays()
    {
        var cheapest = await Search(Query(sort: SupplementProductSort.PriceAscending));
        var dearest = await Search(Query(sort: SupplementProductSort.PriceDescending));

        Assert.Equal(650_000m, cheapest[0].UnitPrice);
        Assert.Equal(1_850_000m, dearest[0].UnitPrice);
        Assert.Equal(cheapest.Select(p => p.Id).Reverse(), dearest.Select(p => p.Id));
    }

    [Fact]
    public async Task StoreViewPutsOutOfStockLast()
    {
        var items = await Search(Query(sort: SupplementProductSort.PriceDescending, availableFirst: true));

        // R1 Protein (1.7M) is dearer than Impact Whey but out of stock, so it comes last.
        Assert.Equal("R1 Protein", items[^1].ProductName);
        Assert.Equal("Gold Standard 100% Whey", items[0].ProductName);
    }

    [Fact]
    public async Task BrandsAreDistinctSortedAndSkipBlank()
    {
        await using var db = testDb.Context();
        var brands = await new SupplementRepository(db).GetBrandsAsync(Store);

        Assert.Equal(["Myprotein", "Optimum Nutrition", "Rule 1"], brands);
    }

    [Fact]
    public async Task InactiveProductsNeverMatchTheStoreStatuses()
    {
        Assert.DoesNotContain(await Search(Query("Old test")), p => p.ProductStatus == SupplementProductStatus.Inactive);
    }

    // ── Stock ────────────────────────────────────────────────────

    private async Task<int> StockedProduct(string name, int? stock, SupplementProductStatus status = SupplementProductStatus.Active)
    {
        await using var db = testDb.Context();
        var product = Product(name, "Brand", "Whey Protein", 100_000m, status);
        product.StockQuantity = stock;
        db.SupplementProducts.Add(product);
        await db.SaveChangesAsync();
        return product.Id;
    }

    private async Task<SupplementProduct> Load(int id)
    {
        await using var db = testDb.Context();
        return await db.SupplementProducts.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    [Fact]
    public async Task ReserveTakesStockAndSwitchesToOutOfStockAtZero()
    {
        var id = await StockedProduct("Stock A", 3);
        await using (var db = testDb.Context())
            Assert.Empty(await new SupplementRepository(db).ReserveStockAsync([(id, 3)]));

        var product = await Load(id);
        Assert.Equal(0, product.StockQuantity);
        Assert.Equal(SupplementProductStatus.OutOfStock, product.ProductStatus);
    }

    [Fact]
    public async Task ReserveReportsShortagesAndSkipsUntrackedProducts()
    {
        var short1 = await StockedProduct("Stock B", 1);
        var untracked = await StockedProduct("Stock C", null);
        await using var db = testDb.Context();

        var shortages = await new SupplementRepository(db).ReserveStockAsync([(untracked, 50), (short1, 2)]);

        Assert.Equal([new StockShortage(short1, "Stock B", 1)], shortages);
        Assert.Equal(1, (await Load(short1)).StockQuantity);
    }

    [Fact]
    public async Task TheLastUnitCanOnlyBeTakenOnce()
    {
        var id = await StockedProduct("Stock D", 1);
        await using var first = testDb.Context();
        await using var second = testDb.Context();

        var a = await new SupplementRepository(first).ReserveStockAsync([(id, 1)]);
        var b = await new SupplementRepository(second).ReserveStockAsync([(id, 1)]);

        Assert.Empty(a);
        Assert.Single(b);
        Assert.Equal(0, (await Load(id)).StockQuantity);
    }

    [Fact]
    public async Task ReleasePutsStockBackAndReactivates()
    {
        var id = await StockedProduct("Stock E", 0, SupplementProductStatus.OutOfStock);
        await using (var db = testDb.Context())
            await new SupplementRepository(db).ReleaseStockAsync([(id, 2)]);

        var product = await Load(id);
        Assert.Equal(2, product.StockQuantity);
        Assert.Equal(SupplementProductStatus.Active, product.ProductStatus);
    }

    [Fact]
    public async Task AdjustAddsSetsAndStopsTrackingButKeepsInactive()
    {
        var id = await StockedProduct("Stock F", null, SupplementProductStatus.Inactive);
        await using var db = testDb.Context();
        var repo = new SupplementRepository(db);

        Assert.Equal((null, 4), await repo.AdjustStockAsync(id, SupplementStockAction.Add, 4));
        Assert.Equal((4, 0), await repo.AdjustStockAsync(id, SupplementStockAction.Set, 0));
        Assert.Equal(SupplementProductStatus.Inactive, (await Load(id)).ProductStatus);
        Assert.Equal((0, null), await repo.AdjustStockAsync(id, SupplementStockAction.StopTracking, 0));
    }

    [Fact]
    public async Task LowStockFilterKeepsTrackedProductsAtOrBelowTheThreshold()
    {
        await StockedProduct("Stock G", 5);
        await StockedProduct("Stock H", 6);
        var items = await Search(Query("Stock ") with { LowStockOnly = true, Statuses = Enum.GetValues<SupplementProductStatus>() });

        Assert.Equal(["Stock G"], items.Select(p => p.ProductName));
    }

    [Fact]
    public async Task TheDatabaseRefusesNegativeStock()
    {
        await using var db = testDb.Context();
        var product = Product("Stock I", null, null, 1m);
        product.StockQuantity = -1;
        db.SupplementProducts.Add(product);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
