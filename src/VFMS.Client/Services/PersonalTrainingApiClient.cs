using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using VFMS.Client.Auth;
using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;

namespace VFMS.Client.Services;

public sealed class PersonalTrainingApiClient(HttpClient http, AuthSession session) : IDisposable
{
    public string? AvatarSrc(string? path) => AssetUrls.Resolve(http.BaseAddress!, path);

    public Task<PTWeeklySlot[]> WeeklyTemplateAsync(string trainer) =>
        Send<PTWeeklySlot[]>(HttpMethod.Get, $"trainers/{Uri.EscapeDataString(trainer)}/weekly-template", anonymous: true);
    public Task<PTSlotInput[]> AvailabilityAsync() => Send<PTSlotInput[]>(HttpMethod.Get, "availability");
    public Task<PTOperatingHours> OperatingHoursAsync() =>
        Send<PTOperatingHours>(HttpMethod.Get, "availability/operating-hours");
    public Task<bool> PublishAsync(PTPublishRequest request) => Send<bool>(HttpMethod.Put, "availability", request);

    public Task<PTPackageResponse[]> ManagerPackagesAsync() => Send<PTPackageResponse[]>(HttpMethod.Get, "manager/packages");
    public Task<bool> SetPackageSaleStatusAsync(int id, bool isActive) =>
        Send<bool>(HttpMethod.Patch, $"manager/packages/{id}/status", new PTPackageStatusRequest(isActive));
    public Task<PTPackageDeleteResponse> DeletePackageAsync(int id) =>
        Send<PTPackageDeleteResponse>(HttpMethod.Delete, $"manager/packages/{id}");
    public Task<PTPackageResponse> SavePackageAsync(int? id, PTPackageRequest request) =>
        id is { } package ? Send<PTPackageResponse>(HttpMethod.Put, $"manager/packages/{package}", request)
            : Send<PTPackageResponse>(HttpMethod.Post, "manager/packages", request);

    public Task<PTBookingPreview> PreviewAsync(PTBookingRequest request) =>
        Send<PTBookingPreview>(HttpMethod.Post, "schedule/preview", request);
    public Task<PTWeeklySlot[]> BookingSlotsAsync(PTBookingSlotsRequest request) =>
        Send<PTWeeklySlot[]>(HttpMethod.Post, "schedule/booking-slots", request);
    public Task<PTCheckoutResponse> HoldAsync(PTBookingRequest request) =>
        Send<PTCheckoutResponse>(HttpMethod.Post, "purchases", request);
    public Task<PTCheckoutResponse> StartPaymentAsync(string order, PTPaymentRequest request) =>
        Send<PTCheckoutResponse>(HttpMethod.Post, $"purchases/{Uri.EscapeDataString(order)}/payment", request);
    public Task<PTCheckoutResponse> ConfirmCashAsync(string order, PTCashConfirmationRequest request, CancellationToken ct) =>
        Send<PTCheckoutResponse>(HttpMethod.Post, $"purchases/{Uri.EscapeDataString(order)}/cash-confirmation", request, ct: ct);
    public Task<PTCheckoutResponse> CheckoutAsync(string order, CancellationToken ct = default) =>
        Send<PTCheckoutResponse>(HttpMethod.Get, $"purchases/{Uri.EscapeDataString(order)}", ct: ct);

    public Task<PTContractResponse[]> ContractsAsync(int? id = null) =>
        Send<PTContractResponse[]>(HttpMethod.Get, id is { } contract ? $"contracts/{contract}" : "contracts");

    // The detail endpoint is shared by both sides. Only open the controls for the signed-in user's side.
    public async Task<PTContractResponse> ContractAsync(int id, bool asTrainer)
    {
        var contract = (await ContractsAsync(id)).SingleOrDefault();
        var actor = (await session.GetAuthenticationStateAsync()).User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (contract is null || actor is null || (asTrainer ? contract.TrainerId : contract.MemberId) != actor)
            throw new AuthApiException("Không tìm thấy hợp đồng PT.", HttpStatusCode.NotFound);
        return contract;
    }

    public Task<PagedResponse<PTAssignedMember>> AssignedPageAsync(string search, bool historical, int page) =>
        Send<PagedResponse<PTAssignedMember>>(HttpMethod.Get,
            $"assigned-members/page?search={Uri.EscapeDataString(search)}&historical={(historical ? "true" : "false")}&page={page}");
    public Task<PagedResponse<PTContractResponse>> ContractPageAsync(int page, string? trainerId, bool? completed = null) =>
        Send<PagedResponse<PTContractResponse>>(HttpMethod.Get,
            $"contracts/page?page={page}" + (trainerId is null ? "" : $"&trainerId={Uri.EscapeDataString(trainerId)}") +
            (completed is { } done ? $"&completed={(done ? "true" : "false")}" : ""));
    public Task<PTTeachingSlot[]> TeachingScheduleAsync(DateOnly monday, CancellationToken ct = default) =>
        Send<PTTeachingSlot[]>(HttpMethod.Get, $"teaching-schedule?from={monday:yyyy-MM-dd}", ct: ct);
    public Task<MemberTrainingSlot[]> MemberScheduleAsync(DateOnly monday, CancellationToken ct = default) =>
        Send<MemberTrainingSlot[]>(HttpMethod.Get, $"member-schedule?from={monday:yyyy-MM-dd}", ct: ct);
    public Task<PTRescheduleSlot[]> RescheduleOptionsAsync(int id, DateOnly from) =>
        Send<PTRescheduleSlot[]>(HttpMethod.Get, $"sessions/{id}/reschedule-options?from={from:yyyy-MM-dd}");
    public Task<PTSessionResponse> RequestRescheduleAsync(int id, PTRescheduleRequest request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/reschedule-request", request);
    public Task<PTSessionResponse> DecideRescheduleAsync(int id, PTRescheduleDecision request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/reschedule-request/decision", request);
    public Task<PTSessionResponse> ProposeAsync(int id, PTProposalRequest request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/proposal", request);
    public Task<PTSessionResponse> ProposeMakeUpAsync(int id, PTMakeUpRequest request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/make-up", request);
    public Task<PTSessionResponse> DecideMakeUpRequestAsync(int id, PTProposalDecision request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/make-up/decision", request);
    public Task<PTSessionResponse> RequestCancellationAsync(int id) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/cancellation-request");
    public Task<PTSessionResponse> DecideProposalAsync(int id, PTProposalDecision request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/proposal/decision", request);
    public Task<PTSessionResponse> TeachingSessionAsync(int contractId, int sessionId) =>
        Send<PTSessionResponse>(HttpMethod.Get, $"contracts/{contractId}/teaching-sessions/{sessionId}");
    public Task<PTSessionResponse> AttendanceAsync(int id, bool attended) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/attendance", attended);
    public Task<PTSessionResponse> ReportTrainerAbsenceAsync(int id, PTTrainerAbsenceReportRequest request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"sessions/{id}/trainer-absence", request);
    public Task<PagedResponse<PTAttendanceDispute>> AttendanceDisputesAsync(bool processed, int page) =>
        Send<PagedResponse<PTAttendanceDispute>>(HttpMethod.Get,
            $"manager/attendance-disputes?processed={(processed ? "true" : "false")}&page={page}");
    public Task<IReadOnlyList<PTDisputeCheckIn>> DisputeCheckInsAsync(int id) =>
        Send<IReadOnlyList<PTDisputeCheckIn>>(HttpMethod.Get, $"manager/attendance-disputes/{id}/check-ins");
    public Task<PTSessionResponse> DecideDisputeAsync(int id, PTAttendanceDisputeDecision request) =>
        Send<PTSessionResponse>(HttpMethod.Post, $"manager/attendance-disputes/{id}/decision", request);
    public Task<PTSessionResponse> NoteAsync(int id, PTNoteRequest request) =>
        Send<PTSessionResponse>(HttpMethod.Put, $"sessions/{id}/note", request);
    public Task<int> ReviewAsync(int id, PTReviewRequest request) =>
        Send<int>(HttpMethod.Post, $"contracts/{id}/review", request);

    public Task<PagedResponse<PTFreezeResponse>> ManagerFreezePageAsync(bool processed, int page) =>
        Send<PagedResponse<PTFreezeResponse>>(HttpMethod.Get,
            $"manager/freezes/page?processed={(processed ? "true" : "false")}&page={page}");
    public Task<PagedResponse<PTFreezeResponse>> MemberFreezePageAsync(int contract, int page) =>
        Send<PagedResponse<PTFreezeResponse>>(HttpMethod.Get, $"contracts/{contract}/freezes?page={page}");
    public Task<PTFreezeResponse> RequestFreezeAsync(int id, PTFreezeRequest request) =>
        Send<PTFreezeResponse>(HttpMethod.Post, $"contracts/{id}/freezes", request);
    public async Task<MembershipFreezeDocumentDownload> DownloadFreezeDocumentAsync(int id, CancellationToken ct = default)
    {
        var token = await session.GetAccessTokenAsync()
            ?? throw new AuthApiException("Vui lòng đăng nhập để tiếp tục.", HttpStatusCode.Unauthorized);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/pt/freezes/{id}/document");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await AuthApiClient.SendAsync(http, request, async (response, readCt) => new MembershipFreezeDocumentDownload(
            await response.Content.ReadAsByteArrayAsync(readCt),
            (response.Content.Headers.ContentDisposition?.FileNameStar ??
                response.Content.Headers.ContentDisposition?.FileName ?? "document").Trim('"'),
            response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream"), ct);
    }
    public Task<PTFreezeProposal> PreviewFreezeRequestAsync(int id, PTFreezeRequest request) =>
        Send<PTFreezeProposal>(HttpMethod.Post, $"contracts/{id}/freezes/preview", request);
    public Task<PTFreezeProposal> FreezeSlotsAsync(int id) =>
        Send<PTFreezeProposal>(HttpMethod.Get, $"freezes/{id}/slots");
    public Task<PTFreezeResponse> ChangeFreezeSlotsAsync(int id, PTFreezeSlotChange request) =>
        Send<PTFreezeResponse>(HttpMethod.Put, $"freezes/{id}/slots", request);
    public Task<PTFreezeResponse> WithdrawFreezeAsync(int id) =>
        Send<PTFreezeResponse>(HttpMethod.Post, $"freezes/{id}/withdraw");
    public Task<PTRescheduleSlot[]> FreezeSlotOptionsAsync(int contract, PTFreezeSlotOptionsRequest request) =>
        Send<PTRescheduleSlot[]>(HttpMethod.Post, $"contracts/{contract}/freeze-slot-options", request);
    public Task<PTWithdrawPreview> PreviewWithdrawAsync(int id) =>
        Send<PTWithdrawPreview>(HttpMethod.Get, $"freezes/{id}/withdraw-preview");
    public Task<PTFreezeChangePreview> PreviewFreezeChangeAsync(int id) =>
        Send<PTFreezeChangePreview>(HttpMethod.Get, $"manager/freezes/{id}/change-preview");
    public Task<PTFreezeResponse> DecideFreezeChangeAsync(int id, PTFreezeDecision request) =>
        Send<PTFreezeResponse>(HttpMethod.Post, $"manager/freezes/{id}/change-decision", request);
    public Task<PTFreezePreview> PreviewFreezeAsync(int id) =>
        Send<PTFreezePreview>(HttpMethod.Get, $"manager/freezes/{id}/preview");
    public Task<PTFreezeResponse> DecideFreezeAsync(int id, PTFreezeDecision request) =>
        Send<PTFreezeResponse>(HttpMethod.Post, $"manager/freezes/{id}/decision", request);
    public Task<PTEarlyResumePreview> PreviewResumeAsync(int id, PTEarlyResumeRequest request) =>
        Send<PTEarlyResumePreview>(HttpMethod.Post, $"freezes/{id}/early-resume/preview", request);
    public Task<PTContractResponse> ConfirmResumeAsync(int id, PTEarlyResumeConfirmation request) =>
        Send<PTContractResponse>(HttpMethod.Post, $"freezes/{id}/early-resume/confirm", request);

    private async Task<T> Send<T>(HttpMethod method, string route, object? body = null, bool anonymous = false,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(method, $"api/pt/{route}");
        if (!anonymous)
        {
            var token = await session.GetAccessTokenAsync()
                ?? throw new AuthApiException("Vui lòng đăng nhập để tiếp tục.", HttpStatusCode.Unauthorized);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType());

        return await AuthApiClient.SendAsync<T>(http, request, ct);
    }

    public void Dispose() => http.Dispose();
}
