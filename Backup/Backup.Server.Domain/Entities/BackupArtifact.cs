using Backup.Server.Domain.Enums;

namespace Backup.Server.Domain.Entities;

public class BackupArtifact
{
    public Guid Id { get; set; }

    // Null on pre-upgrade artifacts. A single ZIP file must round-trip as a file.
    public string? PayloadKind { get; set; }
    public DateTime? LastCheckAttemptAt { get; set; }

    public string ObjectKey { get; set; } = null!;
    public string FileName { get; set; } = null!;
    public long SizeBytes { get; set; }
    public string Checksum { get; set; } = null!;

    // Result of the most recent integrity check (scrub or manual verify).
    public ArtifactIntegrityStatus IntegrityStatus { get; set; } = ArtifactIntegrityStatus.Unverified;

    // When the stored object was last successfully re-hashed and matched.
    public DateTime? LastVerifiedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Guid JobId { get; set; }
    public BackupJob Job { get; set; } = null!;
}