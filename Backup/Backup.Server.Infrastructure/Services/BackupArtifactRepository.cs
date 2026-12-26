using Backup.Server.Application.Interfaces;
using Backup.Server.Domain.Entities;
using Backup.Server.Domain.Enums;
using Backup.Server.Infrastructure.Configuration;
using Microsoft.EntityFrameworkCore;

namespace Backup.Server.Infrastructure.Services;

public class BackupArtifactRepository : IBackupArtifactRepository
{
    private readonly AppDbContext _dbContext;

    public BackupArtifactRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<List<BackupArtifact>> GetAllArtifactsAsync()
    {
        return await _dbContext.BackupArtifacts
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();
    }
    
    public async Task<PagedResult<BackupArtifact>> QueryArtifactsAsync(PagedQuery query, CancellationToken cancellationToken)
    {
        var artifacts = _dbContext.BackupArtifacts.AsNoTracking();

        var ordered = query.SortBy?.ToLowerInvariant() switch
        {
            "size" => query.SortDescending
                ? artifacts.OrderByDescending(x => x.SizeBytes)
                : artifacts.OrderBy(x => x.SizeBytes),
            "filename" => query.SortDescending
                ? artifacts.OrderByDescending(x => x.FileName)
                : artifacts.OrderBy(x => x.FileName),
            _ => query.SortDescending
                ? artifacts.OrderByDescending(x => x.CreatedAt)
                : artifacts.OrderBy(x => x.CreatedAt),
        };

        var total = await artifacts.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<BackupArtifact>(items, total);
    }

    public async Task<List<BackupArtifact>> GetArtifactsByJobIdAsync(Guid jobId)
    {
        return await _dbContext.BackupArtifacts
            .AsNoTracking()
            .Where(x => x.JobId == jobId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();
    }

    public async Task<BackupArtifact?> GetArtifactByIdAsync(Guid artifactId)
    {
        return await _dbContext.BackupArtifacts
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == artifactId);
    }

    public Task<int> CountByJobIdAsync(Guid jobId)
    {
        return _dbContext.BackupArtifacts.CountAsync(x => x.JobId == jobId);
    }

    public async Task AddArtifact(BackupArtifact artifact)
    {
        await _dbContext.BackupArtifacts.AddAsync(artifact);
    }

    public async Task<List<BackupArtifact>> GetArtifactsForRetentionAsync(CancellationToken cancellationToken)
    {
        return await _dbContext.BackupArtifacts
            .AsNoTracking()
            .Include(a => a.Job).ThenInclude(j => j.Policy)
            .Where(a => a.Job.Status == BackupJobStatus.Completed)
            .Where(a => a.Job.Policy != null && (a.Job.Policy.RetentionDays != null
                || a.Job.Policy.RetentionMaxCount != null
                || a.Job.Policy.RetentionMaxTotalBytes != null))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<BackupArtifact>> GetArtifactsForScrubAsync(int batchSize, CancellationToken cancellationToken)
    {
        return await _dbContext.BackupArtifacts
            .AsNoTracking()
            .OrderBy(a => (a.LastCheckAttemptAt ?? a.LastVerifiedAt) == null ? 0 : 1)
            .ThenBy(a => a.LastCheckAttemptAt ?? a.LastVerifiedAt)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);
    }

    public async Task UpdateIntegrityAsync(Guid id, ArtifactIntegrityStatus status, DateTime? lastVerifiedAt, CancellationToken cancellationToken)
    {
        await _dbContext.BackupArtifacts
            .Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.LastCheckAttemptAt, DateTime.UtcNow)
                .SetProperty(a => a.IntegrityStatus, status)
                .SetProperty(a => a.LastVerifiedAt, lastVerifiedAt),
                cancellationToken);
    }

    public Task MarkCheckAttemptAsync(Guid id, CancellationToken cancellationToken) =>
        _dbContext.BackupArtifacts.Where(a => a.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastCheckAttemptAt, DateTime.UtcNow), cancellationToken);

    public async Task<bool> TryPruneAsync(BackupArtifact artifact, IStorageAccessService storage, CancellationToken token)
    {
        await using var tx = await _dbContext.Database.BeginTransactionAsync(token);
        // A concurrent RestoreJobs FK insert needs a key-share lock in PostgreSQL.
        // Lock first, then check in a fresh statement so a just-committed job is visible.
        var query = _dbContext.Database.IsNpgsql()
            ? _dbContext.BackupArtifacts.FromSqlInterpolated(
                $"SELECT * FROM \"BackupArtifacts\" WHERE \"Id\" = {artifact.Id} FOR UPDATE")
            : _dbContext.BackupArtifacts.Where(a => a.Id == artifact.Id);
        var current = await query.AsNoTracking().SingleOrDefaultAsync(token);
        if (current is null || current.IntegrityStatus != artifact.IntegrityStatus ||
            await _dbContext.RestoreJobs.AnyAsync(r => r.ArtifactId == artifact.Id &&
                (r.Status == RestoreJobStatus.Pending || r.Status == RestoreJobStatus.Running), token))
            return false;

        var policyId = artifact.Job.PolicyId;
        if (!policyId.HasValue) return false;
        var peers = _dbContext.BackupArtifacts.Where(a => a.Id != artifact.Id &&
            a.Job.PolicyId == policyId && a.Job.Status == BackupJobStatus.Completed);
        if (!await peers.AnyAsync(a => a.CreatedAt >= current.CreatedAt, token))
            return false;
        if (current.IntegrityStatus == ArtifactIntegrityStatus.Verified &&
            !await peers.AnyAsync(a => a.CreatedAt >= current.CreatedAt &&
                a.IntegrityStatus == ArtifactIntegrityStatus.Verified, token))
            return false;

        await storage.DeleteObjectAsync(current.ObjectKey, token);
        await DeleteArtifactAsync(current.Id, token);
        await tx.CommitAsync(token);
        return true;
    }

    public async Task DeleteArtifactAsync(Guid id, CancellationToken cancellationToken)
    {
        await _dbContext.BackupArtifacts
            .Where(a => a.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task SaveChanges()
    {
        await _dbContext.SaveChangesAsync();
    }
}
