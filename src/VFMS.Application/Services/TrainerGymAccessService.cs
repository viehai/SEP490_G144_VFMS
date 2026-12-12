using VFMS.Application.Interfaces;
using VFMS.Contracts.CheckIn;
using VFMS.Contracts.Common;
using VFMS.Domain.Entities;
using VFMS.Domain.Enums;

namespace VFMS.Application.Services;

public sealed class TrainerGymAccessService(ICheckInRepository repository, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<TrainerGymAccessResponse>>> ListAsync(string managerId, CancellationToken ct)
    {
        if (await repository.GetManagerGymAsync(managerId, ct) is not { } gymId)
            return Forbidden<IReadOnlyList<TrainerGymAccessResponse>>();
        var trainers = await repository.GetGymTrainersAsync(gymId, ct);
        return Result<IReadOnlyList<TrainerGymAccessResponse>>.Success(trainers.Select(ToResponse).ToArray());
    }

    public Task<Result<TrainerGymAccessResponse>> SetAccessAsync(string managerId, string trainerId, bool enabled, CancellationToken ct) =>
        ChangeTrainerAsync(managerId, trainerId, async trainer =>
        {
            var wasEnabled = !trainer.TrainerGymAccessRevoked;
            if (wasEnabled != enabled)
            {
                trainer.TrainerGymAccessRevoked = !enabled;
                Audit(managerId, trainer, "TrainerGymAccess", wasEnabled.ToString(), enabled.ToString());
                repository.Add(new Notification
                {
                    RecipientUserId = trainer.UserId,
                    SenderUserId = managerId,
                    NotificationType = enabled ? "TrainerAccessRestored" : "TrainerAccessRevoked",
                    EntityType = "TrainerGymAccess",
                    EntityId = trainer.Id,
                    Title = enabled ? "Trainer Access đã được khôi phục" : "Trainer Access đã bị thu hồi",
                    Message = enabled
                        ? "Bạn được tập Gym miễn phí trong giờ mở cửa. Yoga và PT vẫn tính phí riêng."
                        : "Quyền tập Gym miễn phí của bạn đã kết thúc. Liên hệ quản lý nếu bạn cần hỗ trợ.",
                    NotifiedAt = clock.GetUtcNow().UtcDateTime
                });
                await repository.SaveChangesAsync(ct);
            }
            return Result<TrainerGymAccessResponse>.Success(ToResponse(trainer));
        }, ct);

    public Task<Result<EndTrainerEmploymentResponse>> EndEmploymentAsync(string managerId, string trainerId, CancellationToken ct) =>
        ChangeTrainerAsync(managerId, trainerId, async trainer =>
        {
            var previousRole = TrainerGymAccessRules.TrainerRoleOf(trainer)!;
            var role = await repository.ReturnTrainerToCustomerOrMemberAsync(trainer, YogaTime.Today(clock), ct);
            Audit(managerId, trainer, "EndTrainerEmployment", previousRole, role);
            await repository.SaveChangesAsync(ct);
            return Result<EndTrainerEmploymentResponse>.Success(new(trainerId, role));
        }, ct);

    private async Task<Result<T>> ChangeTrainerAsync<T>(string managerId, string trainerId,
        Func<ApplicationUser, Task<Result<T>>> change, CancellationToken ct)
    {
        if (await repository.GetManagerGymAsync(managerId, ct) is not { } gymId)
            return Forbidden<T>();

        return await repository.WithMemberVisitAsync(trainerId, trainer =>
            trainer is not null && trainer.GymId == gymId && TrainerGymAccessRules.TrainerRoleOf(trainer) is not null
                ? change(trainer)
                : Task.FromResult(Result<T>.Failure("Không tìm thấy huấn luyện viên đang làm việc tại phòng tập.",
                    "TRAINER_ACCESS_NOT_FOUND", 404)), ct);
    }

    private void Audit(string managerId, ApplicationUser trainer, string operation, string before, string after) =>
        repository.Add(new AuditLog
        {
            ActorUserId = managerId,
            ActionType = operation == "EndTrainerEmployment" ? AuditActionType.RoleChange : AuditActionType.Update,
            AuditEntity = $"{nameof(ApplicationUser)}:{trainer.UserId}",
            OldValue = before,
            NewValue = $"{operation}: {after}",
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });

    private static TrainerGymAccessResponse ToResponse(ApplicationUser trainer) =>
        new(trainer.UserId, trainer.FullName, TrainerGymAccessRules.TrainerRoleOf(trainer)!,
            !trainer.TrainerGymAccessRevoked, TrainerGymAccessRules.IsActiveAccount(trainer) &&
                trainer.TrainerProfile is not { IsActive: false });

    private static Result<T> Forbidden<T>() =>
        Result<T>.Failure("Cần quyền quản lý phòng tập để thực hiện thao tác này.", "TRAINER_ACCESS_FORBIDDEN", 403);
}

public static class TrainerGymAccessRules
{
    public const string YogaInstructor = "YogaInstructor";

    public static bool IsTrainerRole(string role) => role is nameof(UserRole.PT) or YogaInstructor;

    public static string? TrainerRoleOf(ApplicationUser user) => user.UserRoles
        .Select(assignment => assignment.Role.RoleName)
        .FirstOrDefault(IsTrainerRole);

    public static bool IsActiveAccount(ApplicationUser user) => user is { AccountStatus: AccountStatus.Active, IsBanned: false };

    public static bool CanTrainForFree(ApplicationUser user) =>
        IsActiveAccount(user) && user.TrainerProfile is not { IsActive: false } &&
        !user.TrainerGymAccessRevoked && TrainerRoleOf(user) is not null;

    public static bool IsGymOpen(Gym? gym, DateTime utcNow)
    {
        var localTime = TimeOnly.FromDateTime(utcNow + YogaTime.GymOffset);
        return gym?.OpenTime is { } open && gym.CloseTime is { } close && localTime >= open && localTime < close;
    }
}
