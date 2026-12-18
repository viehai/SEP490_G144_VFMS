using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public async Task PTMultiSlotPurchaseKeepsEverySelectedSlotThroughPreviewAndPayment(int slotsPerWeek)
    {
        var request = await PreparePTCheckout(credits: slotsPerWeek * 2);
        using var member = Client("member", "Member");
        var template = (await member.GetFromJsonAsync<PTWeeklySlot[]>("/api/pt/trainers/buyer/weekly-template"))!;
        var chosen = template.OrderBy(s => ((int)s.DayOfWeek + 6) % 7).ThenBy(s => s.StartTime).Take(slotsPerWeek).ToArray();
        request = request with { TemplateIds = chosen.Select(s => s.TemplateId).ToArray() };

        using var optionsResponse = await member.PostAsJsonAsync("/api/pt/schedule/booking-slots",
            new PTBookingSlotsRequest(request.TrainerId, request.PackageId, request.StartDate, request.TemplateIds));
        Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
        var options = (await optionsResponse.Content.ReadFromJsonAsync<PTWeeklySlot[]>())!;
        Assert.All(options.Where(s => request.TemplateIds.Contains(s.TemplateId)), s => Assert.Null(s.BlockedReason));
        using var previewResponse = await member.PostAsJsonAsync("/api/pt/schedule/preview", request);
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = (await previewResponse.Content.ReadFromJsonAsync<PTBookingPreview>())!;
        Assert.Equal(slotsPerWeek * 2, preview.Sessions.Count);
        Assert.All(chosen, slot => Assert.Equal(2, preview.Sessions.Count(s => s.TemplateId == slot.TemplateId)));
        Assert.True(preview.Sessions.Count(s => s.Date == request.StartDate) > 1);
        Assert.Equal(preview.Sessions.OrderBy(s => s.Date).ThenBy(s => s.StartTime), preview.Sessions);
        using var hold = await member.PostAsJsonAsync("/api/pt/purchases", request);
        Assert.Equal(HttpStatusCode.Created, hold.StatusCode);
        var checkout = (await hold.Content.ReadFromJsonAsync<PTCheckoutResponse>())!;
        checkout = await IssueQr(member, checkout);
        var transferAt = new DateTimeOffset(checkout.ExpiresAt.ToUniversalTime()).AddMinutes(-14);
        _clock.Now = transferAt.AddSeconds(1);
        using var paid = await NotifyTransferAsync(checkout.VietQr!.TransferContent, checkout.AmountDue, 201, transferAt);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        var contract = Assert.Single((await member.GetFromJsonAsync<PTContractResponse[]>($"/api/pt/contracts/{checkout.ContractId}"))!);
        Assert.Equal(preview.Sessions.Select(s => (s.Date, s.StartTime, s.EndTime)),
            contract.Sessions.Select(s => (s.Date, s.StartTime, s.EndTime)));
        Assert.All(contract.Sessions, s => Assert.Equal("Scheduled", s.Status));
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        var purchase = await db.PTPurchases.SingleAsync(p => p.Id == checkout.ContractId);
        var pattern = JsonSerializer.Deserialize<SavedMultiSlotPattern>(purchase.WeeklyPatternJson!)!;
        Assert.Equal(slotsPerWeek, pattern.Slots.Length);
        Assert.True(pattern.Slots.Count(s => s.DayOfWeek == DayOfWeek.Monday) > 1);
    }

    [Fact]
    public async Task PTMultiSlotPurchaseRejectsDuplicateOrOverlappingTemplates()
    {
        var request = await PreparePTCheckout(credits: 4);
        using var member = Client("member", "Member");
        var slots = (await member.GetFromJsonAsync<PTWeeklySlot[]>("/api/pt/trainers/buyer/weekly-template"))!;
        var first = slots.Single(s => s.DayOfWeek == DayOfWeek.Monday && s.StartTime.Hour == 9);
        int overlapId;
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
            var overlap = new PTAvailability { PTUserId = "buyer", DayOfWeek = DayOfWeek.Monday, StartTime = new(9, 30) };
            db.PTAvailabilities.Add(overlap);
            await db.SaveChangesAsync();
            overlapId = overlap.Id;
        }
        foreach (var ids in new[] { new[] { first.TemplateId, first.TemplateId }, new[] { first.TemplateId, overlapId } })
        {
            using var response = await member.PostAsJsonAsync("/api/pt/schedule/preview", request with { TemplateIds = ids });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        var options = (await (await member.PostAsJsonAsync("/api/pt/schedule/booking-slots",
            new PTBookingSlotsRequest(request.TrainerId, request.PackageId, request.StartDate, [first.TemplateId])))
            .Content.ReadFromJsonAsync<PTWeeklySlot[]>())!;
        Assert.Equal("Trùng giờ với ca đã chọn", options.Single(s => s.TemplateId == overlapId).BlockedReason);
    }

    private sealed record SavedMultiSlotPattern(PTSlotInput[] Slots);
}
