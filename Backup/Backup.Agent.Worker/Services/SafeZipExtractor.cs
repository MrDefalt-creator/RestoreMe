using System.IO.Compression;

namespace Backup.Agent.Worker.Services;

/// <summary>
/// Extracts a ZIP archive while guarding against ZIP slip: every entry must
/// resolve inside <c>destinationRoot</c> before anything is written. A malicious
/// or corrupted artifact with entries like "../../etc/passwd" would otherwise let
/// the agent overwrite arbitrary files with whatever privileges its process has.
/// Kept as a standalone static so the traversal guard is unit-testable without a
/// live restore pipeline.
/// </summary>
public static class SafeZipExtractor
{
    public static void Extract(string archivePath, string destinationRoot, CancellationToken token = default)
    {
        var fullDestinationRoot = Path.GetFullPath(destinationRoot);
        var rootWithSeparator = fullDestinationRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullDestinationRoot
            : fullDestinationRoot + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            var targetPath = Path.GetFullPath(Path.Combine(fullDestinationRoot, entry.FullName));

            var isDirectoryEntry = string.IsNullOrEmpty(entry.Name);
            var pathToValidate = isDirectoryEntry
                ? (targetPath.EndsWith(Path.DirectorySeparatorChar) ? targetPath : targetPath + Path.DirectorySeparatorChar)
                : targetPath;

            if (!pathToValidate.StartsWith(rootWithSeparator, StringComparison.Ordinal) &&
                !string.Equals(pathToValidate.TrimEnd(Path.DirectorySeparatorChar), fullDestinationRoot, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Refusing to extract zip entry '{entry.FullName}' — resolved path escapes the restore directory.");
            }

            if (isDirectoryEntry)
            {
                Directory.CreateDirectory(targetPath);
                continue;
            }

            var entryDirectory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(entryDirectory))
            {
                Directory.CreateDirectory(entryDirectory);
            }

            entry.ExtractToFile(targetPath, overwrite: false);
        }
    }
}
