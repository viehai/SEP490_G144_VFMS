using VFMS.Contracts.Trainers;

namespace VFMS.Contracts.PersonalTraining;

public static class PTBookingAccess
{
    public const string LearnerRoles = "Customer,Member,PT,YogaInstructor";
    public static IReadOnlyList<string> LearnerRoleNames { get; } = Array.AsReadOnly(LearnerRoles.Split(','));

    public static bool HasOpenContract(TrainerPublicDetail trainer) =>
        trainer.HasActivePTContract || trainer.OtherActivePTProfileId is not null || trainer.OtherActivePTName is not null;

    public static bool CanBookWith(TrainerPublicDetail trainer) =>
        !trainer.IsOwnProfile && trainer.Profile is { TrainerRole: "PT", IsAcceptingNewMembers: true } && !HasOpenContract(trainer);
}
