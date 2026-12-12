using System.Globalization;
using VFMS.Application.Interfaces;
using VFMS.Contracts.Common;
using VFMS.Contracts.Yoga;
using VFMS.Contracts.Yoga.Validators;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

/// <summary>
/// UC-38 Book Yoga Class &amp; Reserve Mat. Booking is per class (ERD): one confirmed booking holds a mat for every
/// session of the class. Seat count, mat and duplicate checks run under a per-class lock.
/// </summary>
public sealed class YogaBookingService : IYogaBookingService
{
    public static readonly TimeSpan NoShowWindow = TimeSpan.FromDays(30);   // GBR-84
    public static readonly TimeSpan Suspension = TimeSpan.FromDays(7);
    public const int NoShowLimit = 3;
    public static readonly TimeSpan LateCancellationCutoff = TimeSpan.FromHours(2);   // GBR-83
    public const string RegistrationClosedCancelMessage = "Lớp đã hết hạn đăng ký nên không thể hủy đặt chỗ nữa.";   // MSG-62

    private readonly IYogaBookingRepository _repository;
    private readonly TimeProvider _clock;

    public YogaBookingService(IYogaBookingRepository repository, TimeProvider clock)
    {
        _repository = repository;
        _clock = clock;
    }

    public async Task<Result<YogaMatMapResponse>> GetMatMapAsync(int classId, CancellationToken cancellationToken = default)
    {
        var yogaClass = await _repository.GetClassAsync(classId, cancellationToken);
        if (yogaClass is null || yogaClass.ClassStatus is not (YogaClassStatus.Open or YogaClassStatus.Full) ||
            !await _repository.IsActiveInstructorAsync(yogaClass.InstructorUserId, cancellationToken))
            return NotFound<YogaMatMapResponse>();
        var taken = Confirmed(yogaClass).Where(b => b.MatNumber is not null).Select(b => b.MatNumber!.Value).Order().ToList();
        return Result<YogaMatMapResponse>.Success(new YogaMatMapResponse(classId, yogaClass.MaxParticipants, taken));
    }

    public async Task<Result<YogaBookingResponse>> BookAsync(
        string memberUserId, YogaBookingRequest request, CancellationToken cancellationToken = default)
    {
        Result<YogaBookingResponse> result = null!;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            await _repository.LockClassAsync(request.YogaClassId, cancellationToken);
            result = await BookLockedAsync(memberUserId, request, cancellationToken);
        }, cancellationToken);
        return result;
    }

    private async Task<Result<YogaBookingResponse>> BookLockedAsync(
        string memberUserId, YogaBookingRequest request, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var yogaClass = await _repository.GetClassAsync(request.YogaClassId, cancellationToken);
        if (yogaClass is null || yogaClass.ClassStatus is YogaClassStatus.Draft ||
            !await _repository.IsActiveInstructorAsync(yogaClass.InstructorUserId, cancellationToken))   // hidden class
            return NotFound<YogaBookingResponse>();

        // Precondition: an active yoga plan (MSG-31) whose level covers this class (a plan books its level and the ones below).
        var memberships = await _repository.GetMembershipsAsync(memberUserId, cancellationToken);
        if (MembershipRules.Usable(memberships, YogaTime.Today(_clock), ComponentType.YOGA) is null)
            return Result<YogaBookingResponse>.Failure(
                "Bạn cần có gói hội viên còn hiệu lực để đặt lớp Yoga hoặc buổi tập PT.", "MEMBERSHIP_REQUIRED", 403);
        var membership = MembershipRules.Usable(
            memberships.Where(m => YogaRules.PlanCovers(m.PackageComponent.YogaDifficultyLevel, yogaClass.DifficultyLevel)),
            YogaTime.Today(_clock), ComponentType.YOGA);   // the booking records the purchase it uses
        if (membership is null)
            return Result<YogaBookingResponse>.Failure(
                $"Gói yoga của bạn chưa bao gồm lớp {YogaRules.LevelLabel(yogaClass.DifficultyLevel)}. Hãy mua gói có độ khó cao hơn để được đăng ký.",
                "YOGA_LEVEL_NOT_COVERED", 403);

        if (SuspendedUntil(await _repository.GetNoShowTimesAsync(memberUserId, now - NoShowWindow - Suspension, cancellationToken), now) is { } until)
            return Result<YogaBookingResponse>.Failure(
                string.Create(CultureInfo.InvariantCulture,
                    $"Bạn không thể đặt lớp yoga đến {until + YogaTime.GymOffset:dd/MM/yyyy HH:mm} vì đã vắng mặt {NoShowLimit} lần trong 30 ngày."),
                "YOGA_BOOKING_SUSPENDED", 403);   // GBR-84

        if (yogaClass.ClassStatus is not (YogaClassStatus.Open or YogaClassStatus.Full) || now >= yogaClass.RegistrationDeadline)
            return Result<YogaBookingResponse>.Failure("Lớp học này đã hết hạn đăng ký.", "REGISTRATION_CLOSED", 409);   // GBR-78

        var confirmed = Confirmed(yogaClass).ToList();
        if (confirmed.Any(b => b.MemberUserId == memberUserId))   // GBR-79
            return Result<YogaBookingResponse>.Failure(
                "Bạn đã có lớp học hoặc buổi tập khác trong khung giờ này.", "ALREADY_BOOKED", 409);   // MSG-32

        var waitlist = await _repository.GetWaitlistAsync(yogaClass.Id, cancellationToken);
        var myWaitlistEntry = waitlist.FirstOrDefault(w => w.MemberUserId == memberUserId);

        if (confirmed.Count >= yogaClass.MaxParticipants)
            return myWaitlistEntry is not null
                ? Result<YogaBookingResponse>.Failure(
                    $"Lớp vẫn đang đủ chỗ. Bạn đang ở vị trí số {myWaitlistEntry.Position} trong danh sách chờ.", "ALREADY_WAITLISTED", 409)
                : await JoinWaitlistAsync(memberUserId, yogaClass, waitlist, now, cancellationToken);

        if (await HasPtConflictAsync(memberUserId, yogaClass, now, cancellationToken))
            return Result<YogaBookingResponse>.Failure(
                "Lịch lớp Yoga trùng lịch PT của bạn.", "YOGA_MEMBER_SCHEDULE_CONFLICT", 409);

        var taken = confirmed.Where(b => b.MatNumber is not null).Select(b => b.MatNumber!.Value).ToHashSet();
        var mat = request.MatNumber ?? Enumerable.Range(1, yogaClass.MaxParticipants).FirstOrDefault(n => !taken.Contains(n));
        if (mat > yogaClass.MaxParticipants)
            return Result<YogaBookingResponse>.Failure(
                $"Hãy chọn thảm từ 1 đến {yogaClass.MaxParticipants}.", "INVALID_MAT", 400);
        if (mat == 0 || taken.Contains(mat))
            return Result<YogaBookingResponse>.Failure(
                "Vị trí thảm này vừa được hội viên khác đặt. Vui lòng chọn thảm khác.", "MAT_TAKEN", 409);   // MSG-33

        var booking = new YogaBooking
        {
            YogaClassId = yogaClass.Id,
            OrderItemId = membership.OrderItemId,
            MemberUserId = memberUserId,
            MatNumber = mat,
            BookedAt = now,
            BookingStatus = YogaBookingStatus.Confirmed
        };
        _repository.Add(booking);
        if (myWaitlistEntry is not null)
            myWaitlistEntry.WaitlistStatus = YogaWaitlistStatus.Promoted;   // a waiting member who booked a free seat leaves the queue
        if (confirmed.Count + 1 >= yogaClass.MaxParticipants)
            yogaClass.ClassStatus = YogaClassStatus.Full;   // GBR-80
        // GBR-21: booking confirmations are in-app only.
        var notice = AuditedWriter.Notify(memberUserId, null, "Đặt lớp yoga thành công",
            $"Bạn đã đặt lớp {yogaClass.ClassName}, thảm số {mat}.", nameof(YogaClass), NotificationType.YogaBookingConfirmed);
        notice.EntityId = yogaClass.Id;
        _repository.Add(notice);
        await _repository.SaveChangesAsync(cancellationToken);
        return Result<YogaBookingResponse>.Success(new YogaBookingResponse(
            booking.Id, yogaClass.Id, yogaClass.ClassName, "Confirmed", mat, null, "Đặt lớp yoga thành công."), 201);   // MSG-04
    }

    private async Task<bool> HasPtConflictAsync(string memberUserId, YogaClass yogaClass, DateTime now,
        CancellationToken cancellationToken)
    {
        var sessions = yogaClass.Schedules.Where(s =>
            s.ScheduleStatus is YogaScheduleStatus.Scheduled or YogaScheduleStatus.Ongoing &&
            YogaTime.ToUtc(s.ScheduledDate, s.EndTime) > now).ToList();
        if (sessions.Count == 0)
            return false;
        var pt = await _repository.GetMemberPtSessionsAsync(memberUserId,
            sessions.Min(s => s.ScheduledDate), sessions.Max(s => s.ScheduledDate), now, cancellationToken);
        return sessions.Any(yoga => pt.Any(s => s.SessionDate == yoga.ScheduledDate &&
            PersonalTrainingRules.Overlaps(yoga.StartTime, yoga.EndTime, s.StartTime, s.EndTime)));
    }

    public async Task<Result<YogaMyPlanResponse>> GetMyPlanAsync(string userId, CancellationToken cancellationToken = default)
    {
        var today = YogaTime.Today(_clock);
        var plans = (await _repository.GetMembershipsAsync(userId, cancellationToken))
            .Where(m => MembershipRules.Usable([m], today, ComponentType.YOGA) is not null)
            .Select(m => m.PackageComponent.YogaDifficultyLevel)
            .ToList();
        var busy = await BusyClassesAsync(userId, today, cancellationToken);
        return Result<YogaMyPlanResponse>.Success(plans.Count == 0 ? new(false, null, busy)
            : plans.Any(l => l is null) ? new(true, null, busy)   // an old plan without a level books every class
            : new(true, plans.MaxBy(YogaRules.LevelRank), busy));
    }

    /// <summary>Classes with a session that overlaps one of the user's PT sessions (learn or teach), with the first such date.</summary>
    private async Task<Dictionary<int, DateOnly>?> BusyClassesAsync(string userId, DateOnly today, CancellationToken cancellationToken)
    {
        var sessions = await _repository.GetUpcomingSessionsAsync(today, cancellationToken);
        if (sessions.Count == 0)
            return null;
        var pt = await _repository.GetMemberPtSessionsAsync(userId, today, sessions.Max(s => s.ScheduledDate),
            _clock.GetUtcNow().UtcDateTime, cancellationToken);
        var busy = sessions.Where(yoga => pt.Any(s => s.SessionDate == yoga.ScheduledDate &&
            PersonalTrainingRules.Overlaps(yoga.StartTime, yoga.EndTime, s.StartTime, s.EndTime)))
            .GroupBy(s => s.YogaClassId).ToDictionary(g => g.Key, g => g.Min(s => s.ScheduledDate));
        return busy.Count == 0 ? null : busy;
    }

    public async Task<Result<MyYogaBookingsResponse>> GetMyBookingsAsync(string memberUserId, CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var bookings = await _repository.GetMemberBookingsAsync(memberUserId, cancellationToken);
        var memberships = await _repository.GetMembershipsAsync(memberUserId, cancellationToken);

        var upcoming = bookings
            .Where(b => b.BookingStatus == YogaBookingStatus.Confirmed)
            .Select(b => (Booking: b, Next: NextSession(b.YogaClass, now)))
            .Where(x => x.Next is not null)
            .OrderBy(x => x.Next!.ScheduledDate).ThenBy(x => x.Next!.StartTime)
            .Select(x => new MyYogaBookingResponse(x.Booking.Id, x.Booking.YogaClassId, x.Booking.YogaClass.ClassName,
                x.Next!.ScheduledDate, x.Next.StartTime, x.Next.EndTime, x.Next.YogaStudio.StudioName, x.Booking.MatNumber, "Confirmed",
                !MembershipRules.CoversYogaClass(memberships, x.Booking.YogaClass.DifficultyLevel, x.Next.ScheduledDate),
                x.Booking.YogaClass.DifficultyLevel,
                now < x.Booking.YogaClass.RegistrationDeadline))   // GBR-83: cancel only while registration is open
            .ToList();

        // Past tab: sessions that started while the member held the booking.
        var past = bookings
            .SelectMany(b => b.YogaClass.Schedules
                .Where(s => s.ScheduleStatus != YogaScheduleStatus.Cancelled)
                .Select(s => (Booking: b, Session: s, Start: YogaTime.ToUtc(s.ScheduledDate, s.StartTime)))
                .Where(x => x.Start <= now && x.Start >= x.Booking.BookedAt &&
                            (x.Booking.CancelledAt is null || x.Start <= x.Booking.CancelledAt ||
                             x.Booking.Attendances.Any(a => a.YogaClassScheduleId == x.Session.Id))))
            .OrderByDescending(x => x.Start)
            .Select(x => new MyYogaPastSessionResponse(x.Session.Id, x.Booking.YogaClass.ClassName, x.Session.ScheduledDate,
                x.Session.StartTime, x.Session.YogaStudio.StudioName,
                ResultOf(x.Booking.Attendances.FirstOrDefault(a => a.YogaClassScheduleId == x.Session.Id)), x.Booking.YogaClassId))
            .ToList();

        var waitlist = (await _repository.GetMemberWaitlistAsync(memberUserId, cancellationToken))
            .Select(w => new MyYogaWaitlistResponse(w.YogaClassSchedule.YogaClassId, w.YogaClassSchedule.YogaClass.ClassName,
                w.Position))
            .ToList();
        // Classes the gym cancelled while the member held a seat (GBR-146, GBR-81), so they see why; hidden once the class would have ended.
        // The class cancel closes the seat in the same save; SaveChanges restamps UpdatedAt a moment later, hence the window.
        // A seat the member gave up earlier is older than that, and none can be given up after the class is cancelled.
        var today = YogaTime.Today(_clock);
        var cancelled = bookings
            .Where(b => b.BookingStatus == YogaBookingStatus.Cancelled && b.YogaClass.ClassStatus == YogaClassStatus.Cancelled &&
                        b.CancelledAt >= b.YogaClass.UpdatedAt.AddMinutes(-1) && b.YogaClass.EndDate >= today)
            .OrderByDescending(b => b.CancelledAt)
            .Select(b => new MyYogaCancelledClassResponse(b.YogaClassId, b.YogaClass.ClassName, b.YogaClass.CancellationReason,
                DateTime.SpecifyKind(b.CancelledAt!.Value, DateTimeKind.Utc)))
            .ToList();
        // An empty result is still 200; the screen shows MSG-01 "No matching records found."
        return Result<MyYogaBookingsResponse>.Success(new MyYogaBookingsResponse(upcoming, past, waitlist, cancelled));
    }

    private static string ResultOf(YogaAttendance? attendance) => attendance?.AttendanceStatus switch
    {
        YogaAttendanceStatus.Present => "Attended",
        YogaAttendanceStatus.NoShow or YogaAttendanceStatus.Absent => "No-show",
        _ => "Not recorded"
    };

    public async Task<Result<YogaBookingResponse>> CancelAsync(
        string memberUserId, int bookingId, CancelYogaBookingRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await _repository.GetBookingAsync(bookingId, cancellationToken);
        if (booking is null || booking.MemberUserId != memberUserId || booking.BookingStatus != YogaBookingStatus.Confirmed)
            return Result<YogaBookingResponse>.Failure("Không tìm thấy lượt đặt lớp yoga.", "YOGA_BOOKING_NOT_FOUND", 404);

        Result<YogaBookingResponse> result = null!;
        await _repository.ExecuteInTransactionAsync(async () =>
        {
            await _repository.LockClassAsync(booking.YogaClassId, cancellationToken);
            result = await CancelLockedAsync(booking, request, cancellationToken);
        }, cancellationToken);
        return result;
    }

    private async Task<Result<YogaBookingResponse>> CancelLockedAsync(
        YogaBooking booking, CancelYogaBookingRequest request, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var yogaClass = (await _repository.GetClassAsync(booking.YogaClassId, cancellationToken))!;
        // GBR-83: a booking can be cancelled only while registration is open; after that a missed lesson is simply an absence.
        if (now >= yogaClass.RegistrationDeadline)
            return Result<YogaBookingResponse>.Failure(RegistrationClosedCancelMessage, "YOGA_CANCEL_REGISTRATION_CLOSED", 409);   // MSG-62
        var next = NextSession(yogaClass, now);
        if (next is null)
            return Result<YogaBookingResponse>.Failure("Lớp này không còn buổi học sắp tới để hủy.", "NO_UPCOMING_SESSION", 409);

        // GBR-83: free up to 2 hours before the next session (only possible when a lesson starts before the deadline);
        // later only after the member accepts MSG-34.
        var late = YogaTime.ToUtc(next.ScheduledDate, next.StartTime) - now < LateCancellationCutoff;
        if (late && !request.ConfirmLateCancellation)
            return Result<YogaBookingResponse>.Failure(
                "Phải hủy lớp trước giờ bắt đầu ít nhất 2 giờ. Hủy muộn sẽ bị tính là một lần vắng mặt.",
                "LATE_CANCELLATION_CONFIRM", 409);   // MSG-34

        booking.BookingStatus = YogaBookingStatus.Cancelled;
        booking.CancelledAt = now;
        // A late cancellation counts as a no-show of that session (GBR-83, GBR-84), unless attendance (e.g. a QR scan,
        // UC-42) already marked this booking; the session lock keeps that check and the attendance writes in order.
        // A booking on hold (plan ended, TC-YEXP) can't be attended, so cancelling it late is not a no-show either.
        var onHold = !MembershipRules.CoversYogaClass(
            await _repository.GetMembershipsAsync(booking.MemberUserId, cancellationToken), yogaClass.DifficultyLevel, next.ScheduledDate);
        await _repository.LockSessionAsync(next.Id, cancellationToken);
        if (late && !onHold && !(await _repository.GetSessionAsync(next.Id, cancellationToken))!.Attendances.Any(a => a.YogaBookingId == booking.Id))
            _repository.Add(new YogaAttendance
            {
                YogaClassScheduleId = next.Id,
                YogaBookingId = booking.Id,
                MemberUserId = booking.MemberUserId,
                InstructorUserId = next.InstructorUserId ?? yogaClass.InstructorUserId,
                AttendanceStatus = YogaAttendanceStatus.NoShow,
                RecordedAt = now
            });
        if (yogaClass.ClassStatus == YogaClassStatus.Full)
            yogaClass.ClassStatus = YogaClassStatus.Open;   // the seat is free again

        // GBR-82: while registration is open the freed seat goes straight to the first waiting member who could book it.
        if (now < yogaClass.RegistrationDeadline)
            await PlaceFirstWaitingAsync(yogaClass, booking.MatNumber, next, now, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);

        var message = "Cập nhật đặt lớp yoga thành công.";   // MSG-03
        if (late && SuspendedUntil(await _repository.GetNoShowTimesAsync(booking.MemberUserId, now - NoShowWindow - Suspension, cancellationToken), now) is { } until)
            message += string.Create(CultureInfo.InvariantCulture,
                $" Đây là lần vắng mặt thứ ba trong 30 ngày nên bạn bị khóa đặt lớp yoga đến {until + YogaTime.GymOffset:dd/MM/yyyy HH:mm}.");
        return Result<YogaBookingResponse>.Success(new YogaBookingResponse(
            booking.Id, yogaClass.Id, yogaClass.ClassName, "Cancelled", booking.MatNumber, null, message));
    }

    /// <summary>
    /// GBR-82: books the freed seat (the same mat when it is free) for the first waiting member, in queue order, who has a
    /// usable plan covering the class and its next session (GBR-133, GBR-143) and no booking ban (GBR-84), and tells them (MSG-60).
    /// Members who can't take it keep their place. Runs inside the cancellation's class lock.
    /// </summary>
    private async Task PlaceFirstWaitingAsync(
        YogaClass yogaClass, int? freedMat, YogaClassSchedule next, DateTime now, CancellationToken cancellationToken)
    {
        var confirmed = Confirmed(yogaClass).ToList();
        if (confirmed.Count >= yogaClass.MaxParticipants)
            return;
        foreach (var waiting in await _repository.GetWaitlistAsync(yogaClass.Id, cancellationToken))
        {
            if (confirmed.Any(b => b.MemberUserId == waiting.MemberUserId))
                continue;
            if (await HasPtConflictAsync(waiting.MemberUserId, yogaClass, now, cancellationToken))
                continue;
            var memberships = await _repository.GetMembershipsAsync(waiting.MemberUserId, cancellationToken);
            var plan = MembershipRules.Usable(
                memberships.Where(m => YogaRules.PlanCovers(m.PackageComponent.YogaDifficultyLevel, yogaClass.DifficultyLevel)),
                YogaTime.Today(_clock), ComponentType.YOGA);
            if (plan is null || !MembershipRules.CoversYogaClass(memberships, yogaClass.DifficultyLevel, next.ScheduledDate) ||
                SuspendedUntil(await _repository.GetNoShowTimesAsync(waiting.MemberUserId, now - NoShowWindow - Suspension, cancellationToken), now) is not null)
                continue;

            var taken = confirmed.Where(b => b.MatNumber is not null).Select(b => b.MatNumber!.Value).ToHashSet();
            var mat = freedMat is { } m && !taken.Contains(m) ? m : Enumerable.Range(1, yogaClass.MaxParticipants).First(n => !taken.Contains(n));
            _repository.Add(new YogaBooking
            {
                YogaClassId = yogaClass.Id,
                OrderItemId = plan.OrderItemId,
                MemberUserId = waiting.MemberUserId,
                MatNumber = mat,
                BookedAt = now,
                BookingStatus = YogaBookingStatus.Confirmed
            });
            waiting.WaitlistStatus = YogaWaitlistStatus.Promoted;
            waiting.NotifiedAt = now;
            if (confirmed.Count + 1 >= yogaClass.MaxParticipants)
                yogaClass.ClassStatus = YogaClassStatus.Full;   // GBR-80
            var notice = AuditedWriter.Notify(waiting.MemberUserId, null, "Bạn đã có chỗ trong lớp yoga",
                $"Lớp {yogaClass.ClassName} vừa có chỗ trống nên bạn đã được xếp vào lớp từ danh sách chờ (thảm số {mat}).",
                nameof(YogaClass), NotificationType.YogaBookingConfirmed);   // MSG-60
            notice.EntityId = yogaClass.Id;
            _repository.Add(notice);
            return;
        }
    }

    /// <summary>
    /// GBR-80/82: a full class queues the member without payment. The ERD keys the waitlist to a session, so the entry
    /// is attached to the class's next upcoming session; queue order is per class.
    /// </summary>
    private async Task<Result<YogaBookingResponse>> JoinWaitlistAsync(
        string memberUserId, YogaClass yogaClass, IReadOnlyList<YogaWaitlist> waitlist, DateTime now, CancellationToken cancellationToken)
    {
        var next = NextSession(yogaClass, now);
        if (next is null)
            return Result<YogaBookingResponse>.Failure("Lớp học này đã hết hạn đăng ký.", "REGISTRATION_CLOSED", 409);
        var entry = new YogaWaitlist
        {
            YogaClassScheduleId = next.Id,
            MemberUserId = memberUserId,
            Position = waitlist.Select(w => w.Position).DefaultIfEmpty(0).Max() + 1,
            JoinedAt = now
        };
        _repository.Add(entry);
        await _repository.SaveChangesAsync(cancellationToken);
        return Result<YogaBookingResponse>.Success(new YogaBookingResponse(
            null, yogaClass.Id, yogaClass.ClassName, "Waitlisted", null, entry.Position,
            $"Lớp đã đủ chỗ. Bạn ở vị trí số {entry.Position} trong danh sách chờ; khi có chỗ trống bạn sẽ được tự động xếp vào lớp và nhận thông báo."), 202);
    }

    /// <summary>GBR-84: end of the booking ban if some no-show in the last 7 days was the 3rd within 30 days, else null.</summary>
    public static DateTime? SuspendedUntil(IReadOnlyList<DateTime> noShows, DateTime now) =>
        noShows
            .Where(x => x + Suspension > now && noShows.Count(y => y <= x && y > x - NoShowWindow) >= NoShowLimit)
            .Select(x => (DateTime?)(x + Suspension))
            .Max();

    internal static YogaClassSchedule? NextSession(YogaClass yogaClass, DateTime now) =>
        yogaClass.Schedules
            .Where(s => s.ScheduleStatus == YogaScheduleStatus.Scheduled && YogaTime.ToUtc(s.ScheduledDate, s.StartTime) > now)
            .MinBy(s => YogaTime.ToUtc(s.ScheduledDate, s.StartTime));

    private static IEnumerable<YogaBooking> Confirmed(YogaClass c) => c.Bookings.Where(b => b.BookingStatus == YogaBookingStatus.Confirmed);

    private static Result<T> NotFound<T>() => Result<T>.Failure("Không tìm thấy lớp yoga.", "YOGA_CLASS_NOT_FOUND", 404);
}
