using System.Net.Http.Json;
using VFMS.Contracts.PersonalTraining;

namespace VFMS.IntegrationTests;

/// <summary>
/// A freeze is submitted only with the preview token of the same request (PT_FREEZE_PREVIEW_REQUIRED),
/// so tests preview first, the same way the member app does.
/// </summary>
internal static class PTFreezeSubmit
{
    public static async Task<HttpResponseMessage> SubmitFreezeAsync(this HttpClient member, string freezePath, PTFreezeRequest request)
    {
        var preview = await member.PostAsJsonAsync($"{freezePath}/preview", request);
        if (!preview.IsSuccessStatusCode)
            return preview;
        var proposal = await preview.Content.ReadFromJsonAsync<PTFreezeProposal>();
        preview.Dispose();
        return await member.PostAsJsonAsync(freezePath, request with { PreviewToken = proposal?.PreviewToken });
    }
}
