using System.Net;
using System.Net.Http.Json;
using VFMS.Application.Services;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    [Fact]
    public async Task PreviewOnlyReportsMovedOriginalSessionsWhenAPotentialReplacementIsAlsoBusy()
    {
        var request = await PreparePTCheckout(credits: 10);
        using var member = Client("member", "Member");
        var templates = (await member.GetFromJsonAsync<PTWeeklySlot[]>("/api/pt/trainers/buyer/weekly-template"))!
            .Where(s => request.TemplateIds.Contains(s.TemplateId))
            .Select(s => new PTAvailability { Id = s.TemplateId, DayOfWeek = s.DayOfWeek, StartTime = s.StartTime }).ToArray();
        var candidates = PersonalTrainingRules.Occurrences(request.StartDate, request.StartDate.AddDays(40), templates, 12)
            .Select(x => new PTCalendarSlot(x.Slot.Id, x.Date, x.Slot.StartTime, x.Slot.EndTime, "Proposed")).ToArray();
        await AddOtherMemberSession(candidates[3]);
        await AddOtherMemberSession(candidates[10]);

        using var response = await member.PostAsJsonAsync("/api/pt/schedule/preview", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = (await response.Content.ReadFromJsonAsync<PTBookingPreview>())!;
        Assert.Equal(10, preview.Sessions.Count);
        Assert.Equal(candidates[3], Assert.Single(preview.Skipped));
        Assert.Equal(candidates[11], preview.Sessions.Last());
    }
}
