using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using VFMS.Contracts.Common;
using VFMS.Contracts.Dashboards;
using VFMS.Contracts.Memberships;
using VFMS.Contracts.PersonalTraining;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;
using VFMS.Infrastructure.Data;

namespace VFMS.IntegrationTests;

public sealed partial class MembershipPurchaseApiTests
{
    private const string ReviewNote = "Đã đối chiếu với khách tại quầy. Ghi chú riêng staff_only_9823.";
    private static string ResolveUrl(string number, int id) => $"{StaffPackageOrdersRoute}/{number}/transfers/{id}/resolve";

    [Fact]
    public async Task TransferReviewsCoverEveryExtraTransferWithoutChangingThePaidOrder()
    {
        using var buyer = Client("buyer", "Customer");
        using var staff = Client("staff", "Staff");
        using var manager = Client("manager", "Manager");
        var order = await CreateAsync(buyer, Purchase([new(_combo)]));
        using var paid = await NotifyAsync(order, 73001);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        foreach (var id in new[] { 73002, 73002, 73003 })
        {
            using var extra = await NotifyAsync(order, id);
            Assert.Equal(HttpStatusCode.Conflict, extra.StatusCode);
        }

        var page = await staff.GetFromJsonAsync<StaffPackageOrderPage>(
            StaffPackageOrdersRoute + "?reviewStatus=Pending&status=Paid&serviceType=YOGA&pageSize=1");
        Assert.Equal((1, 1), (page!.TotalCount, page.PendingReviewCount));
        var row = Assert.Single(page.Items);
        Assert.Equal(order.OrderNumber, row.OrderNumber);
        Assert.True(row.CanResolveTransfers);
        Assert.False(row.CanConfirmCash);
        Assert.Equal(["73002", "73003"], row.Transfers.Select(t => t.GatewayReference).Order());
        Assert.All(row.Transfers, item => Assert.Equal("ExtraTransfer", item.Reason));
        var route = ResolveUrl(order.OrderNumber, row.Transfers[0].Id);
        using var resolved = await staff.PostAsJsonAsync(route, new ResolveTransferRequest(true, $"  {ReviewNote}  "));
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        using var repeated = await staff.PostAsJsonAsync(route, new ResolveTransferRequest(true, "Ghi đè"));
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);

        Assert.Empty((await StaffOrdersAsync(staff, "?reviewStatus=Resolved")).Items);
        var partial = Assert.Single((await StaffOrdersAsync(manager, "?reviewStatus=Pending")).Items);
        Assert.False(partial.CanResolveTransfers);
        var done = Assert.Single(partial.Transfers, r => r.ResolvedAt != null);
        Assert.Equal(ReviewNote, done.Note);
        Assert.NotNull(done.ResolvedBy);
        var remaining = Assert.Single(partial.Transfers, r => r.ResolvedAt == null);
        using var last = await staff.PostAsJsonAsync(ResolveUrl(order.OrderNumber, remaining.Id),
            new ResolveTransferRequest(true, "Đã liên hệ khách và giải quyết giao dịch thứ hai."));
        Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        using var receivedAgain = await NotifyAsync(order, 73003);
        Assert.Empty((await StaffOrdersAsync(staff, "?reviewStatus=Pending")).Items);
        var final = Assert.Single((await StaffOrdersAsync(staff, "?reviewStatus=Resolved")).Items);
        Assert.Equal(("Paid", "Paid", row.InvoiceNumber, order.AmountDue),
            (final.Status, final.PaymentStatus, final.InvoiceNumber, final.AmountReceived!.Value));

        var detail = await TransactionDetailAsync(buyer, row.OrderId);
        Assert.Equal(2, detail.Transfers!.Count);
        Assert.All(detail.Transfers, r => Assert.NotNull(r.ResolvedAt));
        var json = await buyer.GetStringAsync($"{TransactionsRoute}/{row.OrderId}");
        Assert.DoesNotContain("staff_only_9823", json);
        Assert.DoesNotContain("resolvedBy", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("gatewayReference", json, StringComparison.OrdinalIgnoreCase);
        var inbox = (await buyer.GetFromJsonAsync<DashboardInbox>(NotificationsRoute))!;
        var notices = inbox.Recent.Where(n => n.Title == "Giao dịch đã được xử lý").ToArray();
        Assert.Equal(2, notices.Length);
        Assert.All(notices, n =>
        {
            Assert.Equal(DashboardNoticeTargets.OrderReview, n.TargetType);
            Assert.Equal(row.OrderId, n.EntityId);
            Assert.DoesNotContain("staff_only_9823", n.Message);
            Assert.DoesNotContain("hoàn tiền", n.Message, StringComparison.OrdinalIgnoreCase);
        });

        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        var payment = await db.PaymentTransactions.SingleAsync();
        Assert.Equal("73001", payment.GatewayTransactionReference);
        Assert.Null(payment.RefundStatus);
        Assert.Single(await db.Invoices.ToListAsync());
        Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.AuditEntity == nameof(TransferReview) && a.ActorUserId == "staff"));
    }

    [Fact]
    public async Task TransferReviewRejectsOtherGymsWrongOrdersInvalidNotesAndNonStaff()
    {
        using var buyer = Client("buyer", "Customer");
        using var staff = Client("staff", "Staff");
        using var manager = Client("manager", "Manager");
        using var outsider = Client("other-staff", "Staff");
        var order = await CreateAsync(buyer, Purchase([new(_basic)]));
        var other = await CreateAsync(buyer, Purchase([new(_basic)], MembershipPaymentMethods.Cash));
        using var invalid = await NotifyAsync(order, 73004, amount: 1, tamper: true);
        Assert.Empty((await StaffOrdersAsync(staff, "?reviewStatus=Pending")).Items);
        using var mismatch = await NotifyAsync(order, 73005, amount: 10_000);
        var row = Assert.Single((await StaffOrdersAsync(staff, "?reviewStatus=Pending")).Items);
        var item = Assert.Single(row.Transfers);
        Assert.Equal(("AmountMismatch", 10_000m), (item.Reason, item.Amount));
        var path = ResolveUrl(order.OrderNumber, item.Id);
        var valid = new ResolveTransferRequest(true, ReviewNote);
        Assert.Empty((await StaffOrdersAsync(outsider)).Items);
        Assert.False(Assert.Single((await StaffOrdersAsync(manager, "?method=Cash")).Items).CanConfirmCash);
        using var buyerAttempt = await buyer.PostAsJsonAsync(path, valid);
        using var managerAttempt = await manager.PostAsJsonAsync(path, valid);
        using var otherGymAttempt = await outsider.PostAsJsonAsync(path, valid);
        using var wrongOrderAttempt = await staff.PostAsJsonAsync(ResolveUrl(other.OrderNumber, item.Id), valid);
        using var invalidFilter = await staff.GetAsync(StaffPackageOrdersRoute + "?reviewStatus=Refunded");
        Assert.Equal(HttpStatusCode.Forbidden, buyerAttempt.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, managerAttempt.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherGymAttempt.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, wrongOrderAttempt.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidFilter.StatusCode);
        foreach (var bad in new[] { valid with { Confirmed = false }, valid with { Note = "   " },
                     valid with { Note = new string('x', ResolveTransferRequest.MaxNoteLength + 1) }, valid with { Note = null } })
        {
            using var failed = await staff.PostAsJsonAsync(path, bad);
            Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        }
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        Assert.Null((await db.TransferReviews.SingleAsync()).ResolvedAt);
        Assert.False(await db.Notifications.AnyAsync(n => n.Title == "Giao dịch đã được xử lý"));
        Assert.Empty(await db.Invoices.ToListAsync());
        Assert.Empty(await db.MemberMemberships.ToListAsync());
    }

    [Fact]
    public async Task TransferReviewForLateMembershipDoesNotBlockAnotherValidReferenceOrReopenOnReplay()
    {
        using var buyer = Client("buyer", "Customer");
        using var staff = Client("staff", "Staff");
        var order = await CreateAsync(buyer, Purchase([new(_basic)]));
        _clock.Now = order.ExpiresAt.AddMinutes(1);
        await RunJobAsync((s, ct) => s.ExpireOrdersAsync(ct));
        using var late = await NotifyAsync(order, 73006, at: _clock.Now);
        var row = Assert.Single((await StaffOrdersAsync(staff, "?status=Expired&reviewStatus=Pending")).Items);
        var transfer = Assert.Single(row.Transfers);
        Assert.Equal("LateTransfer", transfer.Reason);
        using var result = await staff.PostAsJsonAsync(ResolveUrl(row.OrderNumber, transfer.Id), new ResolveTransferRequest(true, ReviewNote));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        using var repeated = await NotifyAsync(order, 73006);
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        Assert.Equal("Expired", Assert.Single((await StaffOrdersAsync(staff)).Items).Status);
        using var onTime = await NotifyAsync(order, 73007);
        Assert.Equal(HttpStatusCode.OK, onTime.StatusCode);
        Assert.Equal("Paid", Assert.Single((await StaffOrdersAsync(staff, "?reviewStatus=Resolved")).Items).Status);
        Assert.Empty((await StaffOrdersAsync(staff, "?reviewStatus=Pending")).Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransferReviewFollowsOriginalPTOrderAndNeverRestoresItsSessions(bool paidFirst)
    {
        var request = await PreparePTCheckout();
        using var member = Client("member", "Member");
        using var staff = Client("staff", "Staff");
        using var buy = await member.PostAsJsonAsync("/api/pt/purchases", request);
        var checkout = await IssueQr(member, (await buy.Content.ReadFromJsonAsync<PTCheckoutResponse>())!);
        var time = new DateTimeOffset(checkout.ExpiresAt.ToUniversalTime()).AddMinutes(-14);
        _clock.Now = time.AddSeconds(1);
        using var first = await NotifyTransferAsync(checkout.VietQr!.TransferContent,
            paidFirst ? checkout.AmountDue : checkout.AmountDue - 100, 73008, time);
        Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
        if (paidFirst)
        {
            using var extra = await NotifyTransferAsync(checkout.VietQr.TransferContent, checkout.AmountDue, 73009, time);
            Assert.Equal(HttpStatusCode.OK, extra.StatusCode);
        }
        var original = Assert.Single((await StaffOrdersAsync(staff, "?serviceType=PT&reviewStatus=Pending")).Items);
        Assert.Equal(checkout.OrderNumber, original.OrderNumber);
        var review = Assert.Single(original.Transfers);
        Assert.Equal(paidFirst ? "ExtraTransfer" : "AmountMismatch", review.Reason);
        using var result = await staff.PostAsJsonAsync(ResolveUrl(checkout.OrderNumber, review.Id),
            new ResolveTransferRequest(true, ReviewNote));
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var updated = (await member.GetFromJsonAsync<PTCheckoutResponse>($"/api/pt/purchases/{checkout.OrderNumber}"))!;
        Assert.Equal(paidFirst ? "Paid" : "TransferResolved", updated.Status);
        Assert.Equal("Resolved", Assert.Single(updated.Refunds!).Status);
        Assert.Empty((await staff.GetFromJsonAsync<CheckoutRefundView[]>("/api/checkout-refunds/pending"))!);
        Assert.DoesNotContain("staff_only_9823", await member.GetStringAsync("/api/checkout-refunds/mine"));
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VfmsDbContext>();
        var contract = await db.PTPurchases.Include(c => c.Sessions).SingleAsync(c => c.Id == checkout.ContractId);
        if (paidFirst)
        {
            var notice = await db.Notifications.SingleAsync(n => n.EntityId == original.OrderId &&
                n.EntityType == nameof(Order) && n.Title == "Khoản chuyển thêm cần xác minh");
            Assert.Contains("Trạng thái đơn không thay đổi", notice.Message);
            Assert.DoesNotContain("chưa thể xác nhận đơn", notice.Message);
        }
        Assert.Equal(paidFirst ? PTPurchaseStatus.Active : PTPurchaseStatus.Expired, contract.Status);
        Assert.All(contract.Sessions, s => Assert.Equal(paidFirst ? PTSessionStatus.Scheduled : PTSessionStatus.Cancelled, s.SessionStatus));
        Assert.Equal(paidFirst ? 1 : 0, await db.Invoices.CountAsync());
        Assert.False(await db.PaymentTransactions.AnyAsync(p => p.PaymentStatus == PaymentStatus.Refunded || p.RefundMethod != null));
    }

    [SqlServerMigrationFact]
    public async Task TransferReviewSqlServerAllowsOnlyOneResolutionEvenWithConcurrentStaff()
    {
        await using var database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await _app.DisposeAsync();
        await StartApplicationAsync(database.ConnectionString);
        using var buyer = Client("buyer", "Customer");
        using var staff = Client("staff", "Staff");
        var order = await CreateAsync(buyer, Purchase([new(_basic)]));
        using var mismatch = await NotifyAsync(order, 73010, 123);
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        var row = Assert.Single((await StaffOrdersAsync(staff, "?reviewStatus=Pending")).Items);
        var route = ResolveUrl(order.OrderNumber, Assert.Single(row.Transfers).Id);
        var responses = await Task.WhenAll(
            staff.PostAsJsonAsync(route, new ResolveTransferRequest(true, ReviewNote)),
            staff.PostAsJsonAsync(route, new ResolveTransferRequest(true, "Đã liên hệ khách hàng.")));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        foreach (var response in responses) response.Dispose();
        Assert.Single((await StaffOrdersAsync(staff, "?reviewStatus=Resolved")).Items);
        await using var db = database.Context();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.AuditEntity == nameof(TransferReview)));
        Assert.Equal(1, await db.Notifications.CountAsync(a => a.Title == "Giao dịch đã được xử lý"));
        Assert.Empty(await db.Invoices.ToListAsync());
    }

    [SqlServerMigrationFact]
    public async Task TransferReviewMigrationMapsExtraTransfersToOriginalOrderAndSkipsKeyDeposits()
    {
        await using var database = await LegacySchemaMigrationTests.DisposableMigrationDatabase.CreateAsync();
        await using var db = database.Context();
        await db.GetService<IMigrator>().MigrateAsync("20261212190016_RecordTrainerGymConsent");
        var owner = User("migration-buyer", new Gym { GymName = "Gym" }, new ApplicationRole { RoleName = "ReviewFixture" });
        PaymentTransaction Payment(string number, string reference, string reason) => new()
        {
            GatewayName = "SePay", GatewayTransactionReference = reference,
            PaymentMethod = PaymentMethod.VietQR, AmountReceived = 100, AmountDue = 100,
            PaymentStatus = PaymentStatus.Cancelled, PaidAt = DateTime.UtcNow,
            RefundReason = reason, RefundStatus = "Pending", RefundAmount = 100,
            Order = new Order { Purchaser = owner, OrderNumber = number, OrderStatus = OrderStatus.Expired }
        };
        var original = Payment("ORD-OLD", "73101", "CheckoutUnfulfilled");
        var extra = Payment("ORD-INTERNAL", "73102", "CheckoutUnfulfilled");
        extra.SourcePaymentTransaction = original;
        db.AddRange(original, extra, Payment("ORD-DEPOSIT", "73103", "DailyDepositReturn"));
        await db.SaveChangesAsync();
        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        var reviews = await db.TransferReviews.ToListAsync();
        Assert.Equal(2, reviews.Count);
        Assert.All(reviews, r => Assert.Equal(original.OrderId, r.OrderId));
        Assert.Equal("ExtraTransfer", reviews.Single(r => r.GatewayReference == "73102").Reason);
        Assert.DoesNotContain(reviews, r => r.GatewayReference == "73103");
    }
}
