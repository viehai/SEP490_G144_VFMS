using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using VFMS.Client.Components.Auth;
using VFMS.Client.Services;
using VFMS.Contracts.Common;
using VFMS.Contracts.Memberships;
using VFMS.Contracts.Memberships.Validators;

namespace VFMS.Client.Pages.Manager;

public partial class MembershipFreezeReviews : IDisposable
{
    [Inject] private MembershipPlanApiClient Api { get; set; } = default!;
    [Inject] private ToastService Toasts { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;

    private readonly CancellationTokenSource _lifetime = new();
    private const int PageSize = 10;
    private readonly RejectMembershipFreezeRequestValidator _rejectValidator = new();
    private PagedResponse<MembershipFreezeReviewSummaryResponse>? _page;
    private MembershipFreezeReviewDetailResponse? _detail;
    private (int Id, string Type)? _selection;
    private RejectForm _rejectForm = new();
    private ContractValidation<RejectMembershipFreezeRequest>? _rejectValidation;
    private ElementReference _detailHeading;
    private InputTextArea? _rejectReasonInput;
    private string _typeInput = "";
    private string _statusInput = "Pending";
    private string _searchInput = "";
    private DateOnly? _fromDateInput;
    private DateOnly? _toDateInput;
    private MembershipFreezeReviewListRequest _filters = new();
    private int _requestedPage = 1;
    private string? _queueError;
    private string? _filterError;
    private string? _detailError;
    private bool _loading;
    private bool _loadingDetail;
    private bool _working;
    private bool _focusDetail;
    private bool _focusRejectReason;
    private bool Busy => _loading || _loadingDetail || _working;

    protected override Task OnInitializedAsync() => LoadQueueCoreAsync(1);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusRejectReason)
        {
            _focusRejectReason = false;
            if (_detail is { CanReject: true } && _rejectReasonInput?.Element is { } input)
                await input.FocusAsync();
        }
        else if (_focusDetail)
        {
            _focusDetail = false;
            await _detailHeading.FocusAsync();
        }
    }

    private async Task LoadQueueCoreAsync(int page)
    {
        _loading = true;
        _queueError = null;
        _requestedPage = page;
        var ct = _lifetime.Token;
        try
        {
            var result = await Api.ListFreezeReviewsAsync(Query(page), ct);
            var lastPage = Math.Max(1, (int)Math.Ceiling((double)result.TotalCount / Math.Max(1, result.PageSize)));
            if (result.Page > lastPage)
            {
                _requestedPage = lastPage;
                result = await Api.ListFreezeReviewsAsync(Query(lastPage), ct);
            }
            if (!ct.IsCancellationRequested)
                _page = result;
        }
        catch (AuthApiException error)
        {
            if (!ct.IsCancellationRequested)
                _queueError = error.Message;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _loading = false;
        }
    }

    private Task ApplyFilterAsync()
    {
        if (Busy)
            return Task.CompletedTask;
        _filterError = null;
        if (_fromDateInput > _toDateInput)
        {
            _filterError = "Ngày kết thúc bộ lọc phải từ ngày bắt đầu trở đi.";
            return Task.CompletedTask;
        }

        CloseDetail();
        _filters = new()
        {
            Type = _typeInput,
            Status = _statusInput,
            Search = _searchInput,
            FromDate = _fromDateInput,
            ToDate = _toDateInput
        };
        return LoadQueueCoreAsync(1);
    }

    private MembershipFreezeReviewListRequest Query(int page) => new()
    {
        Type = _filters.Type,
        Status = _filters.Status,
        Search = _filters.Search,
        FromDate = _filters.FromDate,
        ToDate = _filters.ToDate,
        Page = page,
        PageSize = PageSize
    };

    private Task RetryQueueAsync() => Busy ? Task.CompletedTask : LoadQueueCoreAsync(_requestedPage);

    private Task LoadPageAsync(int page) => Busy ? Task.CompletedTask : LoadQueueCoreAsync(page);

    private Task SelectAsync(MembershipFreezeReviewSummaryResponse request)
    {
        if (Busy)
            return Task.CompletedTask;

        return LoadDetailCoreAsync(request.FreezeRequestId, request.RequestType, focus: true);
    }

    private async Task LoadDetailCoreAsync(int id, string type, bool focus)
    {
        _selection = (id, type);
        _loadingDetail = true;
        _detailError = null;
        _detail = null;
        var ct = _lifetime.Token;
        try
        {
            var detail = await Api.GetFreezeReviewAsync(id, type, ct);
            if (!ct.IsCancellationRequested)
            {
                _detail = detail;
                _rejectForm = new();
                _rejectValidation = null;
                _focusDetail = focus;
            }
        }
        catch (AuthApiException error)
        {
            if (!ct.IsCancellationRequested)
                _detailError = error.Message;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _loadingDetail = false;
        }
    }

    private Task RefreshDetailAsync() => Busy || _selection is not { } selection
        ? Task.CompletedTask : LoadDetailCoreAsync(selection.Id, selection.Type, focus: true);

    private Task ApproveAsync() => DecideAsync(approve: true);

    private Task RejectAsync() => DecideAsync(approve: false);

    private async Task DecideAsync(bool approve)
    {
        if (Busy || _detail is not { } detail || (approve ? !detail.CanApprove : !detail.CanReject))
            return;

        _working = true;
        var ct = _lifetime.Token;
        try
        {
            if (approve && !await JS.InvokeAsync<bool>("confirm", ct,
                    $"Duyệt {TypeLabel(detail.Request.RequestType).ToLowerInvariant()} #{detail.Request.FreezeRequestId} của {detail.Request.MemberName}?"))
                return;

            var result = approve
                ? await Api.ApproveFreezeReviewAsync(detail.Request.FreezeRequestId, detail.Request.RequestType, ct)
                : await Api.RejectFreezeReviewAsync(detail.Request.FreezeRequestId, detail.Request.RequestType, CreateRejectRequest(), ct);
            if (ct.IsCancellationRequested)
                return;

            _detail = result;
            _rejectForm = new();
            _rejectValidation = null;
            Toasts.Show(approve ? "Đã duyệt yêu cầu thành công." : "Đã từ chối yêu cầu và ghi nhận lý do.");
            _focusDetail = true;
            await LoadQueueCoreAsync(_requestedPage);
        }
        catch (AuthApiException error)
        {
            if (ct.IsCancellationRequested)
                return;

            Toasts.ShowError(error.Message);
            _rejectValidation?.ShowErrors(error.Errors);
            if (error.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound ||
                (approve && error.StatusCode == HttpStatusCode.BadRequest && error.Errors.Count == 0))
            {
                await LoadDetailCoreAsync(detail.Request.FreezeRequestId, detail.Request.RequestType, focus: false);
                await LoadQueueCoreAsync(_requestedPage);
            }
            else if (!approve && error.Errors.Count > 0)
                FocusRejectReason();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            _working = false;
        }
    }

    private RejectMembershipFreezeRequest CreateRejectRequest() => new(_rejectForm.Reason.Trim());

    private void FocusRejectReason() => _focusRejectReason = true;

    private void CloseDetail()
    {
        _detail = null;
        _selection = null;
        _detailError = null;
        _rejectValidation = null;
    }

    private static string TypeLabel(string type) => type == MembershipFreezeReviewTypes.EarlyUnfreeze
        ? "Kết thúc bảo lưu sớm" : "Bảo lưu";

    private static string Days(int? days) => days is { } count ? $"{count} ngày" : "Chưa xác định";

    private static DateOnly VietnamDate(DateTimeOffset timestamp) =>
        DateOnly.FromDateTime(timestamp.ToOffset(TimeSpan.FromHours(7)).DateTime);

    private static string IsoTimestamp(DateTimeOffset timestamp) => timestamp.ToString("O", CultureInfo.InvariantCulture);

    private static string DisplayTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " (UTC+7)";

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private sealed class RejectForm
    {
        public string Reason { get; set; } = "";
    }
}
