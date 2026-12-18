using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using VFMS.Client;
using VFMS.Client.Auth;
using VFMS.Client.Components.Auth;
using VFMS.Client.Services;
using VFMS.Contracts.Auth;
using Xunit;

namespace VFMS.ClientTests;

public sealed partial class RouterAuthenticationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuestRecoversPasswordFromLoginAndCanRequestAnotherExpiredLink(bool expired)
    {
        var token = new string('A', 64);
        var storage = new Storage(null, "#token=" + token);
        var navigation = new Navigation("/auth/login");
        var components = new CapturingActivator();
        var requests = new List<string>();
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Null(request.Headers.Authorization);
            requests.Add(request.RequestUri!.PathAndQuery);
            var body = Assert.IsType<JsonContent>(request.Content).Value;
            if (body is ForgotPasswordRequest forgot)
            {
                Assert.Equal("member@example.test", forgot.Email);
                return new(HttpStatusCode.Accepted) { Content = JsonContent.Create(new PasswordResetResponse("Queued")) };
            }
            Assert.Equal(new ResetPasswordRequest(token, "Example123!", "Example123!"), body);
            return expired
                ? new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { errorCode = "AUTH_INVALID_RESET_TOKEN" }) }
                : new(HttpStatusCode.OK) { Content = JsonContent.Create(new PasswordResetResponse("Updated")) };
        })) { BaseAddress = new("https://api.example.test/") };
        using var api = new AuthApiClient(http);
        var session = new AuthSession(storage, api);
        await using var services = new ServiceCollection().AddLogging().AddAuthorizationCore()
            .AddSingleton(api).AddSingleton(session).AddSingleton<AuthenticationStateProvider>(session)
            .AddSingleton<IJSRuntime>(storage).AddSingleton<NavigationManager>(navigation)
            .AddSingleton<IComponentActivator>(components).AddSingleton(new ToastService())
            .AddSingleton<INavigationInterception>(new NoNavigationInterception())
            .AddSingleton<IScrollToLocationHash>(new NoScrollToLocationHash()).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<App>();
            string Html() => WebUtility.HtmlDecode(view.ToHtmlString());
            Assert.Contains("href=\"/auth/forgot-password\"", Html());
            navigation.NavigateTo("/auth/forgot-password");
            var forgot = components.Instances.OfType<EditForm>().Last();
            var email = components.Instances.OfType<InputText>().Last();
            await email.ValueChanged.InvokeAsync("invalid");
            Assert.False(forgot.EditContext!.Validate());
            await email.ValueChanged.InvokeAsync(" member@example.test ");
            Assert.True(forgot.EditContext.Validate());
            await forgot.OnValidSubmit.InvokeAsync(forgot.EditContext);
            Assert.Contains("Nếu email này thuộc một tài khoản", Html());

            navigation.NavigateTo("/auth/reset-password");
            Assert.DoesNotContain(token, Html());
            var reset = components.Instances.OfType<EditForm>().Last();
            var passwords = components.Instances.OfType<PasswordInput>().TakeLast(2).ToArray();
            await passwords[0].ValueChanged.InvokeAsync("Example123!");
            await passwords[1].ValueChanged.InvokeAsync("Mismatch123!");
            Assert.False(reset.EditContext!.Validate());
            Assert.Contains("Mật khẩu xác nhận chưa khớp", Html());
            await passwords[1].ValueChanged.InvokeAsync("Example123!");
            Assert.True(reset.EditContext.Validate());
            await reset.OnValidSubmit.InvokeAsync(reset.EditContext);

            Assert.DoesNotContain("id=\"reset-password\"", Html());
            Assert.Contains(expired ? "Yêu cầu liên kết mới" : "Đã lưu mật khẩu mới", Html());
            Assert.Contains(expired ? "href=\"/auth/forgot-password\"" : "href=\"/auth/login\"", Html());
            Assert.Equal(new[] { "/api/auth/forgot-password", "/api/auth/reset-password" }, requests);
            Assert.Null(storage.Json);
        });
    }
}
