using VFMS.Contracts.PersonalTraining;

namespace VFMS.IntegrationTests;

/// <summary>PT freeze requests must carry an evidence file; tests use this minimal valid PDF.</summary>
internal static class PTFreezeTestDocument
{
    public static readonly PTFreezeDocumentUpload Pdf = new("evidence.pdf", "application/pdf", "%PDF-1.4\n%%EOF"u8.ToArray());

    public static PTFreezeRequest Request(DateOnly start, DateOnly resume, string reason, PTEarlyResumeMove[]? moves = null,
        string? replacementTrainerId = null, int[]? replacementTemplateIds = null, PTFreezeDocumentUpload? document = null) =>
        new(start, resume, reason, moves, replacementTrainerId, replacementTemplateIds, document ?? Pdf);
}
