namespace Backup.Shared.Contracts.DTOs.Restore;

public record RestoreDestination(string Source, bool IsLegacy, bool IsDatabase);
