using Backup.Server.Domain.Entities;
using Backup.Server.Domain.Enums;

namespace Backup.Server.Application.Interfaces;

public interface IBackupArtifactRepository
{
    public Task<List<BackupArtifact>> GetAllArtifactsAsync();

    // Sort keys: createdAt (default), size, fileName.
    public Task<PagedResult<BackupArtifact>> QueryArtifactsAsync(PagedQuery query, CancellationToken cancellationToken);
    
    public Task<List<BackupArtifact>> GetArtifactsByJobIdAsync(Guid jobId);

    public Task<BackupArtifact?> GetArtifactByIdAsync(Guid artifactId);

    public Task<int> CountByJobIdAsync(Guid jobId);

    public Task AddArtifact(BackupArtifact artifact);

    // All artifacts belonging to policies that have at least one retention rule
    // configured (days / max-count / max-total-bytes). The caller (RetentionEvaluator)
    // decides which of these to prune. Includes Job + Policy for evaluation.
    public Task<List<BackupArtifact>> GetArtifactsForRetentionAsync(CancellationToken cancellationToken);

    // A skip counts as an attempt without changing the verification outcome.
    Task MarkCheckAttemptAsync(Guid id, CancellationToken cancellationToken);

    // Recheck active restores while holding the artifact lock. Delete the row only
    // after the object store confirms removal.
    Task<bool> TryPruneAsync(BackupArtifact artifact, IStorageAccessService storage, CancellationToken token);
    public Task<List<BackupArtifact>> GetArtifactsForScrubAsync(int batchSize, CancellationToken cancellationToken);

    // Persists the integrity outcome for a single artifact without loading it.
    public Task UpdateIntegrityAsync(Guid id, ArtifactIntegrityStatus status, DateTime? lastVerifiedAt, CancellationToken cancellationToken);

    public Task DeleteArtifactAsync(Guid id, CancellationToken cancellationToken);

    public Task SaveChanges();
}
