namespace Backup.Agent.Worker.Options;

public sealed record AgentOptions
{
    public const string SectionName = "Agent";

    public Guid? AgentId { get; init; }
    public int HeartbeatIntervalSeconds { get; init; } = 15;
    public int PolicySyncIntervalSeconds { get; init; } = 60;
    public int TransferIdleTimeoutSeconds { get; init; } = 300;
    public int ArtifactVerificationTimeoutSeconds { get; init; } = 3600;
    public string PostgreSqlDumpCommand { get; init; } = "pg_dump";
    public string MySqlDumpCommand { get; init; } = "mysqldump";
    public string PostgreSqlRestoreCommand { get; init; } = "psql";
    public string MySqlRestoreCommand { get; init; } = "mysql";
}
