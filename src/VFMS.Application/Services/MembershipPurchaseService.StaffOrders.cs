using VFMS.Application.Interfaces;
using VFMS.Contracts.Common;
using VFMS.Contracts.Memberships;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

public sealed partial class MembershipPurchaseService
{
    public async Task<Result<StaffPackageOrderPage>> ListStaffOrdersAsync(
        string staffId, StaffPackageOrderQuery query, CancellationToken ct)
    {
        var staff = (await repository.LoadCheckoutUsersAsync(staffId, [], ct)).SingleOrDefault();
        if (!IsActive(staff) || !(HasRole(staff!, UserRole.Staff) || HasRole(staff!, UserRole.Manager)))
            return Result<StaffPackageOrderPage>.Failure(
                "Cần quyền lễ tân hoặc quản lý.", "STAFF_PACKAGE_ORDERS_FORBIDDEN", 403);

        if (query.From > query.To)
            return InvalidOrderFilter("Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.");

        var search = query.Search?.Trim();
        var withoutMethod = string.Equals(query.Method?.Trim(), StaffPackageOrderQuery.UnselectedMethod, StringComparison.OrdinalIgnoreCase);
        var withoutPayment = string.Equals(query.PaymentStatus?.Trim(), StaffPackageOrderQuery.UnrecordedPayment, StringComparison.OrdinalIgnoreCase);
        var lockerOnly = string.Equals(query.ServiceType?.Trim(), StaffPackageOrderQuery.LockerService, StringComparison.OrdinalIgnoreCase);
        ComponentType? serviceType = null;
        if (search is { Length: > 100 } || query.Page < 1 || query.PageSize is < 1 or > 100 ||
            (long)(query.Page - 1) * query.PageSize > int.MaxValue ||
            query.ReviewStatus is not (null or "" or "Pending" or "Resolved") ||
            !TryOrderFilter<OrderStatus>(query.Status, out var status) ||
            (!lockerOnly && !TryOrderFilter<ComponentType>(query.ServiceType, out serviceType)) ||
            !TryOrderFilter<PaymentMethod>(withoutMethod ? null : query.Method, out var method) ||
            !TryOrderFilter<PaymentStatus>(withoutPayment ? null : query.PaymentStatus, out var paymentStatus))
            return InvalidOrderFilter("Bộ lọc đơn gói tập không hợp lệ.");

        var fromUtc = query.From is { } from && from > DateOnly.MinValue ? StartOfGymDayUtc(from) : (DateTime?)null;
        var beforeUtc = query.To is { } to && to < DateOnly.MaxValue ? StartOfGymDayUtc(to.AddDays(1)) : (DateTime?)null;
        var filter = new StaffPackageOrderFilter(string.IsNullOrEmpty(search) ? null : search, status, serviceType, method,
            paymentStatus, withoutMethod, withoutPayment, fromUtc, beforeUtc, query.Page, query.PageSize,
            LockerOnly: lockerOnly, ReviewStatus: query.ReviewStatus, IncludeReviews: true,
            CanResolve: HasRole(staff!, UserRole.Staff));
        var orders = await repository.ListStaffOrdersAsync(staff!.GymId, filter, clock.GetUtcNow().UtcDateTime, ct);
        return Result<StaffPackageOrderPage>.Success(orders);
    }

    public Task<Result<ResolveTransferResponse>> ResolveTransferAsync(string staffId, string orderNumber, int reviewId,
        ResolveTransferRequest request, string? ipAddress, CancellationToken ct) =>
        repository.ExecuteInSerializableTransactionAsync(async () =>
        {
            var staff = (await repository.LoadCheckoutUsersAsync(staffId, [], ct)).SingleOrDefault();
            if (!IsActive(staff) || !HasRole(staff!, UserRole.Staff))
                return Result<ResolveTransferResponse>.Failure(
                    "Cần quyền nhân viên lễ tân.", "TRANSFER_REVIEW_FORBIDDEN", 403);

            var note = request.Note?.Trim();
            if (!request.Confirmed || string.IsNullOrWhiteSpace(note) || note.Length > ResolveTransferRequest.MaxNoteLength)
                return Result<ResolveTransferResponse>.Failure(
                    $"Nhập ghi chú tối đa {ResolveTransferRequest.MaxNoteLength} ký tự và xác nhận đã giải quyết với khách hàng.",
                    "TRANSFER_REVIEW_INVALID", 400);

            var review = await repository.LockTransferReviewAsync(staff!.GymId, orderNumber, reviewId, ct);
            if (review is null)
                return Result<ResolveTransferResponse>.Failure(
                    "Không tìm thấy giao dịch trong đơn này.", "TRANSFER_REVIEW_NOT_FOUND", 404);
            if (review.ResolvedAt is not null)
                return Result<ResolveTransferResponse>.Failure(
                    "Giao dịch đã được xử lý. Danh sách đã được cập nhật.", "TRANSFER_ALREADY_RESOLVED", 409);

            var now = clock.GetUtcNow();
            review.ResolvedAt = now.UtcDateTime;
            review.ResolvedByUserId = staffId;
            review.ResolutionNote = note;
            await repository.CloseTransferFlagAsync(review, ct);
            var audit = AuditedWriter.Audit(staffId, AuditActionType.Update, nameof(TransferReview), ipAddress,
                oldValue: "Pending", newValue: "Resolved");
            audit.EntityId = review.Id;
            audit.OccurredAt = now.UtcDateTime;
            repository.Add(audit);
            repository.Add(new Notification
            {
                RecipientUserId = review.Order.PurchaserUserId, SenderUserId = staffId,
                NotificationType = "Payment", Title = "Giao dịch đã được xử lý",
                Message = $"Lễ tân đã xác nhận xử lý khoản chuyển {review.Amount:N0} VND của đơn {review.Order.OrderNumber}. " +
                    "Nếu cần hỗ trợ thêm, vui lòng liên hệ phòng tập.",
                EntityType = nameof(Order), EntityId = review.OrderId, NotifiedAt = now.UtcDateTime
            });
            await repository.SaveChangesAsync(ct);
            return Result<ResolveTransferResponse>.Success(new(review.Id, now));
        }, ct);

    private static bool TryOrderFilter<T>(string? input, out T? value) where T : struct, Enum
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input)) return true;
        if (!Enum.TryParse<T>(input, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) return false;
        value = parsed;
        return true;
    }

    private static DateTime StartOfGymDayUtc(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - VietnamOffset;

    private static Result<StaffPackageOrderPage> InvalidOrderFilter(string message) =>
        Result<StaffPackageOrderPage>.Failure(message, "STAFF_PACKAGE_ORDER_FILTER_INVALID");
}
