using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Forms;
using VFMS.Client.Auth;
using VFMS.Contracts.Common;
using VFMS.Contracts.Equipment;
using VFMS.Contracts.Operations;
using VFMS.Contracts.Procurement;
using VFMS.Contracts.Supplements;

namespace VFMS.Client.Services;

/// <summary>
/// Equipment (UC-71..76), purchase proposals (UC-74/75), supplement products (UC-77/83) and orders (UC-78..82).
/// </summary>
public sealed class OperationsApiClient(HttpClient http, AuthSession session) : IDisposable
{
    private const string EquipmentPath = "api/equipment";
    private const string CategoriesPath = "api/equipment-categories";
    private const string IssuesPath = "api/equipment-issues";
    private const string ProposalsPath = "api/purchase-proposals";
    private const string ProductsPath = "api/supplement-products";
    private const string OrdersPath = "api/supplement-orders";
    private const string ImagesPath = "api/images";

    // ── Images (equipment and supplement photos) ─────────────────

    /// <summary>Uploads a PNG, JPEG or WebP image (at most 5 MB); the returned Url is what the record stores.</summary>
    public Task<UploadedImageResponse> UploadImageAsync(IBrowserFile file, CancellationToken ct = default)
    {
        var form = new MultipartFormDataContent();
        var stream = new StreamContent(file.OpenReadStream(UploadedImages.MaximumBytes, ct));
        stream.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrEmpty(file.ContentType) ? "application/octet-stream" : file.ContentType);
        form.Add(stream, "file", file.Name);
        return SendAsync<UploadedImageResponse>(HttpMethod.Post, ImagesPath, ct, form);
    }

    /// <summary>The address to show an image: uploaded images are served by the API, outside links are used as they are.</summary>
    public string? ImageSrc(string? url) =>
        UploadedImages.IsUploadedPath(url) ? new Uri(http.BaseAddress!, url!.TrimStart('/')).ToString() : url;

    /// <summary>The address that downloads the image file (uploaded images are sent as an attachment).</summary>
    public string? ImageDownloadHref(string? url) =>
        UploadedImages.IsUploadedPath(url) ? ImageSrc(url) + "?download=true" : url;

    // ── Equipment ────────────────────────────────────────────────
    public Task<PagedResponse<EquipmentResponse>> GetEquipmentAsync(EquipmentListRequest request, CancellationToken ct = default) =>
        SendAsync<PagedResponse<EquipmentResponse>>(HttpMethod.Get, WithQuery(EquipmentPath,
            ("search", request.Search), ("categoryId", Number(request.CategoryId)), ("status", request.Status),
            ("brand", request.Brand), ("sort", request.Sort),
            ("page", Number(request.Page)), ("pageSize", Number(request.PageSize))), ct);

    /// <summary>
    /// Every piece of equipment, page by page (the API returns at most 100 a page), for the equipment pickers, so a
    /// gym with more than 100 machines can still pick any of them.
    /// </summary>
    public async Task<List<EquipmentResponse>> GetAllEquipmentAsync(CancellationToken ct = default)
    {
        const int pageSize = 100;
        var all = new List<EquipmentResponse>();
        for (var page = 1; ; page++)
        {
            var result = await GetEquipmentAsync(new(null, null, null, page, pageSize), ct);
            all.AddRange(result.Items);
            if (result.Items.Count < pageSize || all.Count >= result.TotalCount || page >= 50)
                return all;
        }
    }

    /// <summary>UC-70: public, so it works signed out too.</summary>
    public async Task<GymDetailsResponse> GetGymDetailsAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/gym-details");
        return await AuthApiClient.SendAsync<GymDetailsResponse>(http, request, ct);
    }

    public Task<EquipmentIssueSummaryResponse> GetEquipmentIssueSummaryAsync(int id, CancellationToken ct = default) =>
        SendAsync<EquipmentIssueSummaryResponse>(HttpMethod.Get, $"{EquipmentPath}/{id}/issue-summary", ct);

    public Task<List<string>> GetEquipmentBrandsAsync(CancellationToken ct = default) =>
        SendAsync<List<string>>(HttpMethod.Get, $"{EquipmentPath}/brands", ct);

    public Task<EquipmentResponse> CreateEquipmentAsync(EquipmentRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentResponse>(HttpMethod.Post, EquipmentPath, ct, JsonContent.Create(request));

    public Task<EquipmentResponse> UpdateEquipmentAsync(int id, EquipmentRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentResponse>(HttpMethod.Put, $"{EquipmentPath}/{id}", ct, JsonContent.Create(request));

    public Task<EquipmentResponse> ChangeEquipmentStatusAsync(int id, EquipmentStatusRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentResponse>(HttpMethod.Patch, $"{EquipmentPath}/{id}/status", ct, JsonContent.Create(request));

    public Task<List<EquipmentCategoryResponse>> GetCategoriesAsync(CancellationToken ct = default) =>
        SendAsync<List<EquipmentCategoryResponse>>(HttpMethod.Get, CategoriesPath, ct);

    public Task<EquipmentCategoryResponse> CreateCategoryAsync(EquipmentCategoryRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentCategoryResponse>(HttpMethod.Post, CategoriesPath, ct, JsonContent.Create(request));

    public Task<EquipmentCategoryResponse> UpdateCategoryAsync(int id, EquipmentCategoryRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentCategoryResponse>(HttpMethod.Put, $"{CategoriesPath}/{id}", ct, JsonContent.Create(request));

    /// <summary>The API answers 204 with no body, which <see cref="AuthApiClient"/> cannot read, so this one is sent directly.</summary>
    public async Task DeleteCategoryAsync(int id, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{CategoriesPath}/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await session.GetAccessTokenAsync()
            ?? throw new AuthApiException("Vui lòng đăng nhập để tiếp tục.", HttpStatusCode.Unauthorized));
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, ct); }
        catch (HttpRequestException) { throw new AuthApiException("Không thể kết nối máy chủ. Vui lòng thử lại."); }
        using (response)
        {
            if (response.IsSuccessStatusCode) return;
            string? code = null;
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                code = document.RootElement.TryGetProperty("errorCode", out var value) ? value.GetString()
                    : document.RootElement.TryGetProperty("code", out var problem) ? problem.GetString() : null;
            }
            catch (System.Text.Json.JsonException) { }
            throw new AuthApiException(OperationsText.ErrorMessage(code) ?? "Không thể xóa danh mục. Vui lòng thử lại.", response.StatusCode, null, code);
        }
    }

    // ── Equipment issues ─────────────────────────────────────────
    public Task<EquipmentIssueResponse> ReportIssueAsync(ReportEquipmentIssueRequest request, CancellationToken ct = default) =>
        SendAsync<EquipmentIssueResponse>(HttpMethod.Post, IssuesPath, ct, JsonContent.Create(request));

    public Task<PagedResponse<EquipmentIssueResponse>> GetIssuesAsync(EquipmentIssueListRequest request, bool mine = false, CancellationToken ct = default) =>
        SendAsync<PagedResponse<EquipmentIssueResponse>>(HttpMethod.Get, WithQuery(mine ? $"{IssuesPath}/mine" : IssuesPath,
            ("status", request.Status), ("equipmentId", Number(request.EquipmentId)),
            ("search", request.Search), ("sort", request.Sort),
            ("page", Number(request.Page)), ("pageSize", Number(request.PageSize))), ct);

    /// <summary>
    /// Runs an issue action, always with a note. Staff: resolve, escalate. Manager: repair/confirm-safe, repair/dispose.
    /// </summary>
    public Task<EquipmentIssueResponse> IssueActionAsync(int id, string action, string? note, CancellationToken ct = default) =>
        SendAsync<EquipmentIssueResponse>(HttpMethod.Post, $"{IssuesPath}/{id}/{action}", ct,
            note is null ? null : JsonContent.Create(new EquipmentIssueActionRequest(note)));

    // ── Purchase proposals ───────────────────────────────────────
    // ── Counts per status (work board filters) ───────────────────
    public Task<StatusCountsResponse> GetIssueCountsAsync(CancellationToken ct = default) =>
        SendAsync<StatusCountsResponse>(HttpMethod.Get, $"{IssuesPath}/counts", ct);

    public Task<StatusCountsResponse> GetOrderCountsAsync(CancellationToken ct = default) =>
        SendAsync<StatusCountsResponse>(HttpMethod.Get, $"{OrdersPath}/counts", ct);

    /// <summary>The Staff member's own proposals (<paramref name="mine"/>) or the Manager's sent proposals.</summary>
    public Task<StatusCountsResponse> GetProposalCountsAsync(bool mine, CancellationToken ct = default) =>
        SendAsync<StatusCountsResponse>(HttpMethod.Get, mine ? $"{ProposalsPath}/mine/counts" : $"{ProposalsPath}/counts", ct);

    public Task<PagedResponse<PurchaseProposalResponse>> GetProposalsAsync(PurchaseProposalListRequest request, bool mine, CancellationToken ct = default) =>
        SendAsync<PagedResponse<PurchaseProposalResponse>>(HttpMethod.Get, WithQuery(mine ? $"{ProposalsPath}/mine" : ProposalsPath,
            ("status", request.Status), ("search", request.Search),
            ("page", Number(request.Page)), ("pageSize", Number(request.PageSize))), ct);

    public Task<PurchaseProposalResponse> CreateProposalAsync(PurchaseProposalRequest request, CancellationToken ct = default) =>
        SendAsync<PurchaseProposalResponse>(HttpMethod.Post, ProposalsPath, ct, JsonContent.Create(request));

    public Task<PurchaseProposalResponse> UpdateProposalAsync(int id, PurchaseProposalRequest request, CancellationToken ct = default) =>
        SendAsync<PurchaseProposalResponse>(HttpMethod.Put, $"{ProposalsPath}/{id}", ct, JsonContent.Create(request));

    /// <summary>Staff: submit. Manager: approve, reject, request-revision (with a note), complete (no body).</summary>
    /// <summary>Marks an approved proposal as purchased with the real unit price of each item.</summary>
    public Task<PurchaseProposalResponse> CompleteProposalAsync(int id, PurchaseProposalCompleteRequest request, CancellationToken ct = default) =>
        SendAsync<PurchaseProposalResponse>(HttpMethod.Post, $"{ProposalsPath}/{id}/complete", ct, JsonContent.Create(request));

    public Task<PurchaseProposalResponse> ProposalActionAsync(int id, string action, string? note = null, CancellationToken ct = default) =>
        SendAsync<PurchaseProposalResponse>(HttpMethod.Post, $"{ProposalsPath}/{id}/{action}", ct,
            action is "approve" or "reject" or "request-revision" ? JsonContent.Create(new PurchaseProposalReviewRequest(note)) : null);

    // ── Supplement products ──────────────────────────────────────
    public Task<PagedResponse<SupplementProductResponse>> GetProductsAsync(SupplementProductListRequest request, bool manage, CancellationToken ct = default) =>
        SendAsync<PagedResponse<SupplementProductResponse>>(HttpMethod.Get, WithQuery(manage ? $"{ProductsPath}/manage" : ProductsPath,
            ("search", request.Search), ("category", request.Category), ("status", request.Status),
            ("brand", request.Brand), ("minPrice", Number(request.MinPrice)), ("maxPrice", Number(request.MaxPrice)),
            ("sort", request.Sort), ("lowStock", request.LowStock ? "true" : null),
            ("page", Number(request.Page)), ("pageSize", Number(request.PageSize))), ct);

    /// <summary>Restock (Add), stock count (Set) or StopTracking (Manager).</summary>
    public Task<SupplementProductResponse> AdjustProductStockAsync(int id, SupplementStockRequest request, CancellationToken ct = default) =>
        SendAsync<SupplementProductResponse>(HttpMethod.Post, $"{ProductsPath}/{id}/stock", ct, JsonContent.Create(request));

    /// <summary>One product as the store sees it; throws with 404 when it is Inactive or gone.</summary>
    public Task<SupplementProductResponse> GetProductAsync(int id, CancellationToken ct = default) =>
        SendAsync<SupplementProductResponse>(HttpMethod.Get, $"{ProductsPath}/{id}", ct);

    public Task<List<string>> GetProductCategoriesAsync(CancellationToken ct = default) =>
        SendAsync<List<string>>(HttpMethod.Get, $"{ProductsPath}/categories", ct);

    /// <summary>Brands in use: all of them for the Manager, only brands on sale for the store.</summary>
    public Task<List<string>> GetProductBrandsAsync(CancellationToken ct = default) =>
        SendAsync<List<string>>(HttpMethod.Get, $"{ProductsPath}/brands", ct);

    public Task<SupplementProductResponse> CreateProductAsync(SupplementProductRequest request, CancellationToken ct = default) =>
        SendAsync<SupplementProductResponse>(HttpMethod.Post, ProductsPath, ct, JsonContent.Create(request));

    public Task<SupplementProductResponse> UpdateProductAsync(int id, SupplementProductRequest request, CancellationToken ct = default) =>
        SendAsync<SupplementProductResponse>(HttpMethod.Put, $"{ProductsPath}/{id}", ct, JsonContent.Create(request));

    public Task<SupplementProductResponse> ChangeProductStatusAsync(int id, string status, CancellationToken ct = default) =>
        SendAsync<SupplementProductResponse>(HttpMethod.Patch, $"{ProductsPath}/{id}/status", ct,
            JsonContent.Create(new SupplementProductStatusRequest(status)));

    // ── Supplement orders ────────────────────────────────────────
    public Task<SupplementOrderResponse> PlaceOrderAsync(PlaceSupplementOrderRequest request, CancellationToken ct = default) =>
        SendAsync<SupplementOrderResponse>(HttpMethod.Post, OrdersPath, ct, JsonContent.Create(request));

    public Task<PagedResponse<SupplementOrderResponse>> GetOrdersAsync(SupplementOrderListRequest request, bool mine, CancellationToken ct = default) =>
        SendAsync<PagedResponse<SupplementOrderResponse>>(HttpMethod.Get, WithQuery(mine ? $"{OrdersPath}/mine" : OrdersPath,
            ("status", request.Status), ("from", Date(request.From)), ("to", Date(request.To)),
            ("fulfillmentType", request.FulfillmentType), ("search", request.Search),
            ("page", Number(request.Page)), ("pageSize", Number(request.PageSize))), ct);

    public Task<PagedResponse<SupplementOrderResponse>> GetOngoingOrdersAsync(int page, int pageSize, CancellationToken ct = default) =>
        SendAsync<PagedResponse<SupplementOrderResponse>>(HttpMethod.Get, WithQuery($"{OrdersPath}/mine/ongoing",
            ("page", Number(page)), ("pageSize", Number(pageSize))), ct);

    /// <summary>Customer: cancel. Staff/Manager: process, ready-for-pickup, out-for-delivery (with courier), complete.</summary>
    public Task<SupplementOrderResponse> OrderActionAsync(int id, string action, SupplementOutForDeliveryRequest? delivery = null, CancellationToken ct = default) =>
        SendAsync<SupplementOrderResponse>(HttpMethod.Post, $"{OrdersPath}/{id}/{action}", ct,
            delivery is null ? null : JsonContent.Create(delivery));

    /// <summary>Staff/Manager: cancel an unfinished order with a reason; the stock is returned.</summary>
    public Task<SupplementOrderResponse> StaffCancelOrderAsync(int id, string reason, CancellationToken ct = default) =>
        SendAsync<SupplementOrderResponse>(HttpMethod.Post, $"{OrdersPath}/{id}/staff-cancel", ct,
            JsonContent.Create(new SupplementOrderCancelRequest(reason)));

    // ── Plumbing ─────────────────────────────────────────────────
    private static string? Date(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string? Number(int? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string? Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string WithQuery(string path, params (string Name, string? Value)[] parameters)
    {
        var query = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!.Trim())}");
        return $"{path}?{string.Join('&', query)}";
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, CancellationToken cancellationToken, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        var token = await session.GetAccessTokenAsync()
            ?? throw new AuthApiException("Vui lòng đăng nhập để tiếp tục.", HttpStatusCode.Unauthorized);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            return await AuthApiClient.SendAsync<T>(http, request, cancellationToken);
        }
        catch (AuthApiException error) when (error.ErrorCode is { } code && OperationsText.ErrorMessage(code) is { } message)
        {
            throw new AuthApiException(message, error.StatusCode, error.Errors, code);
        }
    }

    public void Dispose() => http.Dispose();
}
