using System.IO.Compression;
using Backup.Agent.Worker.Services;

namespace Backup.Agent.Worker.Tests;

/// <summary>
/// Pins the ZIP-slip guard used by filesystem restore
/// (<see cref="SafeZipExtractor.Extract"/>): a benign archive extracts, but any
/// entry whose resolved path escapes the destination root is rejected before a
/// single byte is written outside it.
/// </summary>
public sealed class SafeZipExtractorTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    [Fact]
    public void BenignArchive_ExtractsAllEntries()
    {
        var dest = CreateTempDirectory();
        var zip = CreateZip(("readme.txt", "hello"), ("nested/data.bin", "world"));

        SafeZipExtractor.Extract(zip, dest);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(dest, "readme.txt")));
        Assert.Equal("world", File.ReadAllText(Path.Combine(dest, "nested", "data.bin")));
    }

    [Fact]
    public void ParentTraversalEntry_IsRejected_AndNothingEscapes()
    {
        var root = CreateTempDirectory();
        var dest = Path.Combine(root, "restore");
        Directory.CreateDirectory(dest);
        var zip = CreateZip(("../escaped.txt", "pwned"));

        Assert.Throws<InvalidOperationException>(() => SafeZipExtractor.Extract(zip, dest));

        // The traversal target (root/escaped.txt, a sibling of dest) must not exist.
        Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
    }

    [Fact]
    public void DeepTraversalEntry_IsRejected()
    {
        var dest = CreateTempDirectory();
        var zip = CreateZip(("../../../../../../tmp/evil.txt", "pwned"));

        Assert.Throws<InvalidOperationException>(() => SafeZipExtractor.Extract(zip, dest));
    }

    [Fact]
    public void SiblingPrefixEntry_IsRejected()
    {
        // Guards the rootWithSeparator check: "restore-evil" shares the "restore"
        // prefix but is a different directory, so it must not be treated as inside.
        var root = CreateTempDirectory();
        var dest = Path.Combine(root, "restore");
        Directory.CreateDirectory(dest);
        var zip = CreateZip(("../restore-evil/x.txt", "pwned"));

        Assert.Throws<InvalidOperationException>(() => SafeZipExtractor.Extract(zip, dest));

        Assert.False(Directory.Exists(Path.Combine(root, "restore-evil")));
    }

    [Fact]
    public void MaliciousEntryAfterBenignOne_StillRejected()
    {
        var dest = CreateTempDirectory();
        var zip = CreateZip(("ok.txt", "fine"), ("../escaped.txt", "pwned"));

        Assert.Throws<InvalidOperationException>(() => SafeZipExtractor.Extract(zip, dest));
    }

    // ---- helpers ---------------------------------------------------------

    private string CreateZip(params (string EntryName, string Contents)[] entries)
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"restorme_zip_{Guid.NewGuid():N}.zip");
        using (var stream = File.Create(zipPath))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (entryName, contents) in entries)
            {
                var entry = archive.CreateEntry(entryName);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(contents);
            }
        }
        _tempPaths.Add(zipPath);
        return zipPath;
    }

    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"restorme_dest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var path in _tempPaths)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }
}
