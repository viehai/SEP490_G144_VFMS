using VFMS.Application.Interfaces;
using VFMS.Contracts.Common;
using VFMS.Contracts.Yoga;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

/// <summary>
/// UC-35 Manage Yoga Classes, UC-36 Manage Yoga Class Schedules, UC-37 View Yoga Schedule, UC-41 View Assigned Yoga Classes.
/// Rules (SRS Report 3): GBR-73 class completeness, GBR-74 no studio/instructor overlap, GBR-75 45-90 min and 15 min studio gap,
/// GBR-76 cancelled sessions free the room and instructor, GBR-77 publish at least 7 days before the first session,
/// GBR-146 a class can be cancelled (with a reason) only before its first session starts,
/// GBR-81 a class below its minimum when registration closes is cancelled automatically.
/// </summary>
public sealed class YogaClassService : IYogaClassService
{
    /// <summary>Role allowed to teach yoga (Report 3 GBR-02: "PT or Yoga Instructor roles").</summary>
    public const string InstructorRole = "YogaInstructor";
    public const int StudioGapMinutes = 15;     // GBR-75
    public const int PublishLeadDays = 7;       // GBR-77

    private const string ClassEntity = nameof(YogaClass);
    private const string TypeEntity = nameof(YogaClassType);
    private const string SessionEntity = nameof(YogaClassSchedule);

    private static readonly YogaClassStatus[] PublishedStatuses = [YogaClassStatus.Open, YogaClassStatus.Full];

    private readonly IYogaRepository _repository;
    private readonly TimeProvider _clock;
    private readonly IYogaDeadlineSignal? _deadlines;

    public YogaClassService(IYogaRepository repository, TimeProvider clock, IYogaDeadlineSignal? deadlines = null)
    {
        _repository = repository;
        _clock = clock;
        _deadlines = deadlines;
    }

    // ── Class types ──────────────────────────────────────────────

    public async Task<Result<IReadOnlyList<YogaClassTypeResponse>>> GetClassTypesAsync(CancellationToken cancellationToken = default)
    {
        var types = await _repository.GetClassTypesAsync(cancellationToken);
        return Result<IReadOnlyList<YogaClassTypeResponse>>.Success(types.Select(ToResponse).ToArray());
    }

    public async Task<Result<YogaClassTypeResponse>> CreateClassTypeAsync(
        YogaClassTypeRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var name = request.TypeName.Trim();
        if (await _repository.ClassTypeNameExistsAsync(name, null, cancellationToken))
            return TypeNameTaken();
        var type = new YogaClassType { TypeName = name, Description = Clean(request.Description) };
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Create, TypeEntity, ipAddress, newValue: $"Name={name}");
        await AuditedWriter.SaveNewAsync(_repository, type, audit, null, cancellationToken);
        return Result<YogaClassTypeResponse>.Success(ToResponse(type), 201);
    }

    public async Task<Result<YogaClassTypeResponse>> UpdateClassTypeAsync(
        int id, YogaClassTypeRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var type = await _repository.GetClassTypeAsync(id, cancellationToken);
        if (type is null)
            return Result<YogaClassTypeResponse>.Failure("Không tìm thấy loại lớp.", "YOGA_TYPE_NOT_FOUND", 404);
        var name = request.TypeName.Trim();
        if (await _repository.ClassTypeNameExistsAsync(name, id, cancellationToken))
            return TypeNameTaken();
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, TypeEntity, ipAddress,
            $"Name={type.TypeName}", $"Name={name}");
        type.TypeName = name;
        type.Description = Clean(request.Description);
        type.UpdatedAt = DateTime.UtcNow;
        await AuditedWriter.SaveChangedAsync(_repository, type, audit, null, cancellationToken);
        return Result<YogaClassTypeResponse>.Success(ToResponse(type));
    }

    // ── Classes ──────────────────────────────────────────────────

    public async Task<Result<IReadOnlyList<YogaInstructorResponse>>> GetInstructorsAsync(CancellationToken cancellationToken = default)
    {
        var users = await _repository.GetUsersInRoleAsync(InstructorRole, cancellationToken);
        return Result<IReadOnlyList<YogaInstructorResponse>>.Success(
            users.Select(u => new YogaInstructorResponse(u.UserId, u.FullName)).OrderBy(u => u.FullName).ToArray());
    }

    public async Task<Result<IReadOnlyList<YogaClassResponse>>> GetClassesAsync(CancellationToken cancellationToken = default)
    {
        var classes = await _repository.GetClassesAsync(cancellationToken);
        var localNow = YogaTime.LocalNow(_clock);
        var runs = classes.ToLookup(c => c.RootId);
        return Result<IReadOnlyList<YogaClassResponse>>.Success(classes
            .Select(c => ClassResponse(c, IsFinished(c, localNow) && !HasNewerRun(c, runs[c.RootId])))
            .ToArray());
    }

    public async Task<Result<YogaClassResponse>> GetClassAsync(int id, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(id, cancellationToken);
        return yogaClass is null ? ClassNotFound<YogaClassResponse>() : Result<YogaClassResponse>.Success(ClassResponse(yogaClass));
    }

    public Task<Result<YogaClassResponse>> CreateClassAsync(
        YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default) =>
        CreateClassAsync(request, null, actorUserId, ipAddress, cancellationToken);

    /// <summary>
    /// GBR-149: a Manager reopens a completed class as a new run. The source class (stored Completed, or Open/Full with every
    /// session over) must be the newest run that was not cancelled. The new run is a Draft created from the Manager's form
    /// through the normal create rules and linked to the first run, so all runs share one set of reviews; the old run,
    /// its bookings and its attendance stay as they are. The Manager then adds sessions and publishes (GBR-77).
    /// </summary>
    public async Task<Result<YogaClassResponse>> ReopenClassAsync(
        int id, YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        Result<YogaClassResponse>? result = null;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            var source = await _repository.GetClassAsync(id, cancellationToken);
            if (source is null || source.IsTemplate)
            {
                result = ClassNotFound<YogaClassResponse>();
                return;
            }
            await _repository.LockClassRunsAsync(source.RootId, cancellationToken);
            if (!IsFinished(source, YogaTime.LocalNow(_clock)))
            {
                result = Result<YogaClassResponse>.Failure(
                    "Chỉ mở lại được lớp đã kết thúc (mọi buổi học đã qua).", "YOGA_CLASS_NOT_FINISHED", 409);
                return;
            }
            if (HasNewerRun(source, await _repository.GetClassRunsAsync(source.RootId, cancellationToken)))
            {
                result = Result<YogaClassResponse>.Failure(
                    "Lớp này đã được mở lại. Hãy dùng đợt mới nhất trong danh sách lớp.", "YOGA_CLASS_ALREADY_REOPENED", 409);   // MSG-64
                return;
            }
            result = await CreateClassAsync(request, source.RootId, actorUserId, ipAddress, cancellationToken);
        }, cancellationToken);
        return result!;
    }

    /// <summary>Stored Completed, or published with every non-cancelled session over.</summary>
    private static bool IsFinished(YogaClass c, DateTime localNow) =>
        c.ClassStatus == YogaClassStatus.Completed ||
        c.ClassStatus is YogaClassStatus.Open or YogaClassStatus.Full && IsCompleted(c, localNow);

    /// <summary>Another run of the class was created after this one and not cancelled.</summary>
    private static bool HasNewerRun(YogaClass c, IEnumerable<YogaClass> runs) =>
        runs.Any(r => r.Id > c.Id && r.ClassStatus != YogaClassStatus.Cancelled);

    private async Task<Result<YogaClassResponse>> CreateClassAsync(
        YogaClassRequest request, int? originalClassId, string actorUserId, string? ipAddress, CancellationToken cancellationToken)
    {
        var check = await ValidateClassReferencesAsync(request, cancellationToken);
        if (check is not null)
            return check;
        if (request.StartDate < YogaTime.Today(_clock))
            return Result<YogaClassResponse>.Failure("Ngày bắt đầu không được ở trong quá khứ.", "YOGA_CLASS_START_PAST");

        var yogaClass = new YogaClass { ClassStatus = YogaClassStatus.Draft, OriginalClassId = originalClassId };
        Apply(yogaClass, request);
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Create, ClassEntity, ipAddress, newValue: Describe(yogaClass));
        await AuditedWriter.SaveNewAsync(_repository, yogaClass, audit, null, cancellationToken);
        var saved = await _repository.GetClassAsync(yogaClass.Id, cancellationToken) ?? yogaClass;
        return Result<YogaClassResponse>.Success(ClassResponse(saved), 201);
    }

    public async Task<Result<YogaClassResponse>> UpdateClassAsync(
        int id, YogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(id, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<YogaClassResponse>();
        if (yogaClass.ClassStatus != YogaClassStatus.Draft)
            return Result<YogaClassResponse>.Failure(
                "Chỉ sửa được lớp ở trạng thái nháp. Hãy hủy lớp hoặc sửa từng buổi học.", "YOGA_CLASS_NOT_DRAFT", 409);

        var check = await ValidateClassReferencesAsync(request, cancellationToken);
        if (check is not null)
            return check;

        var active = yogaClass.Schedules.Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled).ToArray();
        if (active.Any(s => s.ScheduledDate < request.StartDate || s.ScheduledDate > request.EndDate))
            return Result<YogaClassResponse>.Failure(
                "Một số buổi học nằm ngoài ngày bắt đầu và kết thúc mới. Hãy dời hoặc hủy chúng trước.", "YOGA_CLASS_SESSIONS_OUTSIDE");
        if (active.Any(s => (int)(s.EndTime - s.StartTime).TotalMinutes != request.DurationMinutes))
            return Result<YogaClassResponse>.Failure(
                "Các buổi học hiện có dài khác thời lượng mới. Hãy sửa hoặc hủy chúng trước khi đổi thời lượng.", "YOGA_CLASS_DURATION_MISMATCH");

        if (request.InstructorUserId.Trim() != yogaClass.InstructorUserId && active.Any(s => s.InstructorUserId is null))
            return Result<YogaClassResponse>.Failure(
                "Các buổi học hiện có đang dùng huấn luyện viên hiện tại của lớp. Hãy chọn huấn luyện viên cho từng buổi hoặc hủy chúng trước.",
                "YOGA_CLASS_INSTRUCTOR_IN_USE", 409);   // GBR-74

        var before = Describe(yogaClass);
        Apply(yogaClass, request);
        yogaClass.UpdatedAt = DateTime.UtcNow;
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, ClassEntity, ipAddress, before, Describe(yogaClass));
        await AuditedWriter.SaveChangedAsync(_repository, yogaClass, audit, null, cancellationToken);
        var saved = await _repository.GetClassAsync(id, cancellationToken) ?? yogaClass;
        return Result<YogaClassResponse>.Success(ClassResponse(saved));
    }

    /// <summary>Opens the class for registration (GBR-77: first session at least 7 days away).</summary>
    public async Task<Result<YogaClassResponse>> PublishClassAsync(
        int id, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(id, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<YogaClassResponse>();
        if (yogaClass.ClassStatus != YogaClassStatus.Draft)
            return Result<YogaClassResponse>.Failure("Chỉ công bố được lớp ở trạng thái nháp.", "YOGA_CLASS_NOT_DRAFT", 409);

        var sessions = yogaClass.Schedules.Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled).ToArray();
        if (sessions.Length == 0)
            return Result<YogaClassResponse>.Failure("Hãy thêm ít nhất một buổi học trước khi công bố.", "YOGA_CLASS_NO_SESSIONS");

        var firstSession = sessions.Min(s => s.ScheduledDate);
        if (firstSession < YogaTime.Today(_clock).AddDays(PublishLeadDays))
            return Result<YogaClassResponse>.Failure(
                $"Thời khóa biểu phải được công bố trước buổi học đầu tiên ({firstSession:dd/MM/yyyy}) ít nhất {PublishLeadDays} ngày.",
                "YOGA_PUBLISH_TOO_LATE");
        if (yogaClass.RegistrationDeadline <= _clock.GetUtcNow().UtcDateTime)
            return Result<YogaClassResponse>.Failure("Hạn đăng ký đã qua.", "YOGA_DEADLINE_PASSED");
        if (!(await ActiveInstructorIdsAsync(cancellationToken)).Contains(yogaClass.InstructorUserId))
            return Result<YogaClassResponse>.Failure(
                "Huấn luyện viên của lớp không còn là huấn luyện viên yoga đang hoạt động. Hãy chọn huấn luyện viên khác trước khi công bố.",
                "YOGA_INSTRUCTOR_INACTIVE");

        var before = Describe(yogaClass);
        yogaClass.ClassStatus = YogaClassStatus.Open;
        yogaClass.UpdatedAt = DateTime.UtcNow;
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, ClassEntity, ipAddress, before, Describe(yogaClass));
        await AuditedWriter.SaveChangedAsync(_repository, yogaClass, audit, null, cancellationToken);
        _deadlines?.Changed();   // a new registration deadline for the GBR-81 check
        return Result<YogaClassResponse>.Success(ClassResponse(yogaClass));
    }

    public const string ClassStartedMessage = "Lớp đã bắt đầu nên không thể hủy.";
    public const string CancelReasonRequiredMessage = "Vui lòng nhập lý do hủy lớp.";   // MSG-58

    /// <summary>GBR-146: the Manager cancels a class that has not started yet, with a reason the members see.</summary>
    public async Task<Result<YogaClassResponse>> CancelClassAsync(
        int id, CancelYogaClassRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(id, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<YogaClassResponse>();
        if (yogaClass.ClassStatus is YogaClassStatus.Cancelled or YogaClassStatus.Completed)
            return Result<YogaClassResponse>.Failure("Lớp này đã đóng.", "YOGA_CLASS_CLOSED", 409);
        if (HasStarted(yogaClass, YogaTime.LocalNow(_clock)))
            return Result<YogaClassResponse>.Failure(ClassStartedMessage, "YOGA_CLASS_STARTED", 409);   // MSG-58
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is null && yogaClass.ClassStatus != YogaClassStatus.Draft)   // members of a published class are told why
            return Result<YogaClassResponse>.Failure(CancelReasonRequiredMessage, "YOGA_CANCEL_REASON_REQUIRED", 400);

        await CancelAsync(yogaClass, reason, actorUserId, ipAddress, cancellationToken);
        return Result<YogaClassResponse>.Success(ClassResponse(yogaClass));
    }

    /// <summary>
    /// At each registration deadline (GBR-81, GBR-147): a published class with fewer confirmed members than its minimum,
    /// before its first session starts, is cancelled; any other class keeps running and its waitlist is closed, each
    /// waiting member being told (MSG-61). Returns the next registration deadline still to check, or null when there is none.
    /// </summary>
    public async Task<DateTime?> CancelUnderfilledClassesAsync(CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var localNow = YogaTime.LocalNow(_clock);
        foreach (var yogaClass in await _repository.GetClassesPastDeadlineAsync(now, cancellationToken))
        {
            var confirmed = yogaClass.Bookings.Count(b => b.BookingStatus == YogaBookingStatus.Confirmed);
            if (confirmed >= yogaClass.MinParticipants || HasStarted(yogaClass, localNow))
            {
                await CloseWaitlistAsync(yogaClass, cancellationToken);
                continue;
            }
            await CancelAsync(yogaClass,
                $"Lớp không đủ số học viên tối thiểu ({confirmed}/{yogaClass.MinParticipants}) khi hết hạn đăng ký.",
                null, null, cancellationToken);
        }
        return await _repository.GetNextRegistrationDeadlineAsync(now, cancellationToken);
    }

    /// <summary>GBR-147: registration has closed, so members still waiting won't get a seat.</summary>
    private async Task CloseWaitlistAsync(YogaClass yogaClass, CancellationToken cancellationToken)
    {
        var waiting = yogaClass.Schedules.SelectMany(s => s.Waitlists).Where(w => w.WaitlistStatus == YogaWaitlistStatus.Waiting).ToList();
        if (waiting.Count == 0)
            return;
        foreach (var entry in waiting)
        {
            entry.WaitlistStatus = YogaWaitlistStatus.Expired;
            var notice = AuditedWriter.Notify(entry.MemberUserId, null, "Danh sách chờ lớp yoga đã đóng",
                $"Lớp {yogaClass.ClassName} đã hết hạn đăng ký và không còn chỗ trống, nên bạn đã được rời khỏi danh sách chờ.",
                ClassEntity, NotificationType.YogaSessionCancelled);   // MSG-61
            notice.EntityId = yogaClass.Id;
            _repository.Add(notice);
        }
        await _repository.SaveChangesAsync(cancellationToken);
    }

    /// <summary>True once the first session that is not cancelled has started (gym-local time).</summary>
    public static bool HasStarted(YogaClass yogaClass, DateTime localNow) =>
        yogaClass.Schedules.Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled)
            .Any(s => s.ScheduledDate.ToDateTime(s.StartTime) <= localNow);

    /// <summary>Closes the class, its upcoming sessions, bookings and waitlists, and tells members and the instructor why.</summary>
    private async Task CancelAsync(YogaClass yogaClass, string? reason, string? actorUserId, string? ipAddress, CancellationToken cancellationToken)
    {
        var before = Describe(yogaClass);
        var now = _clock.GetUtcNow().UtcDateTime;
        var today = YogaTime.Today(_clock);
        var recipients = new HashSet<string>();
        yogaClass.ClassStatus = YogaClassStatus.Cancelled;
        yogaClass.CancellationReason = reason;
        yogaClass.UpdatedAt = now;
        foreach (var session in yogaClass.Schedules.Where(s => s.ScheduleStatus == YogaScheduleStatus.Scheduled && s.ScheduledDate >= today))
            MarkCancelled(session, now);
        foreach (var booking in yogaClass.Bookings.Where(b => b.BookingStatus == YogaBookingStatus.Confirmed))
        {
            booking.BookingStatus = YogaBookingStatus.Cancelled;
            booking.CancelledAt = now;
            recipients.Add(booking.MemberUserId);
        }
        foreach (var waiting in yogaClass.Schedules.SelectMany(s => s.Waitlists).Where(w => w.WaitlistStatus == YogaWaitlistStatus.Waiting))
        {
            waiting.WaitlistStatus = YogaWaitlistStatus.Expired;
            recipients.Add(waiting.MemberUserId);
        }
        recipients.Add(yogaClass.InstructorUserId);
        foreach (var substitute in yogaClass.Schedules.Where(s => s.CancelledAt == now && s.InstructorUserId is not null))
            recipients.Add(substitute.InstructorUserId!);   // a session taught by another instructor
        var notifications = recipients.Select(userId => AuditedWriter.Notify(userId, actorUserId, "Lớp yoga đã bị hủy",
            reason is null ? $"Lớp {yogaClass.ClassName} đã bị hủy." : $"Lớp {yogaClass.ClassName} đã bị hủy. Lý do: {reason}", ClassEntity, NotificationType.YogaSessionCancelled)).ToList();

        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, ClassEntity, ipAddress, before, Describe(yogaClass));
        await AuditedWriter.SaveChangedAsync(_repository, yogaClass, audit, notifications, cancellationToken);
    }

    // ── Sessions ─────────────────────────────────────────────────

    public async Task<Result<IReadOnlyList<YogaSessionResponse>>> GetClassSessionsAsync(int classId, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<IReadOnlyList<YogaSessionResponse>>();
        var sessions = yogaClass.Schedules.OrderBy(s => s.ScheduledDate).ThenBy(s => s.StartTime).ToArray();
        var names = await _repository.GetUserNamesAsync(sessions.Select(s => InstructorOf(s, yogaClass)), cancellationToken);
        return Result<IReadOnlyList<YogaSessionResponse>>.Success(
            sessions.Select(s => ToResponse(s, yogaClass, names)).ToArray());
    }

    public async Task<Result<YogaSessionResponse>> CreateSessionAsync(
        YogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(request.YogaClassId, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<YogaSessionResponse>();

        var session = new YogaClassSchedule { YogaClassId = yogaClass.Id, ScheduleStatus = YogaScheduleStatus.Scheduled };
        Result<YogaSessionResponse>? failure = null;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            // GBR-74/75: overlap check and insert run under one lock, so two managers cannot book the same slot.
            await _repository.LockScheduleDateAsync(request.ScheduledDate, cancellationToken);
            failure = await ValidateSessionAsync(request, yogaClass, null, cancellationToken);
            if (failure is not null)
                return;
            ApplySession(session, request, yogaClass);
            var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Create, SessionEntity, ipAddress, newValue: Describe(session));
            await AuditedWriter.SaveNewAsync(_repository, session, audit, null, cancellationToken);
        }, cancellationToken);
        return failure ?? await SessionResponseAsync(session.Id, 201, cancellationToken);
    }

    /// <summary>
    /// One session on each chosen weekday across the class dates. All or nothing: if any date clashes
    /// (studio, instructor, room size) nothing is saved and the message names that date.
    /// </summary>
    public async Task<Result<YogaWeeklySessionsResponse>> CreateWeeklySessionsAsync(
        int classId, YogaWeeklySessionsRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null)
            return ClassNotFound<YogaWeeklySessionsResponse>();
        // GBR-150: once a published class has started its weekly pattern is fixed; the Manager changes single sessions instead.
        if (yogaClass.ClassStatus is YogaClassStatus.Open or YogaClassStatus.Full && HasStarted(yogaClass, YogaTime.LocalNow(_clock)))
            return Result<YogaWeeklySessionsResponse>.Failure(
                "Lớp đang diễn ra nên không đổi được thứ học trong tuần. Hãy sửa hoặc hủy từng buổi.", "YOGA_CLASS_IN_PROGRESS", 409);   // MSG-66
        if (request.Days.Distinct().Count() != yogaClass.SessionsPerWeek)   // the class says how many sessions a week it has
            return Result<YogaWeeklySessionsResponse>.Failure(
                $"Lớp này có {yogaClass.SessionsPerWeek} buổi/tuần: hãy chọn đúng {yogaClass.SessionsPerWeek} ngày trong tuần.",
                "YOGA_SESSION_DAYS_COUNT");

        var now = _clock.GetUtcNow().UtcDateTime;
        var earliest = yogaClass.ClassStatus == YogaClassStatus.Draft ? DateOnly.MinValue : YogaTime.Today(_clock).AddDays(PublishLeadDays);   // GBR-77
        var used = yogaClass.Schedules.Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled).Select(s => s.ScheduledDate).ToHashSet();
        var onDays = Enumerable.Range(0, yogaClass.EndDate.DayNumber - yogaClass.StartDate.DayNumber + 1)
            .Select(yogaClass.StartDate.AddDays)
            .Where(d => request.Days.Contains(d.DayOfWeek))
            .ToArray();
        var dates = onDays.Where(d => !used.Contains(d) && d >= earliest && YogaTime.ToUtc(d, request.StartTime) > now).ToArray();
        if (dates.Length == 0)
            return Result<YogaWeeklySessionsResponse>.Failure(
                "Không có ngày nào để tạo buổi học: các ngày đã chọn đã có buổi, đã qua hoặc quá gần ngày hôm nay.", "YOGA_NO_SESSION_DATES");

        var end = request.StartTime.AddMinutes(yogaClass.DurationMinutes);
        Result<YogaWeeklySessionsResponse>? failure = null;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            // Check every date first (ascending, so two managers lock in the same order), then save.
            foreach (var date in dates)
            {
                await _repository.LockScheduleDateAsync(date, cancellationToken);   // GBR-74/75
                var problem = await ValidateSessionAsync(
                    new YogaSessionRequest(classId, request.YogaStudioId, date, request.StartTime, end, request.InstructorUserId),
                    yogaClass, null, cancellationToken);
                if (problem is not null)
                {
                    failure = Result<YogaWeeklySessionsResponse>.Failure(
                        $"Ngày {date:dd/MM/yyyy}: {problem.ErrorMessage}", problem.ErrorCode ?? "YOGA_SESSION_INVALID", problem.StatusCode);
                    return;
                }
            }
            foreach (var date in dates)
            {
                var session = new YogaClassSchedule { YogaClassId = classId, ScheduleStatus = YogaScheduleStatus.Scheduled };
                ApplySession(session, new YogaSessionRequest(classId, request.YogaStudioId, date, request.StartTime, end, request.InstructorUserId), yogaClass);
                var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Create, SessionEntity, ipAddress, newValue: Describe(session));
                await AuditedWriter.SaveNewAsync(_repository, session, audit, null, cancellationToken);
            }
        }, cancellationToken);
        return failure ?? Result<YogaWeeklySessionsResponse>.Success(new(dates.Length, onDays.Length - dates.Length), 201);
    }

    public async Task<Result<YogaSessionResponse>> UpdateSessionAsync(
        int id, YogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var session = await _repository.GetSessionAsync(id, cancellationToken);
        if (session is null)
            return SessionNotFound();
        if (session.YogaClassId != request.YogaClassId)
            return Result<YogaSessionResponse>.Failure("Không thể chuyển buổi học sang lớp khác.", "YOGA_SESSION_CLASS_CHANGE");
        if (session.ScheduleStatus != YogaScheduleStatus.Scheduled)
            return Result<YogaSessionResponse>.Failure("Chỉ sửa được buổi học đang theo lịch.", "YOGA_SESSION_NOT_SCHEDULED", 409);

        Result<YogaSessionResponse>? failure = null;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            await _repository.LockScheduleDateAsync(request.ScheduledDate, cancellationToken);   // GBR-74/75
            failure = await ValidateSessionAsync(request, session.YogaClass, session, cancellationToken);
            if (failure is not null)
                return;

            var before = Describe(session);
            var moved = session.ScheduledDate != request.ScheduledDate || session.StartTime != request.StartTime ||
                        session.YogaStudioId != request.YogaStudioId;
            ApplySession(session, request, session.YogaClass);
            session.UpdatedAt = DateTime.UtcNow;

            var notifications = moved
                ? ConfirmedMembers(session.YogaClass).Select(memberId => AuditedWriter.Notify(memberId, actorUserId,
                    "Buổi học yoga đã đổi lịch",
                    $"Lớp {session.YogaClass.ClassName} nay học lúc {session.StartTime:HH\\:mm} ngày {session.ScheduledDate:dd/MM/yyyy}.",
                    SessionEntity, NotificationType.YogaSessionChanged)).ToArray()
                : [];
            var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, SessionEntity, ipAddress, before, Describe(session));
            await AuditedWriter.SaveChangedAsync(_repository, session, audit, notifications, cancellationToken);
        }, cancellationToken);
        return failure ?? await SessionResponseAsync(id, 200, cancellationToken);
    }

    /// <summary>GBR-76: a cancelled session no longer holds its studio or instructor; booked members are notified.</summary>
    /// <summary>GBR-151: the Manager gives a reason, stored on the session and sent to the booked members.</summary>
    public async Task<Result<YogaSessionResponse>> CancelSessionAsync(
        int id, CancelYogaSessionRequest request, string actorUserId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
            return Result<YogaSessionResponse>.Failure("Hãy nhập lý do hủy buổi học.", "YOGA_SESSION_REASON_REQUIRED");   // MSG-65
        if (reason.Length > 500)
            return Result<YogaSessionResponse>.Failure("Lý do hủy tối đa 500 ký tự.", "YOGA_SESSION_REASON_TOO_LONG");
        var session = await _repository.GetSessionAsync(id, cancellationToken);
        if (session is null)
            return SessionNotFound();
        if (session.ScheduleStatus != YogaScheduleStatus.Scheduled)
            return Result<YogaSessionResponse>.Failure("Chỉ hủy được buổi học đang theo lịch.", "YOGA_SESSION_NOT_SCHEDULED", 409);

        var before = Describe(session);
        MarkCancelled(session, DateTime.UtcNow);
        session.CancellationReason = reason;
        // Booked members and the instructor teaching this session (a substitute, or else the class instructor) get the reason.
        var recipients = ConfirmedMembers(session.YogaClass).Append(InstructorOf(session, session.YogaClass)).Distinct();
        var notifications = recipients.Select(memberId => AuditedWriter.Notify(memberId, actorUserId,
            "Buổi học yoga đã bị hủy",
            $"Buổi học {session.YogaClass.ClassName} lúc {session.StartTime:HH\\:mm} ngày {session.ScheduledDate:dd/MM/yyyy} đã bị phòng tập hủy. Lý do: {reason}",
            SessionEntity, NotificationType.YogaSessionCancelled)).ToArray();
        var audit = AuditedWriter.Audit(actorUserId, AuditActionType.Update, SessionEntity, ipAddress, before, Describe(session));
        await AuditedWriter.SaveChangedAsync(_repository, session, audit, notifications, cancellationToken);
        return await SessionResponseAsync(id, 200, cancellationToken);
    }

    // ── Views ────────────────────────────────────────────────────

    /// <summary>UC-37: sessions of published (Open/Full) classes, with live free seats.</summary>
    public async Task<Result<IReadOnlyList<YogaSessionResponse>>> GetPublishedScheduleAsync(
        YogaScheduleQuery query, CancellationToken cancellationToken = default)
    {
        var (from, to) = Range(query);
        if (to < from || to.DayNumber - from.DayNumber > 62)
            return Result<IReadOnlyList<YogaSessionResponse>>.Failure("Hãy chọn khoảng thời gian tối đa 62 ngày.", "YOGA_INVALID_RANGE");

        // A class whose trainer is no longer an active yoga instructor is hidden as a whole.
        var teaching = await ActiveInstructorIdsAsync(cancellationToken);
        var sessions = (await _repository.GetSessionsAsync(from, to, cancellationToken))
            .Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled && PublishedStatuses.Contains(s.YogaClass.ClassStatus))
            .Where(s => teaching.Contains(s.YogaClass.InstructorUserId))
            .Where(s => Matches(s, query))
            .ToArray();
        var names = await _repository.GetUserNamesAsync(sessions.Select(s => InstructorOf(s, s.YogaClass)), cancellationToken);
        // Ratings are kept against the first run of a class (GBR-149).
        var ratings = await _repository.GetClassRatingsAsync(sessions.Select(s => s.YogaClass.RootId).Distinct().ToArray(), cancellationToken);
        return Result<IReadOnlyList<YogaSessionResponse>>.Success(sessions
            .Select(s => ToResponse(s, s.YogaClass, names) is var r && ratings.TryGetValue(s.YogaClass.RootId, out var rating)
                ? r with { AverageRating = rating.Average, ReviewCount = rating.Count }
                : r)
            .ToArray());
    }

    public async Task<Result<IReadOnlyList<MyYogaCancelledClassResponse>>> GetAssignedCancelledClassesAsync(
        string instructorUserId, CancellationToken cancellationToken = default) =>
        Result<IReadOnlyList<MyYogaCancelledClassResponse>>.Success(
            (await _repository.GetCancelledClassesForInstructorAsync(instructorUserId, YogaTime.Today(_clock), cancellationToken))
            .Select(c => new MyYogaCancelledClassResponse(c.Id, c.ClassName, c.CancellationReason, DateTime.SpecifyKind(c.UpdatedAt, DateTimeKind.Utc)))
            .ToArray());

    /// <summary>UC-41: sessions the instructor teaches, with the booked roster.</summary>
    public async Task<Result<IReadOnlyList<YogaAssignedSessionResponse>>> GetAssignedSessionsAsync(
        string instructorUserId, YogaScheduleQuery query, CancellationToken cancellationToken = default)
    {
        var (from, to) = Range(query);
        if (to < from || to.DayNumber - from.DayNumber > 62)
            return Result<IReadOnlyList<YogaAssignedSessionResponse>>.Failure("Hãy chọn khoảng thời gian tối đa 62 ngày.", "YOGA_INVALID_RANGE");

        var sessions = (await _repository.GetSessionsAsync(from, to, cancellationToken))
            .Where(s => InstructorOf(s, s.YogaClass) == instructorUserId && s.YogaClass.ClassStatus != YogaClassStatus.Draft)
            .ToArray();
        var memberIds = sessions.SelectMany(s => s.YogaClass.Bookings).Select(b => b.MemberUserId);
        var names = await _repository.GetUserNamesAsync(memberIds.Append(instructorUserId), cancellationToken);
        var result = sessions.Select(s => new YogaAssignedSessionResponse(
                ToResponse(s, s.YogaClass, names),
                s.YogaClass.Bookings
                    .Where(b => b.BookingStatus != YogaBookingStatus.Cancelled)
                    .OrderBy(b => b.MatNumber ?? int.MaxValue)
                    .Select(b => new YogaRosterEntry(b.Id, b.MemberUserId, names.GetValueOrDefault(b.MemberUserId, b.MemberUserId),
                        b.MatNumber, b.BookingStatus.ToString()))
                    .ToArray()))
            .ToArray();
        return Result<IReadOnlyList<YogaAssignedSessionResponse>>.Success(result);
    }

    // ── Rules ────────────────────────────────────────────────────

    private async Task<HashSet<string>> ActiveInstructorIdsAsync(CancellationToken cancellationToken) =>
        (await _repository.GetUsersInRoleAsync(InstructorRole, cancellationToken)).Select(u => u.UserId).ToHashSet();

    private async Task<Result<YogaClassResponse>?> ValidateClassReferencesAsync(YogaClassRequest request, CancellationToken cancellationToken)
    {
        if (await _repository.GetClassTypeAsync(request.YogaClassTypeId, cancellationToken) is null)
            return Result<YogaClassResponse>.Failure("Không tìm thấy loại lớp.", "YOGA_TYPE_NOT_FOUND");
        if (!await _repository.UserHasRoleAsync(request.InstructorUserId, InstructorRole, cancellationToken))
            return Result<YogaClassResponse>.Failure("Người được chọn không phải huấn luyện viên yoga.", "YOGA_INVALID_INSTRUCTOR");
        return null;
    }

    private async Task<Result<YogaSessionResponse>?> ValidateSessionAsync(
        YogaSessionRequest request, YogaClass yogaClass, YogaClassSchedule? existing, CancellationToken cancellationToken)
    {
        if (yogaClass.ClassStatus is YogaClassStatus.Cancelled or YogaClassStatus.Completed)
            return Result<YogaSessionResponse>.Failure("Không thể thêm buổi học vào lớp đã đóng.", "YOGA_CLASS_CLOSED", 409);
        if (request.ScheduledDate < yogaClass.StartDate || request.ScheduledDate > yogaClass.EndDate)
            return Result<YogaSessionResponse>.Failure(
                $"Ngày học phải nằm trong khoảng {yogaClass.StartDate:dd/MM/yyyy} đến {yogaClass.EndDate:dd/MM/yyyy}.",
                "YOGA_SESSION_OUTSIDE_CLASS");
        if (YogaTime.ToUtc(request.ScheduledDate, request.StartTime) <= _clock.GetUtcNow().UtcDateTime)
            return Result<YogaSessionResponse>.Failure("Buổi học không thể bắt đầu trong quá khứ.", "YOGA_SESSION_IN_PAST");
        // GBR-77 only for new or re-timed sessions: a substitute instructor or room can still be set close to the day.
        if (yogaClass.ClassStatus != YogaClassStatus.Draft &&
            (request.ScheduledDate != existing?.ScheduledDate || request.StartTime != existing.StartTime) &&
            request.ScheduledDate < YogaTime.Today(_clock).AddDays(PublishLeadDays))
            return Result<YogaSessionResponse>.Failure(
                $"Lớp đã được công bố. Buổi học mới hoặc được dời phải cách hôm nay ít nhất {PublishLeadDays} ngày.",
                "YOGA_PUBLISH_TOO_LATE");   // GBR-77
        if ((int)(request.EndTime - request.StartTime).TotalMinutes != yogaClass.DurationMinutes)
            return Result<YogaSessionResponse>.Failure(
                $"Mỗi buổi học của lớp này dài {yogaClass.DurationMinutes} phút.", "YOGA_SESSION_DURATION");

        var studio = await _repository.GetStudioAsync(request.YogaStudioId, cancellationToken);
        if (studio is null || !studio.IsActive)
            return Result<YogaSessionResponse>.Failure("Phòng yoga không khả dụng.", "YOGA_STUDIO_UNAVAILABLE");
        if (studio.Capacity < yogaClass.MaxParticipants)
            return Result<YogaSessionResponse>.Failure(
                $"Phòng có {studio.Capacity} thảm nhưng lớp cho phép {yogaClass.MaxParticipants} học viên.",
                "YOGA_STUDIO_TOO_SMALL");

        var instructorId = string.IsNullOrWhiteSpace(request.InstructorUserId) ? yogaClass.InstructorUserId : request.InstructorUserId.Trim();
        if (instructorId != yogaClass.InstructorUserId &&
            !await _repository.UserHasRoleAsync(instructorId, InstructorRole, cancellationToken))
            return Result<YogaSessionResponse>.Failure("Người được chọn không phải huấn luyện viên yoga.", "YOGA_INVALID_INSTRUCTOR");

        var sameDay = (await _repository.GetActiveSessionsOnDateAsync(request.ScheduledDate, cancellationToken))
            .Where(s => s.Id != existing?.Id)
            .ToArray();
        var conflict = FindConflict(request.YogaStudioId, instructorId, request.StartTime, request.EndTime, sameDay);
        var now = _clock.GetUtcNow().UtcDateTime;
        if (conflict is null &&
            (await _repository.GetLearningPtSessionsOnDateAsync(instructorId, request.ScheduledDate, now, cancellationToken))
                .Any(s => PersonalTrainingRules.Overlaps(request.StartTime, request.EndTime, s.StartTime, s.EndTime)))
            conflict = "Huấn luyện viên đang có buổi tập PT trong khung giờ này.";
        if (conflict is null && yogaClass.ClassStatus != YogaClassStatus.Draft &&
            (existing is null || existing.ScheduledDate != request.ScheduledDate ||
             existing.StartTime != request.StartTime || existing.EndTime != request.EndTime))
        {
            var affected = await _repository.CountBookedMembersWithPtConflictAsync(yogaClass.Id, request.ScheduledDate,
                request.StartTime, request.EndTime, now, cancellationToken);
            if (affected > 0)
                conflict = $"Khung giờ này trùng lịch học hoặc dạy PT của {affected} học viên đã đăng ký lớp. Vui lòng chọn giờ khác.";
        }
        return conflict is null
            ? null
            : Result<YogaSessionResponse>.Failure(conflict, "YOGA_SESSION_CONFLICT", 409);
    }

    /// <summary>
    /// GBR-74: no overlap in the same studio or with the same instructor. GBR-75: 15-minute gap in the same studio.
    /// Cancelled sessions must already be excluded by the caller (GBR-76).
    /// </summary>
    public static string? FindConflict(
        int studioId, string instructorUserId, TimeOnly start, TimeOnly end, IEnumerable<YogaClassSchedule> sameDaySessions)
    {
        foreach (var other in sameDaySessions)
        {
            if (other.YogaStudioId == studioId &&
                start < other.EndTime.AddMinutes(StudioGapMinutes) && other.StartTime < end.AddMinutes(StudioGapMinutes))
                return $"Phòng đang được dùng từ {other.StartTime:HH\\:mm} đến {other.EndTime:HH\\:mm}. Hãy để cách ít nhất {StudioGapMinutes} phút giữa các buổi.";

            var otherInstructor = other.InstructorUserId ?? other.YogaClass?.InstructorUserId;
            if (otherInstructor == instructorUserId && start < other.EndTime && other.StartTime < end)
                return $"Huấn luyện viên đã có lớp từ {other.StartTime:HH\\:mm} đến {other.EndTime:HH\\:mm}.";
        }
        return null;
    }

    private static void MarkCancelled(YogaClassSchedule session, DateTime now)
    {
        session.ScheduleStatus = YogaScheduleStatus.Cancelled;
        session.CancelledAt = now;
        session.UpdatedAt = now;
    }

    private static IEnumerable<string> ConfirmedMembers(YogaClass yogaClass) =>
        yogaClass.Bookings.Where(b => b.BookingStatus == YogaBookingStatus.Confirmed).Select(b => b.MemberUserId);

    private static bool Matches(YogaClassSchedule s, YogaScheduleQuery query) =>
        (string.IsNullOrWhiteSpace(query.InstructorUserId) || InstructorOf(s, s.YogaClass) == query.InstructorUserId) &&
        (string.IsNullOrWhiteSpace(query.DifficultyLevel) ||
         string.Equals(s.YogaClass.DifficultyLevel, query.DifficultyLevel.Trim(), StringComparison.OrdinalIgnoreCase)) &&
        (query.YogaClassTypeId is null || s.YogaClass.YogaClassTypeId == query.YogaClassTypeId);

    private (DateOnly From, DateOnly To) Range(YogaScheduleQuery query)
    {
        var today = YogaTime.Today(_clock);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var from = query.From ?? monday;
        return (from, query.To ?? from.AddDays(6));
    }

    private async Task<Result<YogaSessionResponse>> SessionResponseAsync(int id, int statusCode, CancellationToken cancellationToken)
    {
        var session = await _repository.GetSessionAsync(id, cancellationToken);
        if (session is null)
            return SessionNotFound();
        var names = await _repository.GetUserNamesAsync([InstructorOf(session, session.YogaClass)], cancellationToken);
        return Result<YogaSessionResponse>.Success(ToResponse(session, session.YogaClass, names), statusCode);
    }

    // ── Mapping ──────────────────────────────────────────────────

    private static string InstructorOf(YogaClassSchedule s, YogaClass c) => s.InstructorUserId ?? c.InstructorUserId;

    private static void Apply(YogaClass c, YogaClassRequest r)
    {
        c.YogaClassTypeId = r.YogaClassTypeId;
        c.ClassName = r.ClassName.Trim();
        c.Description = Clean(r.Description);
        c.InstructorUserId = r.InstructorUserId.Trim();
        c.DifficultyLevel = Normalize(r.DifficultyLevel);
        c.SessionsPerWeek = r.SessionsPerWeek;
        c.MinParticipants = r.MinParticipants;
        c.MaxParticipants = r.MaxParticipants;
        c.DurationMinutes = r.DurationMinutes;
        c.RegistrationDeadline = DateTime.SpecifyKind(r.RegistrationDeadline.ToUniversalTime(), DateTimeKind.Utc);
        c.StartDate = r.StartDate;
        c.EndDate = r.EndDate;
        c.ImageUrl = Clean(r.ImageUrl);
    }

    private static void ApplySession(YogaClassSchedule s, YogaSessionRequest r, YogaClass c)
    {
        s.YogaStudioId = r.YogaStudioId;
        s.ScheduledDate = r.ScheduledDate;
        s.StartTime = r.StartTime;
        s.EndTime = r.EndTime;
        var instructor = string.IsNullOrWhiteSpace(r.InstructorUserId) ? null : r.InstructorUserId.Trim();
        s.InstructorUserId = instructor == c.InstructorUserId ? null : instructor;
    }

    private static string Normalize(string difficulty) =>
        Contracts.Yoga.Validators.YogaRules.DifficultyLevels.First(d => d.Equals(difficulty.Trim(), StringComparison.OrdinalIgnoreCase));

    private static YogaClassTypeResponse ToResponse(YogaClassType t) => new(t.Id, t.TypeName, t.Description);

    private YogaClassResponse ClassResponse(YogaClass c) => ClassResponse(c, false);

    private YogaClassResponse ClassResponse(YogaClass c, bool canReopen) => new(
        c.Id, c.YogaClassTypeId, c.YogaClassType?.TypeName ?? string.Empty, c.ClassName, c.Description,
        c.InstructorUserId, c.Instructor?.FullName ?? string.Empty, c.DifficultyLevel, c.SessionsPerWeek,
        c.MinParticipants, c.MaxParticipants, c.DurationMinutes, c.RegistrationDeadline, c.StartDate, c.EndDate,
        c.ClassStatus.ToString(), c.ImageUrl, c.Schedules.Count(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled),
        Phase(c),
        c.CancellationReason,
        c.OriginalClassId,
        canReopen);

    private string? Phase(YogaClass c) => PhaseOf(c, YogaTime.LocalNow(_clock));

    /// <summary>Phase of an Open/Full class (GBR-146) at gym-local <paramref name="localNow"/>; null for other statuses.</summary>
    public static string? PhaseOf(YogaClass c, DateTime localNow) =>
        c.ClassStatus is not (YogaClassStatus.Open or YogaClassStatus.Full) ? null
        : IsCompleted(c, localNow) ? YogaClassPhase.Completed
        : HasStarted(c, localNow) ? YogaClassPhase.InProgress
        : c.Bookings.Count(b => b.BookingStatus == YogaBookingStatus.Confirmed) >= c.MinParticipants ? YogaClassPhase.NotStarted
        : YogaClassPhase.Published;

    /// <summary>True once the last session that is not cancelled has ended (gym-local time).</summary>
    public static bool IsCompleted(YogaClass yogaClass, DateTime localNow)
    {
        var active = yogaClass.Schedules.Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled).ToArray();
        return active.Length > 0 && active.All(s => s.ScheduledDate.ToDateTime(s.EndTime) <= localNow);
    }

    private static YogaSessionResponse ToResponse(YogaClassSchedule s, YogaClass c, IReadOnlyDictionary<string, string> names)
    {
        var instructor = InstructorOf(s, c);
        var confirmed = c.Bookings.Count(b => b.BookingStatus == YogaBookingStatus.Confirmed);
        return new YogaSessionResponse(
            s.Id, c.Id, c.ClassName, c.YogaClassType?.TypeName ?? string.Empty, c.DifficultyLevel,
            s.YogaStudioId, s.YogaStudio?.StudioName ?? string.Empty, s.YogaStudio?.FloorNumber ?? 0,
            instructor, names.GetValueOrDefault(instructor, string.Empty),
            s.ScheduledDate, s.StartTime, s.EndTime, s.ScheduleStatus.ToString(), c.ClassStatus.ToString(),
            c.MaxParticipants, confirmed, Math.Max(0, c.MaxParticipants - confirmed),
            s.AttendanceSubmittedAt, YogaAttendanceService.SubmittedLate(s),
            DateTime.SpecifyKind(c.RegistrationDeadline, DateTimeKind.Utc),
            CancellationReason: s.CancellationReason);
    }

    private static string Describe(YogaClass c) =>
        $"Name={c.ClassName}; Type={c.YogaClassTypeId}; Instructor={c.InstructorUserId}; Difficulty={c.DifficultyLevel}; " +
        $"Participants={c.MinParticipants}-{c.MaxParticipants}; Duration={c.DurationMinutes}; " +
        $"Dates={c.StartDate:yyyy-MM-dd}..{c.EndDate:yyyy-MM-dd}; Deadline={c.RegistrationDeadline:O}; Status={c.ClassStatus}" +
        (c.OriginalClassId is null ? "" : $"; ReopenedFrom={c.OriginalClassId}") +
        (c.CancellationReason is null ? "" : $"; Reason={c.CancellationReason}");

    private static string Describe(YogaClassSchedule s) =>
        $"Class={s.YogaClassId}; Studio={s.YogaStudioId}; Date={s.ScheduledDate:yyyy-MM-dd}; " +
        $"Time={s.StartTime:HH\\:mm}-{s.EndTime:HH\\:mm}; Instructor={s.InstructorUserId ?? "(class)"}; Status={s.ScheduleStatus}" +
        (s.CancellationReason is null ? "" : $"; Reason={s.CancellationReason}");

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<T> ClassNotFound<T>() => Result<T>.Failure("Không tìm thấy lớp yoga.", "YOGA_CLASS_NOT_FOUND", 404);

    private static Result<YogaSessionResponse> SessionNotFound() =>
        Result<YogaSessionResponse>.Failure("Không tìm thấy buổi học yoga.", "YOGA_SESSION_NOT_FOUND", 404);

    private static Result<YogaClassTypeResponse> TypeNameTaken() =>
        Result<YogaClassTypeResponse>.Failure("Đã có loại lớp trùng tên.", "YOGA_TYPE_NAME_TAKEN", 409);
}
