using Backup.Shared.Contracts.DTOs.Policies;

namespace Backup.Agent.Worker.Interfaces;

/// <summary>
/// Restores a logical database dump (pg_restore/mysql). Extracted as an interface
/// so <see cref="Services.RestoreExecuter"/>'s DB-routing branch is unit-testable
/// without spawning a real restore process — symmetric with
/// <see cref="ILogicalBackupService"/> on the backup side.
/// </summary>
public interface ILogicalRestoreService
{
    Task RestoreAsync(
        string policyType,
        BackupPolicyDatabaseSettingsDto settings,
        string dumpFilePath,
        CancellationToken cancellationToken);
}
