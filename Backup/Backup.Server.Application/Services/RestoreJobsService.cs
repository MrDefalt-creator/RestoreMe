using Backup.Server.Application.Interfaces;
using Backup.Server.Domain.Entities;
using Backup.Server.Domain.Enums;
using Backup.Shared.Contracts.DTOs.Policies;
using Backup.Shared.Contracts.DTOs.Restore;

namespace Backup.Server.Application.Services;

public class RestoreJobsService
{
    private readonly IPolicyRepository _policies;
    private readonly IRestoreJobRepository _restoreJobRepository;
    private readonly IBackupArtifactRepository _artifactRepository;
    private readonly IBackupJobRepository _backupJobRepository;
    private readonly IStorageAccessService _storageAccessService;
    private readonly INotificationService _notificationService;
    private readonly IAdminEventBroadcaster _eventBroadcaster;

    public RestoreJobsService(
        IRestoreJobRepository restoreJobRepository,
        IBackupArtifactRepository artifactRepository,
        IBackupJobRepository backupJobRepository,
        IStorageAccessService storageAccessService,
        INotificationService notificationService,
        IAdminEventBroadcaster eventBroadcaster,
        IPolicyRepository policies)
    {
        _restoreJobRepository = restoreJobRepository;
        _artifactRepository = artifactRepository;
        _backupJobRepository = backupJobRepository;
        _storageAccessService = storageAccessService;
        _notificationService = notificationService;
        _eventBroadcaster = eventBroadcaster;
        _policies = policies;
    }

    private async Task<(BackupJob Job, RestoreSource Source)> ResolveSourceAsync(Guid artifactId)
    {
        var artifact = await _artifactRepository.GetArtifactByIdAsync(artifactId)
            ?? throw new KeyNotFoundException("Artifact not found.");
        var backup = await _backupJobRepository.GetBackupJob(artifact.JobId)
            ?? throw new KeyNotFoundException("Backup job not found.");
        var policy = backup.PolicyId is Guid id ? await _policies.GetPolicyById(id) : null;
        if (policy is null)
            throw new InvalidOperationException("The source policy is missing. Download this backup for manual recovery.");

        var current = RestoreSource.Capture(policy);
        var source = backup.SourceSnapshot is null ? current : RestoreSource.Parse(backup.SourceSnapshot);
        if (source.Type != BackupPolicyType.FileSystem && (source != current || policy.DatabaseSettings is null))
            throw new InvalidOperationException("Database endpoint changed. Check the policy before restoring.");
        return (backup, source);
    }

    public async Task<RestoreDestination> GetDestinationAsync(Guid artifactId)
    {
        var (backup, source) = await ResolveSourceAsync(artifactId);
        return new RestoreDestination(source.DisplayName, backup.SourceSnapshot is null,
            source.Type != BackupPolicyType.FileSystem);
    }

    public async Task<Guid> CreateRestoreAsync(CreateRestoreRequest request, CancellationToken cancellationToken = default)
    {
        var (backupJob, source) = await ResolveSourceAsync(request.ArtifactId);
        if (!request.DryRun && request.ExpectedSource != source.DisplayName)
            throw new InvalidOperationException("Confirm the current destination before restoring.");

        var target = request.DryRun ? null : RestoreTarget.Normalize(request.TargetName);
        var executingAgentId = request.TargetAgentId
            ?? backupJob.AgentId
            ?? throw new InvalidOperationException("Backup job has no owning agent; restore needs an explicit target agent.");

        var job = new RestoreJob
        {
            Id = Guid.NewGuid(),
            ArtifactId = request.ArtifactId,
            AgentId = executingAgentId,
            TargetAgentId = request.TargetAgentId,
            TargetName = target,
            SourceSnapshot = source.Serialize(),
            DryRun = request.DryRun,
            Force = request.Force,
            Status = RestoreJobStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };

        await _restoreJobRepository.AddAsync(job);
        await _restoreJobRepository.SaveChangesAsync();

        _eventBroadcaster.Publish(AdminEventTopic.Restores);

        return job.Id;
    }

    public async Task<RestoreStatusResponse> GetStatusAsync(Guid restoreJobId, CancellationToken cancellationToken = default)
    {
        var job = await _restoreJobRepository.GetByIdAsync(restoreJobId)
            ?? throw new KeyNotFoundException($"Restore job {restoreJobId} not found.");

        var statusStr = job.Status switch
        {
            RestoreJobStatus.Pending => "pending",
            RestoreJobStatus.Running => "running",
            RestoreJobStatus.Completed => "completed",
            RestoreJobStatus.Failed => "failed",
            _ => "pending"
        };

        return new RestoreStatusResponse(
            job.Id,
            statusStr,
            job.Progress,
            job.BytesTotal,
            job.BytesDone,
            job.LogTail ?? job.ErrorMessage,
            job.EtaSeconds);
    }

    public async Task<PendingRestoreResponse?> GetPendingForAgentAsync(Guid agentId, bool supportsSafeRestore = true)
    {
        // Never let an orphan occupy the head of the queue indefinitely.
        while (await _restoreJobRepository.GetPendingWithDetailsAsync(agentId) is { } job)
        {
            var artifact = job.Artifact;
            var policy = artifact?.Job?.Policy;
            string reason;
            if (!supportsSafeRestore)
                reason = "Update the agent to v1.0 or later before restoring.";
            else if (artifact is null || policy is null)
                reason = "The backup or its policy was removed.";
            else if (job.SourceSnapshot is null)
                reason = "Reconfirm the destination of this pre-upgrade restore.";
            else
            {
                var source = RestoreSource.Parse(job.SourceSnapshot);
                var database = source.Type != BackupPolicyType.FileSystem;
                if (!database || (policy.DatabaseSettings is not null && source == RestoreSource.Capture(policy)))
                {
                    return new PendingRestoreResponse(job.Id, artifact.ObjectKey, artifact.FileName,
                        MapPolicyType(source.Type), source.Path,
                        database && !job.DryRun ? MapDatabaseSettings(policy.DatabaseSettings) : null,
                        artifact.Checksum, job.DryRun, job.TargetName, artifact.PayloadKind);
                }
                reason = "Database destination changed after this restore was queued.";
            }

            job.Status = RestoreJobStatus.Failed;
            job.CompletedAt = DateTime.UtcNow;
            job.ErrorMessage = reason;
            await _restoreJobRepository.SaveChangesAsync();
            _eventBroadcaster.Publish(AdminEventTopic.Restores);
        }

        return null;
    }

    public async Task<string> GetDownloadTicketAsync(
        Guid jobId,
        Guid agentId,
        string? publicServerBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var job = await _restoreJobRepository.GetByIdAsync(jobId)
            ?? throw new KeyNotFoundException($"Restore job {jobId} not found.");

        if (job.AgentId != agentId)
            throw new UnauthorizedAccessException("This restore job does not belong to the requesting agent.");

        if (job.Status == RestoreJobStatus.Completed || job.Status == RestoreJobStatus.Failed)
            throw new InvalidOperationException("Cannot download ticket for a finished restore job.");

        var artifactId = job.ArtifactId
            ?? throw new InvalidOperationException("Restore job has no artifact assigned.");
        var artifact = await _artifactRepository.GetArtifactByIdAsync(artifactId)
            ?? throw new KeyNotFoundException("Artifact not found.");

        if (job.Status == RestoreJobStatus.Pending)
        {
            job.Status = RestoreJobStatus.Running;
            job.StartedAt = DateTime.UtcNow;
            await _restoreJobRepository.UpdateAsync(job);
            await _restoreJobRepository.SaveChangesAsync();
            _eventBroadcaster.Publish(AdminEventTopic.Restores);
        }

        return await _storageAccessService.CreateDownloadTicketAsync(
            artifact.ObjectKey,
            artifact.SizeBytes,
            publicServerBaseUrl,
            cancellationToken);
    }

    public async Task CompleteAsync(Guid jobId, Guid agentId)
    {
        var job = await GetOwnedJobAsync(jobId, agentId);
        job.Status = RestoreJobStatus.Completed;
        job.CompletedAt = DateTime.UtcNow;
        await _restoreJobRepository.UpdateAsync(job);
        await _restoreJobRepository.SaveChangesAsync();
        _eventBroadcaster.Publish(AdminEventTopic.Restores);
    }

    public async Task FailedAsync(Guid jobId, Guid agentId, string errorMessage)
    {
        var job = await GetOwnedJobAsync(jobId, agentId);
        job.Status = RestoreJobStatus.Failed;
        job.CompletedAt = DateTime.UtcNow;
        job.ErrorMessage = errorMessage;
        await _restoreJobRepository.UpdateAsync(job);
        await _restoreJobRepository.SaveChangesAsync();
        _eventBroadcaster.Publish(AdminEventTopic.Restores);
        await _notificationService.NotifyRestoreFailedAsync(jobId, agentId, errorMessage);
    }

    private async Task<RestoreJob> GetOwnedJobAsync(Guid jobId, Guid agentId)
    {
        var job = await _restoreJobRepository.GetByIdAsync(jobId)
            ?? throw new KeyNotFoundException($"Restore job {jobId} not found.");

        if (job.AgentId != agentId)
            throw new UnauthorizedAccessException("This restore job does not belong to the requesting agent.");

        return job;
    }

    private static string MapPolicyType(BackupPolicyType type) => type switch
    {
        BackupPolicyType.FileSystem => "filesystem",
        BackupPolicyType.PostgreSqlDump => "postgres",
        BackupPolicyType.MySqlDump => "mysql",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static BackupPolicyDatabaseSettingsDto? MapDatabaseSettings(BackupPolicyDatabaseSettings? s)
    {
        if (s is null) return null;
        return new BackupPolicyDatabaseSettingsDto(
            s.Engine switch
            {
                DatabaseEngine.PostgreSql => "postgres",
                DatabaseEngine.MySql => "mysql",
                _ => throw new ArgumentOutOfRangeException(nameof(s.Engine))
            },
            s.AuthMode switch
            {
                DatabaseDumpAuthMode.Integrated => "integrated",
                DatabaseDumpAuthMode.Credentials => "credentials",
                _ => throw new ArgumentOutOfRangeException(nameof(s.AuthMode))
            },
            s.Host, s.Port, s.DatabaseName, s.Username, s.Password);
    }
}
