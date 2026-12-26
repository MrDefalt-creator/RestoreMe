using System.ComponentModel.DataAnnotations;

namespace Backup.Shared.Contracts.DTOs.Jobs;

public record StartBackupJobRequest(
    [Required] Guid AgentId,
    [Required] Guid PolicyId,
    BackupSource? Source = null);

public record BackupSource(string Type, string Path, string? Host, int? Port, string? Database);