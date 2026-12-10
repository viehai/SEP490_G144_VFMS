using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VFMS.Client.Components.Memberships;
using VFMS.Client.Components.UI;
using VFMS.Client.Pages;
using VFMS.Client.Services;
using VFMS.Contracts.Memberships;
using Xunit;

namespace VFMS.ClientTests;

public sealed partial class MembershipPlanApiClientTests
{
    [Fact]
    public void CheckoutPage_AllowsCustomerMemberAndPtTrainer()
    {
        var authorization = Assert.Single(typeof(MembershipCheckout).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>());
        Assert.Equal("Customer,Member,PT", authorization.Roles);
    }

    [Theory]
    [InlineData(50_000, "450.000 ₫")]
    [InlineData(100_000, "400.000 ₫")]
    public async Task CheckoutVoucherPanel_DisplaysFixedOrPercentageServerAmountsWithoutRecalculation(int discount, string payable)
    {
        var html = WebUtility.HtmlDecode(await RenderVoucherPanelAsync(VoucherPurchase(discount), true));
        Assert.Contains("Tạm tính", html);
        Assert.Contains("500.000 ₫", html);
        Assert.Contains(payable, html);
        Assert.Contains("SAVE20", html);
        Assert.Contains("November promotion", html);
        Assert.Contains("Đã giữ mã", html);
        Assert.Contains("Bỏ mã", html);
        Assert.DoesNotContain("id=\"checkout-voucher-code\"", html);
    }

    [Fact]
    public async Task CheckoutVoucherPanel_NoVoucherShowsOptionalInputAndUnchangedFullPrice()
    {
        var html = WebUtility.HtmlDecode(await RenderVoucherPanelAsync(VoucherPurchase(0), true));
        Assert.Contains("id=\"checkout-voucher-code\"", html);
        Assert.Contains("maxlength=\"50\"", html);
        Assert.Contains("tùy chọn", html);
        Assert.Contains("Mỗi đơn hàng chỉ áp dụng một mã", html);
        Assert.Contains("500.000 ₫", html);
        Assert.Contains("0 ₫", html);
        Assert.DoesNotContain("Bỏ mã", html);
    }

    [Fact]
    public async Task CheckoutVoucherPanel_InFlightApplyDisablesInputAndDuplicateSubmission()
    {
        var html = WebUtility.HtmlDecode(await RenderVoucherPanelAsync(VoucherPurchase(0), true, busy: true, applying: true));
        Assert.Contains("aria-busy=\"true\"", html);
        Assert.Matches(new Regex("<fieldset[^>]*disabled", RegexOptions.CultureInvariant), html);
        Assert.Matches(new Regex("<button[^>]*disabled[^>]*>Đang áp dụng", RegexOptions.CultureInvariant), html);
    }

    [Fact]
    public async Task CheckoutVoucherFeedback_ShowsSpecificErrorsAndSuccessToasts()
    {
        var toasts = new ToastService();
        toasts.ShowError("Mỗi đơn hàng chỉ được áp dụng một mã giảm giá.");
        var errorHtml = await RenderToastHostAsync(toasts);
        Assert.Contains("toast-item toast-error", errorHtml);
        Assert.Contains("role=\"alert\"", errorHtml);
        Assert.Contains("Mỗi đơn hàng chỉ được áp dụng một mã giảm giá.", WebUtility.HtmlDecode(errorHtml));

        toasts.Dismiss(Assert.Single(toasts.Items).Id);
        toasts.Show("Đã bỏ mã giảm giá. Tổng thanh toán đã được cập nhật.");
        var successHtml = await RenderToastHostAsync(toasts);
        Assert.DoesNotContain("toast-error", successHtml);
        Assert.Contains("role=\"status\"", successHtml);
        Assert.Contains("Đã bỏ mã giảm giá.", WebUtility.HtmlDecode(successHtml));

        if (Environment.GetEnvironmentVariable("VFMS_UC19_PREVIEW_DIR") is { Length: > 0 } output)
        {
            var checkout = await RenderCheckoutPageAsync(VoucherPurchase(0));
            await WriteCheckoutPreviewAsync(checkout + errorHtml, output, "checkout-validation-error.html");
            await WriteCheckoutPreviewAsync(checkout + successHtml, output, "checkout-removed-voucher.html");
        }
    }

    [Fact]
    public async Task MembershipCartShowsUnavailableYogaPlanAsAnErrorToast()
    {
        const string message = "Hiện chưa có lớp Yoga đang mở đăng ký phù hợp với “Gói Yoga Cơ bản”.";
        using var api = CreateClient(_ => Task.FromResult(Json(new
        {
            code = "PLAN_NOT_PURCHASABLE",
            detail = message
        }, HttpStatusCode.BadRequest)), role: "Customer");
        var cart = new MembershipCart();
        cart.Add(4, "Gói Yoga Cơ bản", 1_200_000m);
        var toasts = new ToastService();
        var capture = new MembershipCartActivator();
        await using var provider = new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton(cart)
            .AddSingleton(toasts).AddSingleton<NavigationManager>(new MembershipCartNavigation())
            .AddSingleton<IComponentActivator>(capture).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<MembershipCartPage>();
            var page = capture.Page!;
            var submit = typeof(MembershipCartPage).GetMethod("SubmitAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Func<Task>>(page);
            await ((IHandleEvent)page).HandleEventAsync(new EventCallbackWorkItem(submit), null);
            await ((IHandleEvent)page).HandleEventAsync(new EventCallbackWorkItem(submit), null);

            var toast = Assert.Single(toasts.Items);
            Assert.True(toast.IsError);
            Assert.Equal(message, toast.Message);
            Assert.DoesNotContain(message, WebUtility.HtmlDecode(view.ToHtmlString()));
            Assert.Equal(1, cart.Count);
        });
    }

    [Fact]
    public async Task CheckoutVoucherPanel_ConfirmedVoucherHasNoMutationControls()
    {
        var purchase = VoucherPurchase() with { OrderStatus = "Paid", AppliedVoucher = new("SAVE20", "November promotion", 100_000m, "Confirmed") };
        var html = WebUtility.HtmlDecode(await RenderVoucherPanelAsync(purchase, false));
        Assert.Contains("Đã sử dụng cho đơn hàng này.", html);
        Assert.DoesNotContain("Bỏ mã", html);
        Assert.DoesNotContain("id=\"checkout-voucher-code\"", html);
    }

    [Fact]
    public async Task CheckoutVoucherPanel_ConcurrentRequestDisablesRemoval()
    {
        var html = await RenderVoucherPanelAsync(VoucherPurchase(), true, busy: true);
        Assert.Matches(new Regex("<button[^>]*disabled", RegexOptions.CultureInvariant), html);
    }

    [Theory]
    [InlineData(0, "checkout-no-voucher.html")]
    [InlineData(100_000, "checkout-applied-voucher.html")]
    [InlineData(500_000, "checkout-free-order.html")]
    public async Task CheckoutPage_RendersActualPendingOrderWithVoucherAndPaymentState(int discount, string previewName)
    {
        var purchase = VoucherPurchase(discount) with
        {
            OrderNumber = "ORD-20261113-ABCDE1234567890",
            AppliedVoucher = discount == 0 ? null : new("SAVE20NOVEMBERWITHAVERYLONGVOUCHERCODE", "Khuyến mãi hội viên tháng mười một với tên chiến dịch dài trên thiết bị di động", discount, "Reserved")
        };
        var rendered = await RenderCheckoutPageAsync(purchase);
        var html = WebUtility.HtmlDecode(rendered);
        Assert.Contains("Tổng thanh toán", html);
        Assert.Contains("Tạm tính", html);
        Assert.Contains("Giảm giá", html);
        Assert.Contains("Chờ thanh toán", html);
        Assert.DoesNotContain("Xem Gói của tôi", html);
        if (discount == 500_000)
        {
            Assert.Contains("Hoàn tất đơn hàng miễn phí", html);
            Assert.DoesNotContain("Mã VietQR thanh toán đơn hàng", html);
            Assert.DoesNotContain("Thanh toán thành công", html);
        }
        else
            Assert.Contains("Mã VietQR thanh toán đơn hàng", html);

        if (Environment.GetEnvironmentVariable("VFMS_UC19_PREVIEW_DIR") is { Length: > 0 } output)
            await WriteCheckoutPreviewAsync(rendered, output, previewName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PaidCheckoutShowsTheNextActivationStepForTheCorrectBeneficiary(bool forPurchaser)
    {
        var purchase = VoucherPurchase(0) with
        {
            OrderStatus = MembershipPurchaseStatuses.Paid,
            Message = MembershipPurchaseMessages.Paid,
            Items = [new(1, "Gym 30 ngày", forPurchaser, null, 500_000m, AwaitingActivation: true)]
        };
        var html = WebUtility.HtmlDecode(await RenderCheckoutPageAsync(purchase));

        Assert.Contains("Thanh toán thành công.", html);
        if (forPurchaser)
        {
            Assert.Contains("href=\"/my-memberships\"", html);
            Assert.Contains("Chọn ngày kích hoạt cho gói đã mua", html);
        }
        else
        {
            Assert.DoesNotContain("href=\"/my-memberships\"", html);
            Assert.Contains("Người nhận quà có thể chọn ngày kích hoạt", html);
        }
    }

    private static async Task<string> RenderVoucherPanelAsync(MembershipPurchaseResponse purchase, bool canManage,
        bool busy = false, bool applying = false)
    {
        var services = new ServiceCollection().AddLogging();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(CheckoutVoucherPanel.Purchase)] = purchase,
                [nameof(CheckoutVoucherPanel.CanManageVoucher)] = canManage,
                [nameof(CheckoutVoucherPanel.IsBusy)] = busy,
                [nameof(CheckoutVoucherPanel.IsApplying)] = applying
            });
            return (await renderer.RenderComponentAsync<CheckoutVoucherPanel>(parameters)).ToHtmlString();
        });
    }

    private static async Task<string> RenderCheckoutPageAsync(MembershipPurchaseResponse purchase)
    {
        using var api = CreateClient(_ => Task.FromResult(Json(purchase)), role: "Customer");
        var services = new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton<ToastService>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<MembershipCheckout>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(MembershipCheckout.OrderNumber)] = purchase.OrderNumber
            }))).ToHtmlString());
    }

    private static async Task<string> RenderToastHostAsync(ToastService toasts)
    {
        await using var provider = new ServiceCollection().AddLogging().AddSingleton(toasts).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ToastHost>()).ToHtmlString());
    }

    private sealed class MembershipCartActivator : IComponentActivator
    {
        public MembershipCartPage? Page { get; private set; }

        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)Activator.CreateInstance(type)!;
            if (component is MembershipCartPage cartPage) Page = cartPage;
            return component;
        }
    }

    private sealed class MembershipCartNavigation : NavigationManager
    {
        public MembershipCartNavigation() => Initialize("https://client.example.test/", "https://client.example.test/membership-cart");
    }

    private static async Task WriteCheckoutPreviewAsync(string html, string output, string fileName)
    {
        Directory.CreateDirectory(output);
        var workspace = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
        var wwwroot = Path.Combine(workspace, "src/VFMS.Client/wwwroot");
        var index = await File.ReadAllTextAsync(Path.Combine(wwwroot, "index.html"));
        var head = index[(index.IndexOf("<head>", StringComparison.Ordinal) + 6)..index.IndexOf("</head>", StringComparison.Ordinal)]
            .Replace("<base href=\"/\" />", "");
        var tailwindStart = index.IndexOf("<script src=\"https://cdn.tailwindcss.com\"", StringComparison.Ordinal);
        var tailwindEnd = index.IndexOf("</script>", index.IndexOf("</script>", tailwindStart, StringComparison.Ordinal) + 9, StringComparison.Ordinal) + 9;
        var tailwind = index[tailwindStart..tailwindEnd];
        var css = new StringBuilder(await File.ReadAllTextAsync(Path.Combine(wwwroot, "css/app.css")));
        await File.WriteAllTextAsync(Path.Combine(output, fileName), $"<!doctype html><html lang=\"vi\"><head>{head}<style>{css}</style></head><body class=\"bg-vfms-bg text-vfms-text\">{html}{tailwind}</body></html>");
    }
}
