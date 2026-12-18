using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VFMS.Client.Components.PersonalTraining;
using VFMS.Contracts.PersonalTraining;
using Xunit;

namespace VFMS.ClientTests;

public sealed class PTPreviewAdjustmentTests
{
    [Fact]
    public async Task PreviewShowsTheBusyOriginalSlotAndWhereItWasMovedInsteadOfABlankCell()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        var original = new PTCalendarSlot(1, monday, new(9, 0), new(10, 0), "Proposed");
        var replacement = original with { Date = monday.AddDays(7) };
        await using var provider = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var calendar = await renderer.RenderComponentAsync<PTPreviewCalendar>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(PTPreviewCalendar.Slots)] = new[] { replacement },
                [nameof(PTPreviewCalendar.StartDate)] = monday,
                [nameof(PTPreviewCalendar.Moved)] = new[] { replacement },
                ["Skipped"] = new[] { original }
            }));
            return WebUtility.HtmlDecode(calendar.ToHtmlString());
        });
        Assert.Contains("Buổi bị trùng", html);
        Assert.Contains("Không tập tại ca này", html);
        Assert.Contains(replacement.Date.ToString("dd/MM/yyyy"), html);
        Assert.Contains("09:00", html);
    }
}
