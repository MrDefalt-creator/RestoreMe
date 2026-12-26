using System.Text.Json;
using Backup.Shared.Contracts.DTOs.Jobs;
using Backup.Server.Domain.Entities;
using Backup.Server.Domain.Enums;

namespace Backup.Server.Application.Services;

// Keep identity separate from live credentials. A policy edit must never redirect
// old bytes into an unrelated file or database.
internal sealed record RestoreSource(
    BackupPolicyType Type, string Path, string? Host, int? Port, string? Database)
{
    public static RestoreSource Capture(BackupPolicy policy) =>
        new(policy.Type, policy.SourcePath, policy.DatabaseSettings?.Host,
            policy.DatabaseSettings?.Port, policy.DatabaseSettings?.DatabaseName);

    public bool Matches(BackupSource source) =>
        source.Path == Path && source.Host == Host && source.Port == Port && source.Database == Database &&
        Type switch
        {
            BackupPolicyType.FileSystem => source.Type == "filesystem",
            BackupPolicyType.PostgreSqlDump => source.Type == "postgres",
            BackupPolicyType.MySqlDump => source.Type == "mysql",
            _ => false
        };

    public string Serialize() => JsonSerializer.Serialize(this);

    public static RestoreSource Parse(string json) =>
        JsonSerializer.Deserialize<RestoreSource>(json)
        ?? throw new InvalidOperationException("Missing backup source.");

    public string DisplayName => Type == BackupPolicyType.FileSystem
        ? Path
        : $"{Type} · {Host ?? "local"}{(Port is null ? "" : $":{Port}")} / {Database}";
}
