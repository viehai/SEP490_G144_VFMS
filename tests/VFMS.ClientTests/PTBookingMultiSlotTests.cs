using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using VFMS.Client.Auth;
using VFMS.Client.Components.PersonalTraining;
using VFMS.Client.Pages.Member.PTPackage;
using VFMS.Client.Services;
using VFMS.Contracts.Auth;
using VFMS.Contracts.PersonalTraining;
using VFMS.Contracts.Trainers;
using Xunit;

namespace VFMS.ClientTests;

public sealed class PTBookingMultiSlotTests
{
    [Fact]
    public async Task BookingPageSelectsMultipleSlotsOnTheSameDayAndDeselectsOnlyTheClickedSlot()
    {
        PTWeeklySlot[] slots = [new(1, DayOfWeek.Monday, new(9, 0), new(10, 0)), new(2, DayOfWeek.Monday, new(12, 0), new(13, 0))];
        var requests = new List<int[]>();
        using var http = new HttpClient(new Handler(async request =>
        {
            object response = request.RequestUri!.AbsolutePath switch
            {
                "/api/trainers/1" => new TrainerPublicDetail(new TrainerProfileResponse(1, "pt", "Trainer", "Senior", "Fitness", "Male", 2, null, null, 0)
                { IsAcceptingNewMembers = true, TrainerRole = "PT" }, [], []),
                "/api/pt/packages" => new[] { new PTPackageResponse(7, "PT-7", "PT package", null, 4, 500000, "Senior", 7, 15, true) },
                "/api/pt/schedule/booking-slots" => slots,
                _ => throw new InvalidOperationException(request.RequestUri.AbsolutePath)
            };
            if (request.RequestUri.AbsolutePath.EndsWith("booking-slots"))
                requests.Add((await request.Content!.ReadFromJsonAsync<PTBookingSlotsRequest>())!.TemplateIds);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(response, response.GetType()) };
        }))
        { BaseAddress = new Uri("https://api.example.test/") };
        var login = new LoginResponse("access", "refresh", "Bearer", 1800, "member", "Member", "member@example.test", ["Member"]);
        var session = new AuthSession(new Storage(JsonSerializer.Serialize(new StoredAuthSession(login, DateTimeOffset.UtcNow.AddMinutes(10), false))), new AuthApiClient(http));
        using var api = new PersonalTrainingApiClient(http, session);
        using var trainers = new TrainerApiClient(http, session);
        var components = new Capture();
        await using var provider = new ServiceCollection().AddLogging().AddSingleton(api).AddSingleton(trainers)
            .AddSingleton<NavigationManager>(new TestNavigationManager()).AddSingleton<IComponentActivator>(components).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<Booking>(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(Booking.TrainerProfileId)] = 1 }));
            var grid = Assert.Single(components.Instances.OfType<PTWeeklyGrid>());
            await grid.SlotSelected.InvokeAsync(slots[0]);
            await grid.SlotSelected.InvokeAsync(slots[1]);
            Assert.Equal(new[] { 1, 2 }, requests.Last().Order());
            Assert.Equal(new[] { 1, 2 }, grid.SelectedIds.Order());
            Assert.Contains("2 ca", WebUtility.HtmlDecode(root.ToHtmlString()));
            await grid.SlotSelected.InvokeAsync(slots[0]);
            Assert.Equal(new[] { 2 }, requests.Last());
            Assert.Equal(new[] { 2 }, grid.SelectedIds);
        });
    }

    private sealed class Capture : IComponentActivator
    {
        public List<IComponent> Instances { get; } = [];
        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)Activator.CreateInstance(type)!;
            Instances.Add(component);
            return component;
        }
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
    private sealed class Storage(string value) : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) =>
            identifier == "vfmsAuthStorage.read" ? ValueTask.FromResult((T)(object)value) : throw new InvalidOperationException(identifier);
    }
}
