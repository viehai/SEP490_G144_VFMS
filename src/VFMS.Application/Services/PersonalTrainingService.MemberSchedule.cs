using VFMS.Contracts.Common;
using VFMS.Contracts.PersonalTraining;

namespace VFMS.Application.Services;

public sealed partial class PersonalTrainingService
{
    public async Task<Result<IReadOnlyList<MemberTrainingSlot>>> MemberSchedule(string actor, DateOnly from, CancellationToken ct)
    {
        if (await Purchaser(actor, ct) is null)
            return Forbidden<IReadOnlyList<MemberTrainingSlot>>();
        if (from.DayOfWeek != DayOfWeek.Monday || from.DayNumber > DateOnly.MaxValue.DayNumber - 6)
            return Invalid<IReadOnlyList<MemberTrainingSlot>>("Chọn ngày thứ Hai bắt đầu tuần.");
        var through = from.AddDays(6);
        var pt = await repo.GetMemberTrainingSessionsAsync(actor, from, through, ct);
        var yoga = await repo.GetMemberYogaScheduleAsync(actor, from, through, ct);
        var now = Now;
        var schedule = pt.Select(s =>
        {
            var session = SessionResponse(s, now, actor);
            return new MemberTrainingSlot(s.Id, "PT", s.PTPurchaseId, s.SessionDate, s.StartTime, s.EndTime,
                "Buổi tập PT", s.PTUser.FullName, s.PTUser.Gym.GymName,
                session.IsAwaitingAttendance ? "AwaitingAttendance" : session.Status);
        }).Concat(yoga).OrderBy(s => s.Date).ThenBy(s => s.StartTime).ThenBy(s => s.ServiceType).ToArray();
        return Result<IReadOnlyList<MemberTrainingSlot>>.Success(schedule);
    }
}
