namespace Backup.Agent.Worker.Services;

internal static class FileSystemRestore
{
    // Prepare the replacement on the same volume before moving any live data.
    public static async Task ApplyAsync(string payload, string source, string? name, bool directory,
        ILogger logger, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(source) || source.TrimEnd('/', '\\') is "." or "..")
            throw new InvalidOperationException("A specific restore path is required.");
        var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var parent = Path.GetDirectoryName(original)
            ?? throw new InvalidOperationException("Cannot replace a filesystem root.");
        var target = name is null ? original : Path.Combine(parent, name);
        if (directory ? File.Exists(target) : Directory.Exists(target))
            throw new InvalidOperationException("Destination type does not match backup.");

        Directory.CreateDirectory(parent);
        var work = Path.Combine(parent, $".restore-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            string staged;
            if (directory)
            {
                SafeZipExtractor.Extract(payload, work, token);
                // ArchiveService uses includeBaseDirectory. Never publish an unexpected tree.
                staged = Path.Combine(work, Path.GetFileName(original));
                if (!Directory.Exists(staged) || Directory.EnumerateFileSystemEntries(work).Count() != 1)
                    throw new InvalidDataException("Expected exactly the original root folder in the backup.");
            }
            else
            {
                staged = Path.Combine(work, "payload");
                await using var input = File.OpenRead(payload);
                await using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output, token);
                output.Flush(flushToDisk: true);
            }

            token.ThrowIfCancellationRequested();
            var snapshot = $"{target}.pre-restore-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            bool exists = directory ? Directory.Exists(target) : File.Exists(target);
            if (exists)
            {
                Move(target, snapshot, directory);
                logger.LogInformation("Saved previous restore target at {Path}", snapshot);
            }

            try
            {
                Move(staged, target, directory);
            }
            catch
            {
                if (exists) Move(snapshot, target, directory);
                throw;
            }
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not clean restore staging area {Path}", work); }
        }
    }

    private static void Move(string from, string to, bool directory)
    {
        if (directory) Directory.Move(from, to);
        else File.Move(from, to);
    }
}
