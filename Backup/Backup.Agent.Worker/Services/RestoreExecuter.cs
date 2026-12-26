using Backup.Agent.Worker.Interfaces;
using Backup.Shared.Contracts.DTOs.Restore;

namespace Backup.Agent.Worker.Services;

public class RestoreExecuter : IRestoreExecutor
{
    private readonly ILogger<RestoreExecuter> _logger;
    private readonly IRestoreApiClient _restoreApiClient;
    private readonly IMinioStorageClient _storageClient;
    private readonly ILogicalRestoreService _logicalRestoreService;
    private readonly IChecksumService _checksumService;

    public RestoreExecuter(
        ILogger<RestoreExecuter> logger,
        IRestoreApiClient restoreApiClient,
        IMinioStorageClient storageClient,
        ILogicalRestoreService logicalRestoreService,
        IChecksumService checksumService)
    {
        _logger = logger;
        _restoreApiClient = restoreApiClient;
        _storageClient = storageClient;
        _logicalRestoreService = logicalRestoreService;
        _checksumService = checksumService;
    }

    public async Task ExecutePendingAsync(Guid agentId, CancellationToken cancellationToken)
    {
        var pending = await _restoreApiClient.GetPendingRestoreAsync(agentId, cancellationToken);
        if (pending is null) return;

        var tempFilePath = Path.Combine(Path.GetTempPath(), $"restore_{Guid.NewGuid():N}_{Path.GetFileName(pending.FileName)}");

        try
        {
            _logger.LogInformation("Starting restore job {JobId}, artifact {ObjectKey}", pending.JobId, pending.ObjectKey);

            var downloadUrl = await _restoreApiClient.RequestDownloadTicketAsync(pending.JobId, cancellationToken);
            await _storageClient.DownloadFileAsync(downloadUrl, tempFilePath, cancellationToken);

            // Integrity gate: verify the downloaded artifact's SHA256 against the
            // expected checksum BEFORE touching the restore target, so a corrupt
            // or truncated download can never overwrite live data.
            var computedChecksum = await _checksumService.ComputeSha256Async(tempFilePath, cancellationToken);
            if (!RestoreChecksumGate.ShouldProceed(pending.Checksum, computedChecksum))
            {
                throw new InvalidOperationException(
                    "Artifact checksum verification failed: downloaded data does not match the expected SHA256. Restore target left untouched.");
            }
            if (string.IsNullOrWhiteSpace(pending.Checksum))
            {
                if (pending.DryRun) throw new InvalidOperationException("No stored checksum to verify.");
                _logger.LogWarning("Restore job {JobId}: artifact has no recorded checksum; skipping integrity check", pending.JobId);
            }

            if (!pending.DryRun)
                await ApplyRestoreAsync(pending, tempFilePath, cancellationToken);

            await _restoreApiClient.CompleteRestoreJobAsync(pending.JobId, cancellationToken);
            _logger.LogInformation("Restore job {JobId} completed successfully", pending.JobId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Restore job {JobId} failed", pending.JobId);
            try { await _restoreApiClient.FailRestoreJobAsync(pending.JobId, ex.Message, cancellationToken); }
            catch (Exception failEx) { _logger.LogError(failEx, "Failed to report restore failure for job {JobId}", pending.JobId); }
            throw;
        }
        finally
        {
            if (File.Exists(tempFilePath))
            {
                try { File.Delete(tempFilePath); }
                catch (Exception ex) { _logger.LogWarning(ex, "Failed to delete temp restore file {Path}", tempFilePath); }
            }
        }
    }

    private async Task ApplyRestoreAsync(PendingRestoreResponse job, string payload, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var name = RestoreTarget.Normalize(job.TargetName);
        if (job.PolicyType is "postgres" or "mysql")
        {
            if (job.DatabaseSettings is not { } settings || job.PayloadKind is not (null or "database"))
                throw new InvalidOperationException("Missing or incompatible database settings.");
            await _logicalRestoreService.RestoreAsync(job.PolicyType,
                name is null ? settings : settings with { DatabaseName = name }, payload, token);
            return;
        }

        if (job.PolicyType != "filesystem" || job.PayloadKind is not (null or "directory" or "file"))
            throw new InvalidOperationException("Unsupported restore payload.");

        var directory = job.PayloadKind == "directory" ||
            (job.PayloadKind is null && job.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(Path.GetFileName(job.SourcePath), job.FileName, StringComparison.OrdinalIgnoreCase));
        await FileSystemRestore.ApplyAsync(payload, job.SourcePath, name, directory, _logger, token);
    }
}
