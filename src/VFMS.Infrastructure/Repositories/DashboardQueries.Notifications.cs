using Microsoft.EntityFrameworkCore;
using VFMS.Contracts.Common;
using VFMS.Contracts.Dashboards;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Infrastructure.Repositories;

public sealed partial class DashboardQueries
{
    public async Task<PagedResponse<DashboardNotice>> NotificationHistoryAsync(string user, DateTime since, int page, CancellationToken ct, string? category = null)
    {
        var rows = db.Notifications.Where(n => n.RecipientUserId == user && n.NotifiedAt >= since);
        rows = category switch
        {
            NotificationCategories.Bookings => rows.Where(n => NotificationCategories.BookingTypes.Contains(n.NotificationType)),
            NotificationCategories.Billing => rows.Where(n => NotificationCategories.BillingTypes.Contains(n.NotificationType)),
            NotificationCategories.System => rows.Where(n => !NotificationCategories.BookingTypes.Contains(n.NotificationType) &&
                !NotificationCategories.BillingTypes.Contains(n.NotificationType)),
            _ => rows
        };
        return new(page, 10, await rows.CountAsync(ct), await ReadNoticesAsync(rows, (page - 1) * 10, 10, ct));
    }

    // Resolve the recipient's side at read time, including notifications created before PTs could also learn.
    private Task<List<DashboardNotice>> ReadNoticesAsync(IQueryable<Notification> rows, int skip, int take, CancellationToken ct)
    {
        var page = rows.OrderByDescending(n => n.NotifiedAt).ThenByDescending(n => n.Id).Skip(skip).Take(take)
            .Select(n => new
            {
                Notice = n,
                ContractId = n.EntityType == nameof(PTPurchase) ? n.EntityId :
                    n.EntityType == nameof(PTSession) ? db.PTSessions.Where(s => s.Id == n.EntityId)
                        .Select(s => (int?)s.PTPurchaseId).FirstOrDefault() :
                    n.EntityType == nameof(PTFreeze) ? db.PTFreezes.Where(f => f.Id == n.EntityId)
                        .Select(f => (int?)f.PTPurchaseId).FirstOrDefault() : null
            });

        return (from item in page
                join purchase in db.PTPurchases on item.ContractId equals purchase.Id into matches
                from contract in matches.DefaultIfEmpty()
                let n = item.Notice
                let learner = contract != null && contract.MemberUserId == n.RecipientUserId
                let teacher = contract != null && contract.PTUserId == n.RecipientUserId
                // A transfer that could not be applied is on the expired order, outside VisibleContracts.
                let order = contract == null ? null : contract.Order
                let checkout = learner && n.EntityType == nameof(PTPurchase) && order != null &&
                    order.PurchaserUserId == n.RecipientUserId && order.OrderStatus == OrderStatus.Expired
                let yogaLearner = n.EntityType == nameof(YogaClass) &&
                        db.YogaBookings.Any(b => b.YogaClassId == n.EntityId && b.MemberUserId == n.RecipientUserId) ||
                    n.EntityType == nameof(YogaClassSchedule) && db.YogaClassSchedules.Any(s =>
                        s.Id == n.EntityId && s.YogaClass.Bookings.Any(b => b.MemberUserId == n.RecipientUserId))
                orderby n.NotifiedAt descending, n.Id descending
                select new DashboardNotice(n.Title, n.Message, n.NotifiedAt, n.IsRead, n.Id, n.EntityType, n.EntityId)
                {
                    TargetType = n.EntityType == nameof(Order) && db.TransferReviews.Any(r =>
                        r.OrderId == n.EntityId && r.Order.PurchaserUserId == n.RecipientUserId) ? DashboardNoticeTargets.OrderReview :
                        yogaLearner ? DashboardNoticeTargets.YogaLearner : checkout ? DashboardNoticeTargets.PTCheckout :
                        learner ? DashboardNoticeTargets.PTLearner : teacher ? DashboardNoticeTargets.PTTrainer : null,
                    ContractId = !checkout && (learner || teacher) ? item.ContractId : null,
                    PTOrderNumber = checkout ? order!.OrderNumber : null
                }).ToListAsync(ct);
    }

    public async Task<bool> MarkNotificationReadAsync(string user, int id, DateTime now, CancellationToken ct)
    {
        var row = db.Notifications.Where(n => n.Id == id && n.RecipientUserId == user);
        if (!await row.AnyAsync(ct)) return false;
        await row.Where(n => !n.IsRead).ExecuteUpdateAsync(update => update
            .SetProperty(n => n.IsRead, true).SetProperty(n => n.UpdatedAt, now), ct);
        return true;
    }

    public Task<int> MarkAllNotificationsReadAsync(string user, DateTime now, CancellationToken ct) =>
        db.Notifications.Where(n => n.RecipientUserId == user && !n.IsRead).ExecuteUpdateAsync(update => update
            .SetProperty(n => n.IsRead, true).SetProperty(n => n.UpdatedAt, now), ct);
}
