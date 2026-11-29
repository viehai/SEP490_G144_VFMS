namespace VFMS.Application.Interfaces;

/// <summary>GBR-21: in-app notifications stay for 90 days; after that, read ones are archived.</summary>
public interface INotificationRetentionService
{
    Task<int> ArchiveAsync(CancellationToken ct = default);
}

public interface INotificationRetentionRepository
{
    /// <summary>Archives read, not yet archived notifications generated before the cutoff. Returns how many.</summary>
    Task<int> ArchiveReadBeforeAsync(DateTime cutoff, DateTime now, CancellationToken ct);
}
