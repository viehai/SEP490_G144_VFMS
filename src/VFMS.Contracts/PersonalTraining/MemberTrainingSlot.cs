namespace VFMS.Contracts.PersonalTraining;

public sealed record MemberTrainingSlot(int SessionId, string ServiceType, int ParentId,
    DateOnly Date, TimeOnly StartTime, TimeOnly EndTime, string Title,
    string TrainerName, string Location, string Status);
