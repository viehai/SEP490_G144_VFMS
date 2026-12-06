using Mapster;
using MapsterMapper;
using VFMS.Application.Interfaces;
using VFMS.Application.Mappings;
using VFMS.Application.Services;
using VFMS.Contracts.Supplements;
using VFMS.Contracts.Supplements.Validators;
using VFMS.Domain.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.UnitTests;

public sealed class SupplementTests
{
    private const string Customer = "customer-1", OtherCustomer = "customer-2", Staff = "staff-1", Manager = "manager-1";

    private static SupplementProductRequest Product(string name = "Whey Gold", string status = "Active", decimal price = 1_200_000m) =>
        new(name, "Protein powder", "https://cdn.example.com/whey.png", price, "Protein", status);

    private static PlaceSupplementOrderRequest Pickup(params SupplementOrderLineRequest[] lines) => new(lines, "GymPickup");

    private static PlaceSupplementOrderRequest Delivery(params SupplementOrderLineRequest[] lines) =>
        new(lines, "HomeDelivery", "Nguyen Van A", "1 Le Loi, Hanoi", "Call first");

    private static SupplementOrderLineRequest L(int productId, int quantity) => new(productId, quantity);

    // ── Validators ───────────────────────────────────────────────

    [Fact]
    public void ProductValidatorChecksRequiredFieldsImageAndPrice()
    {
        var v = new SupplementProductRequestValidator();
        Assert.True(v.Validate(Product()).IsValid);
        Assert.False(v.Validate(Product() with { Name = " " }).IsValid);
        Assert.False(v.Validate(Product() with { Description = "" }).IsValid);
        Assert.False(v.Validate(Product() with { ImageUrl = "" }).IsValid);
        Assert.False(v.Validate(Product() with { ImageUrl = "https://cdn.example.com/whey.gif" }).IsValid);
        Assert.False(v.Validate(Product() with { ImageUrl = "ftp://cdn.example.com/whey.png" }).IsValid);
        Assert.True(v.Validate(Product() with { ImageUrl = "https://cdn.example.com/a/whey.JPEG?v=2" }).IsValid);
        Assert.False(v.Validate(Product(price: 0)).IsValid);
        Assert.False(v.Validate(Product(status: "Deleted")).IsValid);
    }

    [Fact]
    public void OrderValidatorRequiresCartQuantityAndDeliveryInfo()
    {
        var v = new PlaceSupplementOrderRequestValidator();
        Assert.True(v.Validate(Pickup(L(1, 1))).IsValid);
        Assert.False(v.Validate(Pickup()).IsValid);
        Assert.False(v.Validate(Pickup(L(1, 0))).IsValid);
        Assert.False(v.Validate(new PlaceSupplementOrderRequest([new(1, 1)], "Drone")).IsValid);
        Assert.False(v.Validate(new PlaceSupplementOrderRequest([new(1, 1)], "HomeDelivery", " ", "Addr")).IsValid);
        Assert.False(v.Validate(new PlaceSupplementOrderRequest([new(1, 1)], "HomeDelivery", "A", null)).IsValid);
        Assert.True(v.Validate(Delivery(L(1, 2))).IsValid);
    }

    [Fact]
    public void ListValidatorRejectsReversedDateRange()
    {
        var v = new SupplementOrderListRequestValidator();
        var result = v.Validate(new SupplementOrderListRequest(From: new DateOnly(2026, 5, 2), To: new DateOnly(2026, 5, 1)));
        Assert.Contains(result.Errors, e => e.PropertyName == "From");
        Assert.True(v.Validate(new SupplementOrderListRequest(From: new DateOnly(2026, 5, 1), To: new DateOnly(2026, 5, 1))).IsValid);
    }

    // ── Products (UC-77, UC-83) ──────────────────────────────────

    [Fact]
    public async Task BrandSizeAndFlavourAreSavedTrimmedAndAudited()
    {
        var repo = new Repo();
        var request = Product("Gold Standard 100% Whey") with
        {
            Brand = "  Optimum Nutrition ", Size = "5 lbs (2.27 kg)", Flavour = "Double Rich Chocolate", Category = "Whey Protein"
        };

        var created = await ProductService(repo).CreateAsync(request, Manager, null);

        Assert.Equal("Optimum Nutrition", created.Data!.Brand);
        Assert.Equal("5 lbs (2.27 kg)", created.Data.Size);
        Assert.Equal("Double Rich Chocolate", created.Data.Flavour);
        Assert.Contains("Brand=Optimum Nutrition", Assert.Single(repo.Audits).NewValue);
    }

    [Fact]
    public void BrandSizeAndFlavourHaveLengthLimits()
    {
        var v = new SupplementProductRequestValidator();
        Assert.True(v.Validate(Product() with { Brand = "Rule 1", Size = "300 g", Flavour = "Unflavoured" }).IsValid);
        Assert.False(v.Validate(Product() with { Brand = new string('b', 101) }).IsValid);
        Assert.False(v.Validate(Product() with { Size = new string('s', 51) }).IsValid);
        Assert.False(v.Validate(Product() with { Flavour = new string('f', 101) }).IsValid);
    }

    [Fact]
    public void ListFiltersCheckPriceRangeAndSort()
    {
        var v = new SupplementProductListRequestValidator();
        Assert.True(v.Validate(new SupplementProductListRequest(Brand: "Rule 1", MinPrice: 500_000, MaxPrice: 500_000, Sort: "price_desc")).IsValid);
        Assert.True(v.Validate(new SupplementProductListRequest(MinPrice: 1_000_000)).IsValid);
        Assert.False(v.Validate(new SupplementProductListRequest(MinPrice: 2_000_000, MaxPrice: 1_000_000)).IsValid);
        Assert.False(v.Validate(new SupplementProductListRequest(MinPrice: -1)).IsValid);
        Assert.False(v.Validate(new SupplementProductListRequest(Sort: "cheapest")).IsValid);
        Assert.False(v.Validate(new SupplementProductListRequest(Brand: new string('b', 101))).IsValid);
    }

    [Theory]
    [InlineData(null, SupplementProductSort.Name)]
    [InlineData("price_asc", SupplementProductSort.PriceAscending)]
    [InlineData(" PRICE_DESC ", SupplementProductSort.PriceDescending)]
    [InlineData("newest", SupplementProductSort.Newest)]
    public async Task ListPassesFiltersAndSortToTheRepository(string? sort, SupplementProductSort expected)
    {
        var repo = new Repo();
        var service = ProductService(repo);

        await service.GetStoreProductsAsync(new SupplementProductListRequest(Brand: "  Myprotein ", MinPrice: 1, MaxPrice: 2, Sort: sort));
        Assert.Equal(("Myprotein", 1m, 2m, expected, true),
            (repo.LastQuery!.Brand, repo.LastQuery.MinPrice, repo.LastQuery.MaxPrice, repo.LastQuery.Sort, repo.LastQuery.AvailableFirst));

        await service.GetAllProductsAsync(new SupplementProductListRequest());
        Assert.False(repo.LastQuery!.AvailableFirst);   // the manager sees statuses mixed, as stored
    }

    [Fact]
    public async Task StoreBrandsSkipInactiveProducts()
    {
        var repo = new Repo();
        var service = ProductService(repo);
        await service.CreateAsync(Product("A") with { Brand = "Rule 1" }, Manager, null);
        await service.CreateAsync(Product("B", "OutOfStock") with { Brand = "Dymatize", StockQuantity = 0 }, Manager, null);
        await service.CreateAsync(Product("C", "Inactive") with { Brand = "BSN" }, Manager, null);
        await service.CreateAsync(Product("D"), Manager, null);

        Assert.Equal(["Dymatize", "Rule 1"], (await service.GetBrandsAsync(storeView: true)).Data!);
        Assert.Equal(["BSN", "Dymatize", "Rule 1"], (await service.GetBrandsAsync(storeView: false)).Data!);
    }

    [Fact]
    public async Task ProductNameMustBeUnique()
    {
        var repo = new Repo();
        var service = ProductService(repo);
        Assert.Equal(201, (await service.CreateAsync(Product(), Manager, null)).StatusCode);
        var duplicate = await service.CreateAsync(Product("  whey   GOLD "), Manager, null);
        Assert.Equal("SUPPLEMENT_PRODUCT_NAME_EXISTS", duplicate.ErrorCode);
        Assert.Single(repo.Audits);
    }

    [Fact]
    public async Task StoreHidesInactiveButShowsOutOfStock()
    {
        var repo = new Repo();
        var service = ProductService(repo);
        var active = (await service.CreateAsync(Product("A"), Manager, null)).Data!;
        var oos = (await service.CreateAsync(Product("B", "OutOfStock") with { StockQuantity = 0 }, Manager, null)).Data!;
        var hidden = (await service.CreateAsync(Product("C", "Inactive"), Manager, null)).Data!;

        var store = await service.GetStoreProductsAsync(new SupplementProductListRequest());
        Assert.Equal([active.Id, oos.Id], store.Data!.Items.Select(p => p.Id).Order());
        Assert.False(store.Data.Items.Single(p => p.Id == oos.Id).CanOrder);
        Assert.Equal(404, (await service.GetProductAsync(hidden.Id, storeView: true)).StatusCode);
        Assert.True((await service.GetProductAsync(hidden.Id, storeView: false)).IsSuccess);
        Assert.Empty((await service.GetStoreProductsAsync(new SupplementProductListRequest(Status: "Inactive"))).Data!.Items);
        Assert.Equal(3, (await service.GetAllProductsAsync(new SupplementProductListRequest())).Data!.TotalCount);
    }

    [Fact]
    public async Task ChangeStatusRejectsSameStatus()
    {
        var repo = new Repo();
        var service = ProductService(repo);
        var product = (await service.CreateAsync(Product(), Manager, null)).Data!;
        Assert.Equal("SUPPLEMENT_PRODUCT_STATUS_UNCHANGED", (await service.ChangeStatusAsync(product.Id, "Active", Manager, null)).ErrorCode);
        Assert.Equal("Inactive", (await service.ChangeStatusAsync(product.Id, "inactive", Manager, null)).Data!.Status);
    }

    // ── Placing orders (UC-78) ───────────────────────────────────

    [Fact]
    public async Task PickupOrderIsPendingWithPriceSnapshotAndNotifiesStaff()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("Whey", 1_000_000m);
        var b = repo.SeedProduct("BCAA", 250_000m);

        var result = await OrderService(repo).PlaceOrderAsync(Pickup(L(a, 2), L(b, 1), L(a, 1)), Customer, null);

        Assert.Equal(201, result.StatusCode);
        var order = result.Data!;
        Assert.Equal("Pending", order.Status);
        Assert.Equal("GymPickup", order.FulfillmentType);
        Assert.Matches(@"^SO-\d{8}-\d{6}$", order.OrderNumber);
        Assert.Equal(2, order.Items.Count);                          // duplicate lines merged
        Assert.Equal(3, order.Items.Single(i => i.ProductId == a).Quantity);
        Assert.Equal(3_250_000m, order.TotalAmount);
        Assert.Null(order.Delivery);
        Assert.True(order.CanCancel);
        Assert.Equal(Staff, Assert.Single(repo.Notifications).RecipientUserId);

        // Later price changes do not touch the order.
        repo.Products.Single(p => p.Id == a).UnitPrice = 9m;
        Assert.Equal(3_250_000m, (await OrderService(repo).GetAsync(order.Id, Customer)).Data!.TotalAmount);
    }

    [Fact]
    public async Task DeliveryOrderKeepsRecipientAndContactPhone()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("Whey", 100m);
        var order = (await OrderService(repo).PlaceOrderAsync(Delivery(L(a, 1)), Customer, null)).Data!;

        Assert.Equal("HomeDelivery", order.FulfillmentType);
        Assert.Equal("Nguyen Van A", order.Delivery!.RecipientName);
        Assert.Equal("1 Le Loi, Hanoi", order.Delivery.DeliveryAddress);
        Assert.Equal("0900000001", order.Delivery.ContactPhone);
        Assert.Null(order.Delivery.CourierName);
    }

    [Fact]
    public async Task OnlyActiveProductsCanBeOrdered()
    {
        var repo = new Repo();
        var active = repo.SeedProduct("A", 100m);
        var oos = repo.SeedProduct("B", 100m, SupplementProductStatus.OutOfStock);
        var hidden = repo.SeedProduct("C", 100m, SupplementProductStatus.Inactive);
        var service = OrderService(repo);

        var result = await service.PlaceOrderAsync(Pickup(L(active, 1), L(oos, 1), L(hidden, 1), L(999, 1)), Customer, null);

        Assert.Equal("SUPPLEMENT_PRODUCT_UNAVAILABLE", result.ErrorCode);
        Assert.Equal(409, result.StatusCode);
        Assert.Contains($"{oos}, {hidden}, 999", result.ErrorMessage);
        Assert.Empty(repo.Orders);
    }

    // ── Customer views and cancel (UC-79..81) ────────────────────

    [Fact]
    public async Task CustomerSeesOnlyOwnOrders()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;

        Assert.Equal(404, (await service.GetAsync(order.Id, OtherCustomer)).StatusCode);
        Assert.Equal(404, (await service.CancelAsync(order.Id, OtherCustomer, null)).StatusCode);
        Assert.True((await service.GetAsync(order.Id, null)).IsSuccess);
        Assert.Empty((await service.GetHistoryAsync(new SupplementOrderListRequest(), OtherCustomer)).Data!.Items);
    }

    [Fact]
    public async Task CancelOnlyWhilePending()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var first = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        var second = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;

        var cancelled = await service.CancelAsync(first.Id, Customer, null);
        Assert.Equal("Cancelled", cancelled.Data!.Status);
        Assert.NotNull(cancelled.Data.CancelledAt);
        Assert.False(cancelled.Data.CanCancel);

        await service.ProcessAsync(second.Id, Staff, null);
        Assert.Equal("SUPPLEMENT_ORDER_INVALID_STATE", (await service.CancelAsync(second.Id, Customer, null)).ErrorCode);
    }

    [Fact]
    public async Task OngoingExcludesCompletedAndCancelled()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var pending = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        var cancelled = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        await service.CancelAsync(cancelled.Id, Customer, null);

        var ongoing = await service.GetOngoingAsync(Customer, 1, 20);
        Assert.Equal([pending.Id], ongoing.Data!.Items.Select(o => o.Id));
        Assert.Equal(2, (await service.GetHistoryAsync(new SupplementOrderListRequest(), Customer)).Data!.TotalCount);
    }

    // ── Staff / Manager flow (UC-82, GBR-57/59) ──────────────────

    [Fact]
    public async Task PickupFlowCompletesWithPaymentNotification()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;

        Assert.Equal("SUPPLEMENT_ORDER_INVALID_STATE", (await service.CompleteAsync(order.Id, Staff, null)).ErrorCode);
        Assert.Equal("Processing", (await service.ProcessAsync(order.Id, Staff, null)).Data!.Status);
        Assert.Equal("SUPPLEMENT_ORDER_WRONG_FULFILLMENT",
            (await service.OutForDeliveryAsync(order.Id, new SupplementOutForDeliveryRequest("GHN", "T1"), Staff, null)).ErrorCode);
        Assert.Equal("ReadyForPickup", (await service.ReadyForPickupAsync(order.Id, Staff, null)).Data!.Status);
        var done = await service.CompleteAsync(order.Id, Manager, null);

        Assert.Equal("Completed", done.Data!.Status);
        Assert.NotNull(done.Data.CompletedAt);
        Assert.Contains(repo.Notifications, n => n.RecipientUserId == Customer && n.NotificationType == "PaymentConfirmed");
        Assert.Equal(3, repo.Notifications.Count(n => n.RecipientUserId == Customer));
    }

    [Fact]
    public async Task DeliveryFlowRecordsCourierAndDeliveredTime()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Delivery(L(a, 1)), Customer, null)).Data!;
        await service.ProcessAsync(order.Id, Staff, null);

        Assert.Equal("SUPPLEMENT_ORDER_WRONG_FULFILLMENT", (await service.ReadyForPickupAsync(order.Id, Staff, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_ORDER_DELIVERY_INFO_REQUIRED",
            (await service.OutForDeliveryAsync(order.Id, new SupplementOutForDeliveryRequest(" ", "T1"), Staff, null)).ErrorCode);
        var shipped = await service.OutForDeliveryAsync(order.Id, new SupplementOutForDeliveryRequest("GHN", "GHN123"), Staff, null);
        Assert.Equal("OutForDelivery", shipped.Data!.Status);
        Assert.Equal("GHN123", shipped.Data.Delivery!.TrackingCode);
        Assert.Null(shipped.Data.Delivery.DeliveredAt);

        var done = await service.CompleteAsync(order.Id, Staff, null);
        Assert.Equal("Completed", done.Data!.Status);
        Assert.NotNull(done.Data.Delivery!.DeliveredAt);
    }

    [Fact]
    public async Task CancelledOrderAllowsNoStaffAction()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        await service.CancelAsync(order.Id, Customer, null);

        Assert.Equal("SUPPLEMENT_ORDER_CANCELLED", (await service.ProcessAsync(order.Id, Staff, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_ORDER_CANCELLED", (await service.CompleteAsync(order.Id, Staff, null)).ErrorCode);
    }

    // ── Staff / Manager cancel ───────────────────────────────────

    [Fact]
    public async Task StaffCancelsUncollectedOrderReturnsStockAndTellsCustomerWhy()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 3);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 2)), Customer, null)).Data!;
        await service.ProcessAsync(order.Id, Staff, null);
        await service.ReadyForPickupAsync(order.Id, Staff, null);
        Assert.Equal(1, repo.Products.Single().StockQuantity);

        var cancelled = await service.StaffCancelAsync(order.Id, "  Khách không đến nhận hàng  ", Staff, null);

        Assert.Equal("Cancelled", cancelled.Data!.Status);
        Assert.Equal("Khách không đến nhận hàng", cancelled.Data.CancellationReason);
        Assert.NotNull(cancelled.Data.CancelledAt);
        Assert.Equal(3, repo.Products.Single().StockQuantity);
        Assert.Equal(Staff, repo.Orders.Single().CancelledByUserId);
        Assert.Contains(repo.Notifications, n => n.RecipientUserId == Customer && n.Message.Contains("Khách không đến nhận hàng"));
        Assert.Contains(repo.Audits, a => a.ActorUserId == Staff && a.NewValue!.Contains("Reason=Khách không đến nhận hàng"));
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Processing")]
    [InlineData("OutForDelivery")]
    public async Task StaffCanCancelEveryUnfinishedStatus(string status)
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Delivery(L(a, 1)), Customer, null)).Data!;
        if (status != "Pending") await service.ProcessAsync(order.Id, Staff, null);
        if (status == "OutForDelivery")
            await service.OutForDeliveryAsync(order.Id, new SupplementOutForDeliveryRequest("GHN", "T1"), Staff, null);

        var cancelled = await service.StaffCancelAsync(order.Id, "Giao không thành công", Manager, null);

        Assert.Equal("Cancelled", cancelled.Data!.Status);
        Assert.Equal(5, repo.Products.Single().StockQuantity);
    }

    [Fact]
    public async Task StaffCancelNeedsReasonAndAnUnfinishedOrder()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;

        Assert.Equal("SUPPLEMENT_ORDER_REASON_REQUIRED", (await service.StaffCancelAsync(order.Id, "  ", Staff, null)).ErrorCode);
        Assert.Equal(404, (await service.StaffCancelAsync(999, "Reason", Staff, null)).StatusCode);

        await service.ProcessAsync(order.Id, Staff, null);
        await service.ReadyForPickupAsync(order.Id, Staff, null);
        await service.CompleteAsync(order.Id, Staff, null);
        var completed = await service.StaffCancelAsync(order.Id, "Too late", Staff, null);
        Assert.Equal("SUPPLEMENT_ORDER_INVALID_STATE", completed.ErrorCode);
        Assert.Equal(4, repo.Products.Single().StockQuantity); // a completed sale keeps its stock out
    }

    [Fact]
    public async Task CustomerCancelStoresNoReasonAndSendsNoNotice()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        var before = repo.Notifications.Count(n => n.RecipientUserId == Customer);

        var cancelled = await service.CancelAsync(order.Id, Customer, null);

        Assert.Null(cancelled.Data!.CancellationReason);
        Assert.Equal(Customer, repo.Orders.Single().CancelledByUserId);
        Assert.Equal(before, repo.Notifications.Count(n => n.RecipientUserId == Customer));
    }

    // ── Pickup hold (auto-cancel) ────────────────────────────────

    [Fact]
    public async Task ReadyOrderShowsWhenThePickupHoldEnds()
    {
        var repo = new Repo { PickupHoldHours = 24 };
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        await service.ProcessAsync(order.Id, Staff, null);

        var ready = (await service.ReadyForPickupAsync(order.Id, Staff, null)).Data!;

        Assert.NotNull(ready.ReadyForPickupAt);
        Assert.Equal(ready.ReadyForPickupAt!.Value.AddHours(24), ready.PickupDeadline);
        var completed = (await service.CompleteAsync(order.Id, Staff, null)).Data!;
        Assert.Null(completed.PickupDeadline); // only an order waiting at the counter has a deadline
    }

    [Fact]
    public async Task UncollectedOrderIsCancelledAfterTheHoldAndItsStockReturns()
    {
        var repo = new Repo { PickupHoldHours = 48 };
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var late = (await service.PlaceOrderAsync(Pickup(L(a, 2)), Customer, null)).Data!;
        var fresh = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        foreach (var id in new[] { late.Id, fresh.Id })
        {
            await service.ProcessAsync(id, Staff, null);
            await service.ReadyForPickupAsync(id, Staff, null);
        }
        var now = DateTime.UtcNow;
        repo.Orders.Single(o => o.Id == late.Id).ReadyForPickupAt = now.AddHours(-49);
        repo.Orders.Single(o => o.Id == fresh.Id).ReadyForPickupAt = now.AddHours(-47);

        var cancelled = await service.ExpireUncollectedAsync(now);

        Assert.Equal(1, cancelled);
        var lateOrder = repo.Orders.Single(o => o.Id == late.Id);
        Assert.Equal(SupplementOrderStatus.Cancelled, lateOrder.OrderStatus);
        Assert.Contains("48", lateOrder.CancellationReason);
        Assert.Null(lateOrder.CancelledByUserId); // cancelled by the system
        Assert.Equal(SupplementOrderStatus.ReadyForPickup, repo.Orders.Single(o => o.Id == fresh.Id).OrderStatus);
        Assert.Equal(4, repo.Products.Single().StockQuantity); // 5 - 2 - 1 + 2 returned
        Assert.Contains(repo.Notifications, n => n.RecipientUserId == Customer && n.SenderUserId == null);
        Assert.Contains(repo.Audits, a => a.ActorUserId == null && a.NewValue!.Contains("Status=Cancelled"));
    }

    [Fact]
    public async Task OnlyOrdersWaitingAtTheCounterExpire()
    {
        var repo = new Repo { PickupHoldHours = 1 };
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var pending = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        var shipping = (await service.PlaceOrderAsync(Delivery(L(a, 1)), Customer, null)).Data!;
        await service.ProcessAsync(shipping.Id, Staff, null);
        await service.OutForDeliveryAsync(shipping.Id, new SupplementOutForDeliveryRequest("GHN", "T1"), Staff, null);

        Assert.Equal(0, await service.ExpireUncollectedAsync(DateTime.UtcNow.AddDays(30)));
        Assert.Equal(SupplementOrderStatus.Pending, repo.Orders.Single(o => o.Id == pending.Id).OrderStatus);
        Assert.Equal(SupplementOrderStatus.OutForDelivery, repo.Orders.Single(o => o.Id == shipping.Id).OrderStatus);
    }

    // ── Open order limit and automatic OutOfStock ────────────────

    [Fact]
    public async Task FourthOpenOrderIsRefusedUntilOneIsFinished()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 10);
        var service = OrderService(repo);
        var first = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null);
        await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null);

        var fourth = await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null);
        Assert.Equal("SUPPLEMENT_ORDER_LIMIT", fourth.ErrorCode);
        Assert.Equal(409, fourth.StatusCode);
        Assert.Equal(7, repo.Products.Single().StockQuantity); // the refused order took nothing
        Assert.True((await service.PlaceOrderAsync(Pickup(L(a, 1)), OtherCustomer, null)).IsSuccess); // the limit is per customer

        await service.CancelAsync(first.Id, Customer, null);
        Assert.True((await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).IsSuccess);
    }

    [Fact]
    public async Task OutOfStockIsAutomaticForTrackedStockOnly()
    {
        var repo = new Repo();
        var products = new SupplementProductService(repo, Mapper());
        var tracked = (await products.CreateAsync(Product("Tracked") with { StockQuantity = 5 }, Manager, null)).Data!;
        var untracked = (await products.CreateAsync(Product("Untracked"), Manager, null)).Data!;

        Assert.Equal("SUPPLEMENT_PRODUCT_OUT_OF_STOCK_AUTOMATIC",
            (await products.ChangeStatusAsync(tracked.Id, "OutOfStock", Manager, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_PRODUCT_OUT_OF_STOCK_AUTOMATIC",
            (await products.CreateAsync(Product("New", "OutOfStock") with { StockQuantity = 3 }, Manager, null)).ErrorCode);
        Assert.Equal("Inactive", (await products.ChangeStatusAsync(tracked.Id, "Inactive", Manager, null)).Data!.Status);

        // An untracked product has no stock count to follow, so the Manager marks it sold out by hand.
        Assert.Equal("OutOfStock", (await products.ChangeStatusAsync(untracked.Id, "OutOfStock", Manager, null)).Data!.Status);
        Assert.Equal("Active", (await products.ChangeStatusAsync(untracked.Id, "Active", Manager, null)).Data!.Status);

        // With the tracked stock at 0, OutOfStock is true and allowed.
        await products.AdjustStockAsync(tracked.Id, new SupplementStockRequest("Set", 0), Manager, null);
        Assert.Equal("OutOfStock", (await products.ChangeStatusAsync(tracked.Id, "OutOfStock", Manager, null)).Data!.Status);
    }

    // ── Price changed while the customer was shopping ────────────

    [Fact]
    public async Task OrderIsRefusedWhenThePriceChangedSinceTheCartWasFilled()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 120m, stock: 5); // the cart showed 100, the Manager has since raised it to 120
        var service = OrderService(repo);

        var refused = await service.PlaceOrderAsync(Pickup(L(a, 2)) with { ExpectedTotal = 200m }, Customer, null);

        Assert.Equal("SUPPLEMENT_ORDER_PRICE_CHANGED", refused.ErrorCode);
        Assert.Equal(409, refused.StatusCode);
        Assert.Empty(repo.Orders);
        Assert.Equal(5, repo.Products.Single().StockQuantity); // nothing was taken from stock

        var placed = await service.PlaceOrderAsync(Pickup(L(a, 2)) with { ExpectedTotal = 240m }, Customer, null);
        Assert.Equal(240m, placed.Data!.TotalAmount);
    }

    // ── Two people acting on one order at the same moment ────────

    [Fact]
    public async Task CancelLosesToAnOrderCompletedMeanwhileAndStockIsNotReturned()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 2)), Customer, null)).Data!;
        await service.ProcessAsync(order.Id, Staff, null);
        await service.ReadyForPickupAsync(order.Id, Staff, null);
        // Another Staff completes the order at the counter between loading and saving.
        repo.BeforeLock = o => o.OrderStatus = SupplementOrderStatus.Completed;

        var cancelled = await service.StaffCancelAsync(order.Id, "Khách không đến", Staff, null);

        Assert.Equal("SUPPLEMENT_ORDER_CONFLICT", cancelled.ErrorCode);
        Assert.Equal(409, cancelled.StatusCode);
        Assert.Equal(3, repo.Products.Single().StockQuantity); // the 2 units stay sold
        Assert.Equal(SupplementOrderStatus.Completed, repo.Orders.Single().OrderStatus);
    }

    [Fact]
    public async Task ProcessingLosesToTheCustomerCancellingMeanwhile()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        repo.BeforeLock = o => o.OrderStatus = SupplementOrderStatus.Cancelled;

        var processed = await service.ProcessAsync(order.Id, Staff, null);

        Assert.Equal("SUPPLEMENT_ORDER_CONFLICT", processed.ErrorCode);
        Assert.Equal(SupplementOrderStatus.Cancelled, repo.Orders.Single().OrderStatus);
    }

    [Fact]
    public async Task PickupWorkerSkipsAnOrderCompletedMeanwhile()
    {
        var repo = new Repo();
        var a = repo.SeedProduct("A", 100m, stock: 5);
        var service = OrderService(repo);
        var order = (await service.PlaceOrderAsync(Pickup(L(a, 1)), Customer, null)).Data!;
        await service.ProcessAsync(order.Id, Staff, null);
        await service.ReadyForPickupAsync(order.Id, Staff, null);
        repo.BeforeLock = o => o.OrderStatus = SupplementOrderStatus.Completed;

        Assert.Equal(0, await service.ExpireUncollectedAsync(DateTime.UtcNow.AddDays(30)));
        Assert.Equal(4, repo.Products.Single().StockQuantity);
    }

    [Fact]
    public void CancelValidatorRequiresShortReason()
    {
        var v = new SupplementOrderCancelRequestValidator();
        Assert.True(v.Validate(new SupplementOrderCancelRequest("Khách không đến")).IsValid);
        Assert.False(v.Validate(new SupplementOrderCancelRequest(" ")).IsValid);
        Assert.False(v.Validate(new SupplementOrderCancelRequest(new string('x', 501))).IsValid);
    }

    // ── Helpers ──────────────────────────────────────────────────

    [Fact]
    public async Task OrderCountsListEveryStatus()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 100m);
        var orders = OrderService(repo);
        await orders.PlaceOrderAsync(Pickup(L(whey, 1)), Customer, null);
        var second = (await orders.PlaceOrderAsync(Pickup(L(whey, 1)), Customer, null)).Data!;
        await orders.CancelAsync(second.Id, Customer, null);

        var counts = (await orders.GetCountsAsync()).Data!;

        Assert.Equal(6, counts.Counts.Count);
        Assert.Equal(1, counts.Counts["Pending"]);
        Assert.Equal(1, counts.Counts["Cancelled"]);
        Assert.Equal(0, counts.Counts["Completed"]);
        Assert.Equal(2, counts.Total);
    }

    // ── Stock (GBR-69) ───────────────────────────────────────────

    [Fact]
    public async Task OrderTakesTrackedStockAndLeavesUntrackedAlone()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 1_000_000m, stock: 10);
        var bar = repo.SeedProduct("Bar", 50_000m);

        var result = await OrderService(repo).PlaceOrderAsync(Pickup(L(whey, 3), L(bar, 4)), Customer, null);

        Assert.Equal(201, result.StatusCode);
        Assert.Equal(7, repo.Products.Single(p => p.Id == whey).StockQuantity);
        Assert.Null(repo.Products.Single(p => p.Id == bar).StockQuantity);
    }

    [Fact]
    public async Task OrderLargerThanTheStockIsRefusedAndNothingIsSaved()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 1_000_000m, stock: 2);
        var creatine = repo.SeedProduct("Creatine", 400_000m, stock: 10);

        var result = await OrderService(repo).PlaceOrderAsync(Pickup(L(creatine, 1), L(whey, 3)), Customer, null);

        Assert.Equal("SUPPLEMENT_PRODUCT_INSUFFICIENT_STOCK", result.ErrorCode);
        Assert.Equal(409, result.StatusCode);
        Assert.Contains("Whey (2 left)", result.ErrorMessage);
        Assert.Empty(repo.Orders);
        Assert.Equal(10, repo.Products.Single(p => p.Id == creatine).StockQuantity);
    }

    [Fact]
    public async Task SellingTheLastUnitsMakesTheProductOutOfStock()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 1_000_000m, stock: 2);

        await OrderService(repo).PlaceOrderAsync(Pickup(L(whey, 2)), Customer, null);

        var product = repo.Products.Single(p => p.Id == whey);
        Assert.Equal(0, product.StockQuantity);
        Assert.Equal(SupplementProductStatus.OutOfStock, product.ProductStatus);
    }

    [Fact]
    public async Task CancellingPutsTheStockBackAndSellsAgain()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 1_000_000m, stock: 1);
        var orders = OrderService(repo);
        var order = (await orders.PlaceOrderAsync(Pickup(L(whey, 1)), Customer, null)).Data!;

        await orders.CancelAsync(order.Id, Customer, null);

        var product = repo.Products.Single(p => p.Id == whey);
        Assert.Equal(1, product.StockQuantity);
        Assert.Equal(SupplementProductStatus.Active, product.ProductStatus);
    }

    [Fact]
    public async Task StoreSeesTheStockOnlyWhenItIsLow()
    {
        var repo = new Repo();
        var low = repo.SeedProduct("Low", 100m, stock: 3);
        var plenty = repo.SeedProduct("Plenty", 100m, stock: 40);
        var service = ProductService(repo);

        var store = (await service.GetStoreProductsAsync(new())).Data!.Items;
        var manager = (await service.GetAllProductsAsync(new())).Data!.Items;

        Assert.Equal(3, store.Single(p => p.Id == low).StockQuantity);
        Assert.True(store.Single(p => p.Id == low).LowStock);
        Assert.Null(store.Single(p => p.Id == plenty).StockQuantity);
        Assert.Equal(40, manager.Single(p => p.Id == plenty).StockQuantity);
        Assert.Null((await service.GetProductAsync(plenty, storeView: true)).Data!.StockQuantity);
    }

    [Fact]
    public async Task LowStockFilterIsForTheManagerOnly()
    {
        var repo = new Repo();
        var service = ProductService(repo);

        await service.GetAllProductsAsync(new(LowStock: true));
        Assert.True(repo.LastQuery!.LowStockOnly);
        await service.GetStoreProductsAsync(new(LowStock: true));
        Assert.False(repo.LastQuery!.LowStockOnly);
    }

    [Fact]
    public async Task RestockStartsTrackingAndReopensSales()
    {
        var repo = new Repo();
        var untracked = repo.SeedProduct("Whey", 100m);
        var empty = repo.SeedProduct("Creatine", 100m, SupplementProductStatus.OutOfStock, stock: 0);
        var service = ProductService(repo);

        var added = (await service.AdjustStockAsync(untracked, new("Add", 12, "Delivery 19/11"), Manager, null)).Data!;
        var refilled = (await service.AdjustStockAsync(empty, new("add", 5), Manager, null)).Data!;

        Assert.Equal(12, added.StockQuantity);
        Assert.Equal(5, refilled.StockQuantity);
        Assert.Equal("Active", refilled.Status);
        Assert.Contains(repo.Audits, a => a.OldValue == "Stock=not tracked" && a.NewValue == "Stock=12; Action=Add; Note=Delivery 19/11");
    }

    [Fact]
    public async Task StockCountAndStopTracking()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 100m, stock: 9);
        var service = ProductService(repo);

        var counted = (await service.AdjustStockAsync(whey, new("Set", 0), Manager, null)).Data!;
        Assert.Equal(0, counted.StockQuantity);
        Assert.Equal("OutOfStock", counted.Status);

        var stopped = (await service.AdjustStockAsync(whey, new("StopTracking"), Manager, null)).Data!;
        Assert.Null(stopped.StockQuantity);
        Assert.Equal("OutOfStock", stopped.Status); // an untracked product keeps the status set by hand
    }

    [Fact]
    public async Task InactiveProductStaysInactiveWhenRestocked()
    {
        var repo = new Repo();
        var hidden = repo.SeedProduct("Old whey", 100m, SupplementProductStatus.Inactive, stock: 0);

        var result = (await ProductService(repo).AdjustStockAsync(hidden, new("Add", 3), Manager, null)).Data!;

        Assert.Equal("Inactive", result.Status);
    }

    [Fact]
    public async Task BadStockRequestsAreRejected()
    {
        var repo = new Repo();
        var whey = repo.SeedProduct("Whey", 100m, stock: 1);
        var service = ProductService(repo);

        Assert.Equal("SUPPLEMENT_STOCK_INVALID_QUANTITY", (await service.AdjustStockAsync(whey, new("Add", 0), Manager, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_STOCK_INVALID_QUANTITY", (await service.AdjustStockAsync(whey, new("Set", -1), Manager, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_STOCK_INVALID_ACTION", (await service.AdjustStockAsync(whey, new("Remove", 1), Manager, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_PRODUCT_NOT_FOUND", (await service.AdjustStockAsync(99, new("Add", 1), Manager, null)).ErrorCode);
    }

    [Fact]
    public async Task AProductWithNoStockCannotBeSetActive()
    {
        var repo = new Repo();
        var empty = repo.SeedProduct("Whey", 100m, SupplementProductStatus.OutOfStock, stock: 0);
        var service = ProductService(repo);

        Assert.Equal("SUPPLEMENT_PRODUCT_NO_STOCK", (await service.ChangeStatusAsync(empty, "Active", Manager, null)).ErrorCode);
        Assert.Equal("SUPPLEMENT_PRODUCT_NO_STOCK", (await service.UpdateAsync(empty, Product("Whey"), Manager, null)).ErrorCode);
    }

    [Fact]
    public async Task NewProductWithZeroStockStartsOutOfStock()
    {
        var created = (await ProductService(new Repo()).CreateAsync(Product() with { StockQuantity = 0 }, Manager, null)).Data!;

        Assert.Equal("OutOfStock", created.Status);
        Assert.Equal(0, created.StockQuantity);
    }

    [Theory]
    [InlineData("Add", 5, true)]
    [InlineData("Add", 0, false)]
    [InlineData("Set", 0, true)]
    [InlineData("Set", 100_001, false)]
    [InlineData("StopTracking", 0, true)]
    [InlineData("Take", 1, false)]
    public void StockValidatorChecksActionAndQuantity(string action, int quantity, bool valid) =>
        Assert.Equal(valid, new SupplementStockRequestValidator().Validate(new SupplementStockRequest(action, quantity)).IsValid);

    [Fact]
    public void ProductValidatorChecksTheStartingStock()
    {
        var v = new SupplementProductRequestValidator();
        Assert.True(v.Validate(Product() with { StockQuantity = 0 }).IsValid);
        Assert.False(v.Validate(Product() with { StockQuantity = -1 }).IsValid);
    }

    private static IMapper Mapper()
    {
        var config = new TypeAdapterConfig();
        config.Scan(typeof(SupplementMapping).Assembly);
        return new ServiceMapper(new NoServices(), config);
    }

    private static SupplementProductService ProductService(Repo repo) => new(repo, Mapper());
    private static SupplementOrderService OrderService(Repo repo) => new(repo, Mapper());

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class Repo : ISupplementRepository
    {
        private int _nextId = 1;
        public List<SupplementProduct> Products { get; } = [];
        public List<SupplementOrder> Orders { get; } = [];
        public List<Notification> Notifications { get; } = [];
        public List<AuditLog> Audits { get; } = [];

        private static readonly Dictionary<string, ApplicationUser> Users = new()
        {
            [Customer] = new ApplicationUser { UserId = Customer, FullName = "Customer One", PhoneNumber = "0900000001" },
            [OtherCustomer] = new ApplicationUser { UserId = OtherCustomer, FullName = "Customer Two", PhoneNumber = "0900000002" }
        };

        public int SeedProduct(string name, decimal price, SupplementProductStatus status = SupplementProductStatus.Active, int? stock = null)
        {
            var product = new SupplementProduct
            {
                Id = _nextId++, ProductName = name, UnitPrice = price, ProductStatus = status, StockQuantity = stock
            };
            Products.Add(product);
            return product.Id;
        }

        public void Add<TEntity>(TEntity entity) where TEntity : BaseEntity
        {
            if (entity.Id == 0) entity.Id = _nextId++;
            switch (entity)
            {
                case SupplementProduct p: Products.Add(p); break;
                case SupplementOrder o:
                    o.CreatedAt = DateTime.UtcNow;
                    o.Customer = Users[o.CustomerUserId];
                    foreach (var item in o.Items)
                    {
                        if (item.Id == 0) item.Id = _nextId++;
                        item.SupplementProduct = Products.Single(p => p.Id == item.SupplementProductId);
                    }
                    Orders.Add(o);
                    break;
                case Notification n: Notifications.Add(n); break;
                case AuditLog a: Audits.Add(a); break;
            }
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ExecuteInTransactionAsync(Func<Task> work, CancellationToken cancellationToken = default) => work();

        public Task<IReadOnlyList<string>> GetActiveUserIdsInRoleAsync(string roleName, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(roleName == "Staff" ? [Staff] : roleName == "Manager" ? [Manager] : []);

        public SupplementProductQuery? LastQuery { get; private set; }

        public Task<(IReadOnlyList<SupplementProduct> Items, int TotalCount)> SearchProductsAsync(
            SupplementProductQuery query, CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            var items = Products.Where(p => query.Statuses.Contains(p.ProductStatus)).ToList();
            return Task.FromResult<(IReadOnlyList<SupplementProduct>, int)>((items, items.Count));
        }

        public Task<SupplementProduct?> GetProductAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Products.FirstOrDefault(p => p.Id == id));

        public Task<bool> ProductNameExistsAsync(string name, int? excludeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Products.Any(p => string.Equals(p.ProductName, name, StringComparison.OrdinalIgnoreCase) && p.Id != excludeId));

        public Task<IReadOnlyList<string>> GetCategoriesAsync(
            IReadOnlyCollection<SupplementProductStatus> statuses, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(Products.Where(p => statuses.Contains(p.ProductStatus) && p.CatalogCategory != null)
                .Select(p => p.CatalogCategory!).Distinct().ToList());

        public Task<IReadOnlyList<string>> GetBrandsAsync(
            IReadOnlyCollection<SupplementProductStatus> statuses, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(Products.Where(p => statuses.Contains(p.ProductStatus) && p.Brand != null)
                .Select(p => p.Brand!).Distinct().Order().ToList());

        public Task<IReadOnlyList<SupplementProduct>> GetProductsAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SupplementProduct>>(Products.Where(p => ids.Contains(p.Id)).ToList());

        public Task<IReadOnlyDictionary<SupplementOrderStatus, int>> CountOrdersByStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<SupplementOrderStatus, int>>(Orders
                .GroupBy(o => o.OrderStatus).ToDictionary(g => g.Key, g => g.Count()));

        public Task<SupplementProduct?> GetProductSnapshotAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Products.FirstOrDefault(p => p.Id == id));

        public Task<IReadOnlyList<StockShortage>> ReserveStockAsync(
            IReadOnlyCollection<(int ProductId, int Quantity)> lines, CancellationToken cancellationToken = default)
        {
            var shortages = lines
                .Select(l => (Line: l, Product: Products.Single(p => p.Id == l.ProductId)))
                .Where(x => x.Product.StockQuantity is { } stock && stock < x.Line.Quantity)
                .Select(x => new StockShortage(x.Product.Id, x.Product.ProductName, x.Product.StockQuantity!.Value))
                .ToList();
            if (shortages.Count == 0)
            {
                foreach (var (productId, quantity) in lines)
                {
                    var product = Products.Single(p => p.Id == productId);
                    if (product.StockQuantity is not null) product.StockQuantity -= quantity;
                }
                Sync(lines.Select(l => l.ProductId));
            }
            return Task.FromResult<IReadOnlyList<StockShortage>>(shortages);
        }

        public Task ReleaseStockAsync(IReadOnlyCollection<(int ProductId, int Quantity)> lines, CancellationToken cancellationToken = default)
        {
            foreach (var (productId, quantity) in lines)
            {
                var product = Products.Single(p => p.Id == productId);
                if (product.StockQuantity is not null) product.StockQuantity += quantity;
            }
            Sync(lines.Select(l => l.ProductId));
            return Task.CompletedTask;
        }

        public Task<(int? Before, int? After)> AdjustStockAsync(
            int productId, SupplementStockAction action, int quantity, CancellationToken cancellationToken = default)
        {
            var product = Products.Single(p => p.Id == productId);
            var before = product.StockQuantity;
            product.StockQuantity = action switch
            {
                SupplementStockAction.Add => (product.StockQuantity ?? 0) + quantity,
                SupplementStockAction.Set => quantity,
                _ => null,
            };
            Sync([productId]);
            return Task.FromResult((before, product.StockQuantity));
        }

        private void Sync(IEnumerable<int> ids)
        {
            foreach (var product in Products.Where(p => ids.Contains(p.Id)))
            {
                if (product.StockQuantity == 0 && product.ProductStatus == SupplementProductStatus.Active)
                    product.ProductStatus = SupplementProductStatus.OutOfStock;
                else if (product.StockQuantity > 0 && product.ProductStatus == SupplementProductStatus.OutOfStock)
                    product.ProductStatus = SupplementProductStatus.Active;
            }
        }

        public Task<(IReadOnlyList<SupplementOrder> Items, int TotalCount)> SearchOrdersAsync(
            string? customerUserId, IReadOnlyCollection<SupplementOrderStatus>? statuses, SupplementDeliveryType? deliveryType,
            DateTime? fromUtc, DateTime? toUtcExclusive, string? search,
            int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var items = Orders
                .Where(o => customerUserId is null || o.CustomerUserId == customerUserId)
                .Where(o => statuses is null || statuses.Contains(o.OrderStatus))
                .Where(o => deliveryType is null || o.DeliveryType == deliveryType)
                .ToList();
            return Task.FromResult<(IReadOnlyList<SupplementOrder>, int)>((items, items.Count));
        }

        public Task<SupplementOrder?> GetOrderAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Orders.FirstOrDefault(o => o.Id == id));

        public Task<bool> OrderNumberExistsAsync(string orderNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(Orders.Any(o => o.OrderNumber == orderNumber));

        public Task<int> CountOpenOrdersAsync(string customerUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Orders.Count(o => o.CustomerUserId == customerUserId
                && o.OrderStatus is not (SupplementOrderStatus.Completed or SupplementOrderStatus.Cancelled)));

        public int PickupHoldHours { get; set; } = Gym.DefaultPickupHoldHours;

        public Task<int> GetPickupHoldHoursAsync(CancellationToken cancellationToken = default) => Task.FromResult(PickupHoldHours);

        /// <summary>Runs just before the lock, to act as another person changing the order first.</summary>
        public Action<SupplementOrder>? BeforeLock { get; set; }

        public Task<bool> LockOrderAsync(int orderId, SupplementOrderStatus expected, CancellationToken cancellationToken = default)
        {
            var order = Orders.First(o => o.Id == orderId);
            BeforeLock?.Invoke(order);
            return Task.FromResult(order.OrderStatus == expected);
        }

        public Task<IReadOnlyList<SupplementOrder>> GetUncollectedOrdersAsync(DateTime readyBeforeUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SupplementOrder>>(Orders
                .Where(o => o.OrderStatus == SupplementOrderStatus.ReadyForPickup && o.ReadyForPickupAt < readyBeforeUtc)
                .ToList());
    }
}
