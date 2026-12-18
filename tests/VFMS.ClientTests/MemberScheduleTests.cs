using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using VFMS.Client.Auth;
using VFMS.Client.Services;
using VFMS.Contracts.Auth;
using Xunit;

namespace VFMS.ClientTests;

public sealed class MemberScheduleTests
{
    [Theory]
    [InlineData("mixed")]
    [InlineData("empty")]
    [InlineData("error")]
    public async Task MemberCalendarRendersBothServicesOrAnExplicitEmptyOrErrorState(string state)
    {
        var page = typeof(VFMS.Client.App).Assembly.GetType("VFMS.Client.Pages.Member.MySchedule");
        Assert.NotNull(page);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal($"/api/pt/member-schedule?from={monday:yyyy-MM-dd}", request.RequestUri!.PathAndQuery);
            Assert.Equal("Bearer access", request.Headers.Authorization?.ToString());
            if (state == "error")
                return new(HttpStatusCode.InternalServerError) { Content = JsonContent.Create(new { message = "Không thể tải lịch tập." }) };
            object[] slots = state == "empty" ? [] :
            [
                new { sessionId = 1, serviceType = "PT", parentId = 7, date = monday, startTime = "09:00:00",
                    endTime = "10:00:00", title = "Buổi tập PT", trainerName = "Minh PT", location = "Gym", status = "Scheduled" },
                new { sessionId = 1, serviceType = "Yoga", parentId = 8, date = monday, startTime = "17:30:00",
                    endTime = "18:30:00", title = "Evening Flow", trainerName = "Lan Yoga", location = "Lotus", status = "Scheduled" }
            ];
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(slots) };
        })) { BaseAddress = new Uri("https://api.example.test/") };
        var login = new LoginResponse("access", "refresh", "Bearer", 1800, "member", "Member", "member@example.test", ["Member"]);
        var storage = new Storage(JsonSerializer.Serialize(new StoredAuthSession(login, DateTimeOffset.UtcNow.AddMinutes(10), false)));
        using var api = new PersonalTrainingApiClient(http, new AuthSession(storage, new AuthApiClient(http)));
        await using var provider = new ServiceCollection().AddLogging().AddSingleton(api).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync(page!, ParameterView.Empty);
            return WebUtility.HtmlDecode(rendered.ToHtmlString());
        });
        Assert.Contains("Lịch tập của tôi", html);
        if (state == "mixed")
        {
            Assert.Contains("Minh PT", html);
            Assert.Contains("Lan Yoga", html);
            Assert.Contains("Evening Flow", html);
            Assert.Contains("17:30", html);
            Assert.Contains("/my-pt-packages?contract=7", html);
            Assert.Contains("/yoga/classes/8", html);
        }
        else if (state == "empty")
            Assert.Contains("Không có buổi tập trong tuần này.", html);
        else
        {
            Assert.Contains("Tải lại", html);
            Assert.Contains("Hệ thống tạm thời chưa sẵn sàng.", html);
            Assert.DoesNotContain("Không có buổi tập trong tuần này.", html);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }

    private sealed class Storage(string value) : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            identifier == "vfmsAuthStorage.read" ? ValueTask.FromResult((T)(object)value) : throw new InvalidOperationException(identifier);
    }
}
