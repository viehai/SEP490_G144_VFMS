using FluentValidation;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Announcements;
using VFMS.Contracts.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

/// <summary>UC 6.2 / 6.3 with GBR-22 (audience, 60-day expiry) and GBR-23 (3 pinned, auto expiry).</summary>
public sealed class AnnouncementService(
    IAnnouncementRepository repository, IValidator<AnnouncementRequest> validator, TimeProvider clock) : IAnnouncementService
{
    public const int MaxPinned = 3;
    public const int MaxLifetimeDays = 60;
    private const string Entity = nameof(GymAnnouncement);

    // ── UC 6.2 ───────────────────────────────────────────────────

    public async Task<Result<IReadOnlyList<AnnouncementResponse>>> ListAsync(CancellationToken ct = default)
    {
        var now = Now();
        var rows = await repository.ListAsync(ct);
        return Result<IReadOnlyList<AnnouncementResponse>>.Success(rows.Select(a => ToResponse(a, now)).ToArray());
    }

    public async Task<Result<AnnouncementResponse>> GetAsync(int id, CancellationToken ct = default)
    {
        var row = await repository.GetAsync(id, ct);
        return row is null ? NotFound() : Result<AnnouncementResponse>.Success(ToResponse(row, Now()));
    }

    public async Task<Result<AnnouncementResponse>> CreateAsync(
        AnnouncementRequest request, string actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var invalid = await ValidateAsync(request, ct);
        if (invalid is not null) return invalid;
        var now = Now();
        if (ExpiryError(request.ExpiresAt!.Value, now, now) is { } expiry) return expiry;
        var gymId = await repository.GetGymIdAsync(actorUserId, ct);
        if (gymId is null)
            return Result<AnnouncementResponse>.Failure("Không xác định được phòng tập của người đăng.", "ANNOUNCEMENT_GYM_NOT_FOUND", 409);

        // Recipients are read before the serializable transaction so the broadcast does not hold user/role locks.
        var row = new GymAnnouncement { GymId = gymId.Value, CreatedByUserId = actorUserId, PublishedAt = now };
        Apply(row, request);
        var notices = await NoticesAsync(row, actorUserId, ct);

        var result = NotFound();
        await repository.ExecuteInSerializableTransactionAsync(async () =>
        {
            if (request.IsPinned == true && await repository.CountActivePinnedAsync(null, now, ct) >= MaxPinned)
            {
                result = PinLimit();
                return;
            }
            var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Create, Entity, ipAddress, newValue: Snapshot(row));
            await AuditedWriter.SaveNewAsync(repository, row, audit, notices, ct);
            result = Result<AnnouncementResponse>.Success(ToResponse((await repository.GetAsync(row.Id, ct))!, now), 201);
        }, ct);
        return result;
    }

    public async Task<Result<AnnouncementResponse>> UpdateAsync(
        int id, AnnouncementRequest request, string actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var invalid = await ValidateAsync(request, ct);
        if (invalid is not null) return invalid;
        var now = Now();

        var result = NotFound();
        await repository.ExecuteInSerializableTransactionAsync(async () =>
        {
            var row = await repository.GetAsync(id, ct);
            if (row is null) return;
            if (EffectiveStatus(row, now) != AnnouncementStatus.Published)
            {
                result = Result<AnnouncementResponse>.Failure(
                    "Chỉ sửa được thông báo đang hiển thị.", "ANNOUNCEMENT_NOT_EDITABLE", 409);
                return;
            }
            if (ExpiryError(request.ExpiresAt!.Value, now, row.PublishedAt) is { } expiry) { result = expiry; return; }
            if (request.IsPinned == true && !row.IsPinned && await repository.CountActivePinnedAsync(id, now, ct) >= MaxPinned)
            {
                result = PinLimit();
                return;
            }
            var before = Snapshot(row);
            Apply(row, request);
            var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, Entity, ipAddress, before, Snapshot(row));
            await AuditedWriter.SaveChangedAsync(repository, row, audit, notifications: null, ct);
            result = Result<AnnouncementResponse>.Success(ToResponse(row, now));
        }, ct);
        return result;
    }

    public async Task<Result<AnnouncementResponse>> ArchiveAsync(
        int id, string actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var now = Now();
        var row = await repository.GetAsync(id, ct);
        if (row is null) return NotFound();
        if (row.Status == AnnouncementStatus.Archived) return Result<AnnouncementResponse>.Success(ToResponse(row, now));

        var before = Snapshot(row);
        row.Status = AnnouncementStatus.Archived;
        row.IsActive = false;
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, Entity, ipAddress, before, Snapshot(row));
        await AuditedWriter.SaveChangedAsync(repository, row, audit, notifications: null, ct);
        return Result<AnnouncementResponse>.Success(ToResponse(row, now));
    }

    public Task<int> ExpireAsync(CancellationToken ct = default) => repository.ExpireAsync(Now(), ct);

    // ── UC 6.3 ───────────────────────────────────────────────────

    public async Task<Result<AnnouncementFeedResponse>> GetFeedAsync(
        IReadOnlySet<AnnouncementAudience> audiences, CancellationToken ct = default)
    {
        var now = Now();
        var rows = (await repository.ListActiveAsync(now, audiences, ct)).Select(a => ToResponse(a, now)).ToArray();
        // The pinned cap is enforced on write; Take keeps the feed layout safe even for old data.
        var pinned = rows.Where(a => a.IsPinned).Take(MaxPinned).ToArray();
        var others = rows.Where(a => !pinned.Contains(a)).OrderByDescending(a => a.PublishedAt).ToArray();
        return Result<AnnouncementFeedResponse>.Success(new(pinned, others));
    }

    public async Task<Result<AnnouncementResponse>> GetPublicAsync(
        int id, IReadOnlySet<AnnouncementAudience> audiences, CancellationToken ct = default)
    {
        var now = Now();
        var row = await repository.GetAsync(id, ct);
        return row is null || EffectiveStatus(row, now) != AnnouncementStatus.Published || !audiences.Contains(row.TargetAudience)
            ? NotFound() : Result<AnnouncementResponse>.Success(ToResponse(row, now));
    }

    // ── Helpers ──────────────────────────────────────────────────

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private async Task<Result<AnnouncementResponse>?> ValidateAsync(AnnouncementRequest request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        return validation.IsValid ? null : Result<AnnouncementResponse>.Failure(
            string.Join(" ", validation.Errors.Select(e => e.ErrorMessage).Distinct()), "ANNOUNCEMENT_VALIDATION_FAILED");
    }

    /// <summary>GBR-22: the expiry lies in the future and at most 60 days after publication.</summary>
    private static Result<AnnouncementResponse>? ExpiryError(DateTime expiresAt, DateTime now, DateTime publishedAt) =>
        expiresAt <= now
            ? Result<AnnouncementResponse>.Failure("Ngày hết hạn phải sau thời điểm hiện tại.", "ANNOUNCEMENT_EXPIRY_INVALID")
            : expiresAt > publishedAt.AddDays(MaxLifetimeDays)
                ? Result<AnnouncementResponse>.Failure(
                    $"Ngày hết hạn không được quá {MaxLifetimeDays} ngày kể từ ngày đăng.", "ANNOUNCEMENT_EXPIRY_INVALID")
                : null;

    private static void Apply(GymAnnouncement row, AnnouncementRequest request)
    {
        row.Title = request.Title!.Trim();
        row.Content = request.Content!.Trim();
        row.Category = Enum.Parse<AnnouncementCategory>(request.Category!.Value.ToString());
        row.TargetAudience = Enum.Parse<AnnouncementAudience>(request.TargetAudience!.Value.ToString());
        row.ExpiresAt = request.ExpiresAt!.Value;
        row.IsPinned = request.IsPinned == true;
        row.ImageUrl = string.IsNullOrWhiteSpace(request.ImageUrl) ? null : request.ImageUrl.Trim();
        row.Status = AnnouncementStatus.Published;
        row.IsActive = true;
    }

    /// <summary>Login roles that receive a broadcast. Everyone reaches every role except the publishers.</summary>
    private static string[] RolesOf(AnnouncementAudience audience) => audience switch
    {
        AnnouncementAudience.Customers => ["Customer"],
        AnnouncementAudience.Members => ["Member"],
        AnnouncementAudience.Staff => ["Staff"],
        _ => ["Customer", "Member", "Staff", "PT", "YogaInstructor"]
    };

    private async Task<Notification[]> NoticesAsync(GymAnnouncement row, string actorUserId, CancellationToken ct)
    {
        var recipients = new HashSet<string>();
        foreach (var role in RolesOf(row.TargetAudience))
            recipients.UnionWith(await repository.GetActiveUserIdsInRoleAsync(role, ct));
        recipients.Remove(actorUserId);
        return recipients.Select(id => AuditedWriter.Notify(id, actorUserId, row.Title, Preview(row.Content), Entity,
            NotificationType.GymAnnouncement)).ToArray();
    }

    private static string Preview(string content) => content.Length <= 200 ? content : content[..197] + "...";

    /// <summary>GBR-23: a published announcement past its expiry reads as Expired before the hourly job has run.</summary>
    private static AnnouncementStatus EffectiveStatus(GymAnnouncement row, DateTime now) =>
        row.Status == AnnouncementStatus.Published && row.ExpiresAt is { } end && end <= now
            ? AnnouncementStatus.Expired : row.Status;

    private static string Snapshot(GymAnnouncement a) =>
        $"Title={a.Title}; Category={a.Category}; Audience={a.TargetAudience}; Status={a.Status}; Pinned={a.IsPinned}; Expires={a.ExpiresAt:yyyy-MM-dd HH:mm}";

    private static AnnouncementResponse ToResponse(GymAnnouncement a, DateTime now) =>
        new(a.Id, a.Title, a.Content, a.Category.ToString(), a.TargetAudience.ToString(), EffectiveStatus(a, now).ToString(),
            a.IsPinned && EffectiveStatus(a, now) == AnnouncementStatus.Published, a.PublishedAt, a.ExpiresAt, a.ImageUrl,
            a.CreatedByUser?.FullName);

    private static Result<AnnouncementResponse> NotFound() =>
        Result<AnnouncementResponse>.Failure("Không tìm thấy thông báo.", "ANNOUNCEMENT_NOT_FOUND", 404);

    private static Result<AnnouncementResponse> PinLimit() =>
        Result<AnnouncementResponse>.Failure(
            $"Đã có {MaxPinned} thông báo được ghim. Bỏ ghim một thông báo cũ hoặc đăng không ghim.", "ANNOUNCEMENT_PIN_LIMIT", 409);
}
