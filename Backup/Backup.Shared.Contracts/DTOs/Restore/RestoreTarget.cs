namespace Backup.Shared.Contracts.DTOs.Restore;

public static class RestoreTarget
{
    // A replacement name is a sibling of the source, never an arbitrary path.
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var name = value.Trim();
        if (name.Length > 255 || name is "." or ".." || name.EndsWith('.') ||
            name.StartsWith('-') || name.Any(char.IsControl) ||
            name.IndexOfAny(['/', '\\', ':', '?', '*', '"', '<', '>', '|', '=']) >= 0)
            throw new InvalidOperationException("Enter a single file, folder or database name without a path.");
        return name;
    }
}
