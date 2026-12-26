using System.IO.Compression;
using System.Text;
using Backup.Agent.Worker.DTOs;
using Backup.Agent.Worker.Interfaces;
using Backup.Agent.Worker.Services;
using Backup.Shared.Contracts.DTOs.Policies;
using Backup.Shared.Contracts.DTOs.Restore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backup.Agent.Worker.Tests;

/// <summary>
/// Pins the agent-side restore orchestration in
/// <see cref="RestoreExecuter.ExecutePendingAsync"/>: download → checksum gate
/// (verified BEFORE the target is touched) → apply (filesystem copy / zip extract /
/// logical DB routing) → complete, plus the failure path (mark failed + rethrow).
/// This is otherwise only exercised through a manual restore drill.
/// </summary>
public sealed class RestoreExecuterTests : IDisposable
{
    private static readonly Guid AgentId = Guid.NewGuid();
    private static readonly Guid JobId = Guid.NewGuid();

    private readonly List<string> _tempPaths = [];

    [Fact]
    public async Task NoPendingRestore_ReturnsEarly_TouchesNothing()
    {
        var api = new StubRestoreApiClient { Pending = null };
        var storage = new StubDownloadStorageClient();

        await Build(api, storage, new StubChecksumService()).ExecutePendingAsync(AgentId, CancellationToken.None);

        Assert.False(api.DownloadTicketRequested);
        Assert.False(storage.DownloadCalled);
        Assert.Null(api.CompletedJobId);
        Assert.Null(api.FailedJobId);
    }

    [Fact]
    public async Task Filesystem_ChecksumMatches_RestoresTarget_Completes()
    {
        var target = Path.Combine(CreateTempDirectory(), "data.bin");
        var api = new StubRestoreApiClient { Pending = FsPending(target, "data.bin", "abc") };
        var storage = new StubDownloadStorageClient { Payload = Encoding.UTF8.GetBytes("restored-data") };
        var checksum = new StubChecksumService { Computed = "abc" };

        await Build(api, storage, checksum).ExecutePendingAsync(AgentId, CancellationToken.None);

        Assert.Equal("restored-data", File.ReadAllText(target));
        Assert.Equal(JobId, api.CompletedJobId);
        Assert.Null(api.FailedJobId);
    }

    [Fact]
    public async Task ChecksumMismatch_FailsJob_LeavesTargetUntouched_DoesNotComplete()
    {
        var target = Path.Combine(CreateTempDirectory(), "data.bin");
        File.WriteAllText(target, "original");
        var api = new StubRestoreApiClient { Pending = FsPending(target, "data.bin", "expected-hash") };
        var storage = new StubDownloadStorageClient { Payload = Encoding.UTF8.GetBytes("corrupt") };
        var checksum = new StubChecksumService { Computed = "different-hash" };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Build(api, storage, checksum).ExecutePendingAsync(AgentId, CancellationToken.None));

        Assert.Equal("original", File.ReadAllText(target)); // gate runs before any write
        Assert.Equal(JobId, api.FailedJobId);
        Assert.Null(api.CompletedJobId);
    }

    [Fact]
    public async Task MissingExpectedChecksum_ProceedsAndRestores_LegacyArtifact()
    {
        var target = Path.Combine(CreateTempDirectory(), "data.bin");
        var api = new StubRestoreApiClient { Pending = FsPending(target, "data.bin", checksum: null) };
        var storage = new StubDownloadStorageClient { Payload = Encoding.UTF8.GetBytes("legacy-data") };
        var checksum = new StubChecksumService { Computed = "whatever-was-computed" };

        await Build(api, storage, checksum).ExecutePendingAsync(AgentId, CancellationToken.None);

        Assert.Equal("legacy-data", File.ReadAllText(target));
        Assert.Equal(JobId, api.CompletedJobId);
    }

    [Fact]
    public async Task Zip_ReplacesOnlySourceFolder_AndPreservesSibling()
    {
        var restoreDir = CreateTempDirectory();
        var sourcePath = Path.Combine(restoreDir, "site");
        Directory.CreateDirectory(sourcePath);
        File.WriteAllText(Path.Combine(sourcePath, "before.txt"), "original");
        var sibling = Path.Combine(restoreDir, "unrelated.txt");
        File.WriteAllText(sibling, "keep");
        var api = new StubRestoreApiClient { Pending = FsPending(sourcePath, "archive.zip", "abc") };
        var storage = new StubDownloadStorageClient { Payload = CreateZipBytes(("site/index.html", "<h1>hi</h1>")) };
        var checksum = new StubChecksumService { Computed = "abc" };

        await Build(api, storage, checksum).ExecutePendingAsync(AgentId, CancellationToken.None);

        Assert.Equal("<h1>hi</h1>", File.ReadAllText(Path.Combine(sourcePath, "index.html")));
        Assert.Equal("keep", File.ReadAllText(sibling));
        var snapshot = Assert.Single(Directory.GetDirectories(restoreDir, "site.pre-restore-*"));
        Assert.Equal("original", File.ReadAllText(Path.Combine(snapshot, "before.txt")));
        Assert.Equal(JobId, api.CompletedJobId);
    }

    [Fact]
    public async Task Postgres_ChecksumMatches_RoutesToLogicalRestore_WithSettingsAndDump()
    {
        var settings = new BackupPolicyDatabaseSettingsDto("postgres", "credentials", "localhost", 5432, "db", "user", "pw");
        var api = new StubRestoreApiClient { Pending = DbPending("abc", settings) };
        var storage = new StubDownloadStorageClient { Payload = Encoding.UTF8.GetBytes("dump-bytes") };
        var checksum = new StubChecksumService { Computed = "abc" };
        var logical = new StubLogicalRestoreService();

        await Build(api, storage, checksum, logical).ExecutePendingAsync(AgentId, CancellationToken.None);

        Assert.True(logical.WasCalled);
        Assert.Equal("postgres", logical.PolicyType);
        Assert.Same(settings, logical.Settings);
        Assert.EndsWith("db.sql.zst", logical.DumpFilePath);
        Assert.Equal(JobId, api.CompletedJobId);
    }

    [Fact]
    public async Task DatabaseType_WithoutSettings_Throws_FailsJob()
    {
        var api = new StubRestoreApiClient { Pending = DbPending("abc", settings: null) };
        var storage = new StubDownloadStorageClient { Payload = Encoding.UTF8.GetBytes("dump-bytes") };
        var checksum = new StubChecksumService { Computed = "abc" };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Build(api, storage, checksum).ExecutePendingAsync(AgentId, CancellationToken.None));

        Assert.Equal(JobId, api.FailedJobId);
        Assert.Null(api.CompletedJobId);
    }

    [Fact]
    public async Task DownloadFails_FailsJob_Rethrows_DoesNotComplete()
    {
        var target = Path.Combine(CreateTempDirectory(), "data.bin");
        var api = new StubRestoreApiClient { Pending = FsPending(target, "data.bin", "abc") };
        var storage = new StubDownloadStorageClient { ThrowMessage = "download-boom" };

        var ex = await Assert.ThrowsAsync<Exception>(
            () => Build(api, storage, new StubChecksumService()).ExecutePendingAsync(AgentId, CancellationToken.None));

        Assert.Equal("download-boom", ex.Message);
        Assert.Equal(JobId, api.FailedJobId);
        Assert.Equal("download-boom", api.FailedError);
        Assert.Null(api.CompletedJobId);
    }

    [Fact]
    public async Task FailReportItselfThrows_OriginalExceptionStillPropagates()
    {
        var target = Path.Combine(CreateTempDirectory(), "data.bin");
        var api = new StubRestoreApiClient { Pending = FsPending(target, "data.bin", "abc"), ThrowOnFail = true };
        var storage = new StubDownloadStorageClient { ThrowMessage = "primary-failure" };

        var ex = await Assert.ThrowsAsync<Exception>(
            () => Build(api, storage, new StubChecksumService()).ExecutePendingAsync(AgentId, CancellationToken.None));

        Assert.Equal("primary-failure", ex.Message); // not the secondary FailRestoreJob failure
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DryRun_VerifiesWithoutWritingOrImporting(bool db)
    {
        var root = CreateTempDirectory();
        var path = Path.Combine(root, "live.txt");
        File.WriteAllText(path, "original");
        var pending = db ? DbPending("abc", null) : FsPending(path, "live.txt", "abc");
        var api = new StubRestoreApiClient { Pending = pending with { DryRun = true, TargetName = "copy" } };
        var logical = new StubLogicalRestoreService();
        await Build(api, new StubDownloadStorageClient { Payload = [1] },
            new StubChecksumService { Computed = "abc" }, logical).ExecutePendingAsync(AgentId, default);
        Assert.False(logical.WasCalled);
        Assert.Equal(JobId, api.CompletedJobId);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Single(Directory.EnumerateFileSystemEntries(root));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("different")]
    public async Task DryRun_DoesNotReportUnverifiedDataAsSuccess(string? expected)
    {
        var api = new StubRestoreApiClient { Pending = FsPending("ignored", "data", expected) with { DryRun = true } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Build(api, new StubDownloadStorageClient(),
            new StubChecksumService { Computed = "abc" }).ExecutePendingAsync(AgentId, default));
        Assert.Equal(JobId, api.FailedJobId);
        Assert.Null(api.CompletedJobId);
    }

    [Fact]
    public async Task SingleZipFile_UsesAlternateNameAndPreservesSource()
    {
        var root = CreateTempDirectory();
        var path = Path.Combine(root, "source.zip");
        File.WriteAllText(path, "original");
        var api = new StubRestoreApiClient { Pending = FsPending(path, "source.zip", "abc")
            with { PayloadKind = "file", TargetName = "copy.zip" } };
        var payload = CreateZipBytes(("content.txt", "ok"));
        await Build(api, new StubDownloadStorageClient { Payload = payload },
            new StubChecksumService { Computed = "abc" }).ExecutePendingAsync(AgentId, default);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal(payload, File.ReadAllBytes(Path.Combine(root, "copy.zip")));
    }

    [Fact]
    public async Task ArchiveService_RoundTripsAnEmptyDirectoryUnderANewName()
    {
        var root = CreateTempDirectory();
        var path = Directory.CreateDirectory(Path.Combine(root, "site")).FullName;
        var archive = await new ArchiveService().CreateZipFromDirectoryAsync(path, default);
        _tempPaths.Add(archive);
        var api = new StubRestoreApiClient { Pending = FsPending(path, "backup.zip", "abc")
            with { TargetName = "copy", PayloadKind = "directory" } };
        await Build(api, new StubDownloadStorageClient { Payload = File.ReadAllBytes(archive) },
            new StubChecksumService { Computed = "abc" }).ExecutePendingAsync(AgentId, default);
        Assert.True(Directory.Exists(path));
        Assert.True(Directory.Exists(Path.Combine(root, "copy")));
    }

    [Fact]
    public async Task WrongArchiveRoot_FailsBeforeAnythingMoves()
    {
        var root = CreateTempDirectory();
        var path = Directory.CreateDirectory(Path.Combine(root, "site")).FullName;
        File.WriteAllText(Path.Combine(path, "old"), "keep");
        var api = new StubRestoreApiClient { Pending = FsPending(path, "archive.zip", "abc") };
        var data = new StubDownloadStorageClient { Payload = CreateZipBytes(("wrong/new", "discard")) };
        await Assert.ThrowsAsync<InvalidDataException>(() => Build(api, data,
            new StubChecksumService { Computed = "abc" }).ExecutePendingAsync(AgentId, default));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(path, "old")));
        Assert.Single(Directory.GetFileSystemEntries(root));
    }

    // ---- helpers ---------------------------------------------------------

    private RestoreExecuter Build(
        StubRestoreApiClient api,
        StubDownloadStorageClient storage,
        StubChecksumService checksum,
        StubLogicalRestoreService? logical = null)
        => new(
            NullLogger<RestoreExecuter>.Instance,
            api,
            storage,
            logical ?? new StubLogicalRestoreService(),
            checksum);

    private static PendingRestoreResponse FsPending(string sourcePath, string fileName, string? checksum)
        => new(JobId, "obj/key", fileName, "filesystem", sourcePath, null, checksum);

    private static PendingRestoreResponse DbPending(string checksum, BackupPolicyDatabaseSettingsDto? settings)
        => new(JobId, "obj/key", "db.sql.zst", "postgres", "n/a", settings, checksum);

    private static byte[] CreateZipBytes(params (string Name, string Contents)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, contents) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(contents);
            }
        }
        return ms.ToArray();
    }

    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"restorme_restore_test_{Guid.NewGuid():N}");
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

    // ---- fakes -----------------------------------------------------------

    private sealed class StubRestoreApiClient : IRestoreApiClient
    {
        public PendingRestoreResponse? Pending { get; set; }
        public string DownloadUrl { get; set; } = "https://download";
        public bool ThrowOnFail { get; set; }

        public bool DownloadTicketRequested { get; private set; }
        public Guid? CompletedJobId { get; private set; }
        public Guid? FailedJobId { get; private set; }
        public string? FailedError { get; private set; }

        public Task<PendingRestoreResponse?> GetPendingRestoreAsync(Guid agentId, CancellationToken cancellationToken)
            => Task.FromResult(Pending);

        public Task<string> RequestDownloadTicketAsync(Guid jobId, CancellationToken cancellationToken)
        {
            DownloadTicketRequested = true;
            return Task.FromResult(DownloadUrl);
        }

        public Task CompleteRestoreJobAsync(Guid jobId, CancellationToken cancellationToken)
        {
            CompletedJobId = jobId;
            return Task.CompletedTask;
        }

        public Task FailRestoreJobAsync(Guid jobId, string errorMessage, CancellationToken cancellationToken)
        {
            FailedJobId = jobId;
            FailedError = errorMessage;
            if (ThrowOnFail) throw new Exception("fail-report-also-failed");
            return Task.CompletedTask;
        }
    }

    private sealed class StubDownloadStorageClient : IMinioStorageClient
    {
        public byte[] Payload { get; set; } = [];
        public string? ThrowMessage { get; set; }
        public bool DownloadCalled { get; private set; }

        public Task<UploadObjectResult> UploadFileAsync(string uploadUrl, string filePath, string contentType, CancellationToken cancellationToken)
            => throw new NotImplementedException();

        public Task DownloadFileAsync(string downloadUrl, string destinationPath, CancellationToken cancellationToken)
        {
            DownloadCalled = true;
            if (ThrowMessage != null) throw new Exception(ThrowMessage);
            File.WriteAllBytes(destinationPath, Payload);
            return Task.CompletedTask;
        }
    }

    private sealed class StubChecksumService : IChecksumService
    {
        public string Computed { get; set; } = "";
        public Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
            => Task.FromResult(Computed);
    }

    private sealed class StubLogicalRestoreService : ILogicalRestoreService
    {
        public bool WasCalled { get; private set; }
        public string? PolicyType { get; private set; }
        public BackupPolicyDatabaseSettingsDto? Settings { get; private set; }
        public string? DumpFilePath { get; private set; }
        public string? ThrowMessage { get; set; }

        public Task RestoreAsync(string policyType, BackupPolicyDatabaseSettingsDto settings, string dumpFilePath, CancellationToken cancellationToken)
        {
            WasCalled = true;
            PolicyType = policyType;
            Settings = settings;
            DumpFilePath = dumpFilePath;
            if (ThrowMessage != null) throw new Exception(ThrowMessage);
            return Task.CompletedTask;
        }
    }
}
