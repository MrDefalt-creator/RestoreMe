using Backup.Agent.Worker.DTOs;
using Backup.Agent.Worker.Interfaces;
using Backup.Agent.Worker.Services;
using Backup.Agent.Worker.State;
using Backup.Shared.Contracts.DTOs.Jobs;
using Backup.Shared.Contracts.DTOs.Policies;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backup.Agent.Worker.Tests;

/// <summary>
/// Pins the agent-side backup orchestration in
/// <see cref="BackupExecuter.ExecutePolicyAsync"/>: the start → prepare →
/// request-ticket → upload → add-artifact → finish sequence, the failure path
/// (mark job failed + rethrow), and the temp-payload cleanup contract. This is
/// the flow we otherwise only exercise through a manual full-stack drill.
/// </summary>
public sealed class BackupExecuterTests : IDisposable
{
    private static readonly Guid AgentId = Guid.NewGuid();
    private static readonly Guid PolicyId = Guid.NewGuid();
    private static readonly Guid JobId = Guid.NewGuid();

    private readonly List<string> _tempPaths = [];

    [Fact]
    public async Task FilesystemFile_HappyPath_RunsFullOrchestrationInOrder()
    {
        var sourceFile = CreateTempFile("payload-contents");
        var policy = FilesystemPolicy(sourceFile);

        var log = new List<string>();
        var api = new RecordingBackupApiClient(log) { JobId = JobId, ObjectKey = "obj/key" };
        var storage = new StubMinioStorageClient(log) { Result = new UploadObjectResult(999, "deadbeef") };
        var executer = Build(api, storage, agentId: AgentId);

        await executer.ExecutePolicyAsync(policy, CancellationToken.None);

        Assert.Equal(
            new[] { "StartBackupJob", "RequestUploadTicket", "UploadFile", "AddArtifact", "FinishBackupJob" },
            log);

        // AddArtifact must carry the upload result's size + checksum and the ticket's object key.
        Assert.Equal(999, api.AddedSize);
        Assert.Equal("deadbeef", api.AddedChecksum);
        Assert.Equal("obj/key", api.AddedObjectKey);
        // A raw source file (ShouldDeleteAfterUpload = false) must survive the backup.
        Assert.True(File.Exists(sourceFile));
    }

    [Fact]
    public async Task RequestTicket_UsesOnDiskSize_AddArtifact_UsesUploadResultSize()
    {
        var sourceFile = CreateTempFile("12345"); // 5 bytes on disk
        var policy = FilesystemPolicy(sourceFile);

        var api = new RecordingBackupApiClient(new List<string>()) { JobId = JobId };
        // Upload reports a different size than the on-disk file (e.g. server-side view).
        var storage = new StubMinioStorageClient(new List<string>()) { Result = new UploadObjectResult(87654, "sum") };
        var executer = Build(api, storage, agentId: AgentId);

        await executer.ExecutePolicyAsync(policy, CancellationToken.None);

        Assert.Equal(5, api.TicketSizeBytes);   // ticket sized from the on-disk payload
        Assert.Equal(87654, api.AddedSize);      // artifact recorded from the upload result
    }

    [Fact]
    public async Task Directory_PreparesZipViaArchiveService_AndDeletesTempAfterUpload()
    {
        var sourceDir = CreateTempDirectory();
        var zipPath = CreateTempFile("zip-bytes"); // stand-in artifact the archive service "produced"
        var policy = FilesystemPolicy(sourceDir);

        var archive = new StubArchiveService { ZipPath = zipPath };
        var executer = Build(
            new RecordingBackupApiClient(new List<string>()) { JobId = JobId },
            new StubMinioStorageClient(new List<string>()) { Result = new UploadObjectResult(1, "s") },
            agentId: AgentId,
            archive: archive);

        await executer.ExecutePolicyAsync(policy, CancellationToken.None);

        Assert.True(archive.WasCalled);
        Assert.False(File.Exists(zipPath)); // temp archive cleaned up (ShouldDeleteAfterUpload = true)
    }

    [Fact]
    public async Task Postgres_PreparesViaLogicalBackupService_AndDeletesTempAfterUpload()
    {
        var dumpPath = CreateTempFile("dump-bytes");
        var policy = DatabasePolicy("postgres");

        var logical = new StubLogicalBackupService
        {
            Payload = new PreparedBackupPayload(dumpPath, "db.sql.zst", "application/zstd", true)
        };
        var executer = Build(
            new RecordingBackupApiClient(new List<string>()) { JobId = JobId },
            new StubMinioStorageClient(new List<string>()) { Result = new UploadObjectResult(1, "s") },
            agentId: AgentId,
            logical: logical);

        await executer.ExecutePolicyAsync(policy, CancellationToken.None);

        Assert.True(logical.WasCalled);
        Assert.False(File.Exists(dumpPath)); // dump temp cleaned up
    }

    [Fact]
    public async Task UploadFails_MarksJobFailed_DoesNotFinish_Rethrows_AndCleansTemp()
    {
        var sourceDir = CreateTempDirectory();
        var zipPath = CreateTempFile("zip-bytes");
        var policy = FilesystemPolicy(sourceDir);

        var log = new List<string>();
        var api = new RecordingBackupApiClient(log) { JobId = JobId };
        var storage = new StubMinioStorageClient(log) { ThrowMessage = "boom-upload" };
        var executer = Build(api, storage, agentId: AgentId, archive: new StubArchiveService { ZipPath = zipPath });

        var ex = await Assert.ThrowsAsync<Exception>(
            () => executer.ExecutePolicyAsync(policy, CancellationToken.None));

        Assert.Equal("boom-upload", ex.Message);
        Assert.Equal(JobId, api.FailedJobId);
        Assert.Equal("boom-upload", api.FailedError);
        Assert.DoesNotContain("FinishBackupJob", log);
        Assert.False(File.Exists(zipPath)); // temp still cleaned up on the failure path
    }

    [Fact]
    public async Task PrepareFails_SourceMissing_MarksJobFailed_AndRethrows()
    {
        var policy = FilesystemPolicy(Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}"));

        var api = new RecordingBackupApiClient(new List<string>()) { JobId = JobId };
        var executer = Build(api, new StubMinioStorageClient(new List<string>()), agentId: AgentId);

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => executer.ExecutePolicyAsync(policy, CancellationToken.None));

        Assert.Equal(JobId, api.FailedJobId); // job was started, so it gets marked failed
    }

    [Fact]
    public async Task NoAgentId_Throws_WithoutStartingAnyJob()
    {
        var api = new RecordingBackupApiClient(new List<string>());
        var executer = Build(api, new StubMinioStorageClient(new List<string>()), agentId: null);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => executer.ExecutePolicyAsync(FilesystemPolicy("irrelevant"), CancellationToken.None));

        Assert.False(api.StartCalled);   // never reached the job start
        Assert.Null(api.FailedJobId);    // nothing to fail
    }

    [Fact]
    public async Task FailJobItselfThrows_OriginalExceptionStillPropagates()
    {
        var sourceFile = CreateTempFile("x");
        var policy = FilesystemPolicy(sourceFile);

        var api = new RecordingBackupApiClient(new List<string>()) { JobId = JobId, ThrowOnFail = true };
        var storage = new StubMinioStorageClient(new List<string>()) { ThrowMessage = "original-failure" };
        var executer = Build(api, storage, agentId: AgentId);

        var ex = await Assert.ThrowsAsync<Exception>(
            () => executer.ExecutePolicyAsync(policy, CancellationToken.None));

        // The upload failure propagates, not the secondary FailBackupJob failure.
        Assert.Equal("original-failure", ex.Message);
    }

    // ---- helpers ---------------------------------------------------------

    private BackupExecuter Build(
        RecordingBackupApiClient api,
        StubMinioStorageClient storage,
        Guid? agentId,
        StubArchiveService? archive = null,
        StubLogicalBackupService? logical = null)
        => new(
            NullLogger<BackupExecuter>.Instance,
            new StubAgentState(agentId),
            api,
            archive ?? new StubArchiveService(),
            storage,
            logical ?? new StubLogicalBackupService());

    private static BackupPolicyDto FilesystemPolicy(string sourcePath)
        => new(PolicyId, "filesystem", "fs", sourcePath, true, DateTime.UtcNow, null);

    private static BackupPolicyDto DatabasePolicy(string type)
        => new(PolicyId, type, "db", "n/a", true, DateTime.UtcNow,
            new BackupPolicyDatabaseSettingsDto(type, "credentials", "localhost", 5432, "db", "user", "pw"));

    private string CreateTempFile(string contents)
    {
        var path = Path.Combine(Path.GetTempPath(), $"restorme_test_{Guid.NewGuid():N}.tmp");
        File.WriteAllText(path, contents);
        _tempPaths.Add(path);
        return path;
    }

    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"restorme_test_{Guid.NewGuid():N}");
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

    private sealed class RecordingBackupApiClient : IBackupApiClient
    {
        private readonly List<string> _log;
        public RecordingBackupApiClient(List<string> log) => _log = log;

        public Guid JobId { get; set; } = Guid.NewGuid();
        public string ObjectKey { get; set; } = "object-key";
        public bool ThrowOnFail { get; set; }

        public bool StartCalled { get; private set; }
        public long TicketSizeBytes { get; private set; }
        public long AddedSize { get; private set; }
        public string? AddedChecksum { get; private set; }
        public string? AddedObjectKey { get; private set; }
        public Guid? FailedJobId { get; private set; }
        public string? FailedError { get; private set; }

        public Task<Guid> StartBackupJobAsync(Guid agentId, Guid policyId, CancellationToken cancellationToken, BackupSource? source = null)
        {
            StartCalled = true;
            _log.Add("StartBackupJob");
            return Task.FromResult(JobId);
        }

        public Task<UploadTicketResponse> RequestUploadTicketAsync(RequestUploadTicketRequest request, CancellationToken cancellationToken)
        {
            TicketSizeBytes = request.SizeBytes;
            _log.Add("RequestUploadTicket");
            return Task.FromResult(new UploadTicketResponse("bucket", ObjectKey, "https://upload", DateTime.UtcNow.AddHours(1)));
        }

        public Task AddArtifactAsync(Guid jobId, string fileName, string objectKey, long size, string checksum, CancellationToken cancellationToken, string? payloadKind = null)
        {
            AddedSize = size;
            AddedChecksum = checksum;
            AddedObjectKey = objectKey;
            _log.Add("AddArtifact");
            return Task.CompletedTask;
        }

        public Task FinishBackupJobAsync(Guid jobId, CancellationToken cancellationToken)
        {
            _log.Add("FinishBackupJob");
            return Task.CompletedTask;
        }

        public Task FailBackupJobAsync(Guid jobId, string errorMessage, CancellationToken cancellationToken)
        {
            FailedJobId = jobId;
            FailedError = errorMessage;
            _log.Add("FailBackupJob");
            if (ThrowOnFail) throw new Exception("fail-job-also-failed");
            return Task.CompletedTask;
        }

        public Task MarkPolicyExecutedAsync(Guid policyId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class StubMinioStorageClient : IMinioStorageClient
    {
        private readonly List<string> _log;
        public StubMinioStorageClient(List<string> log) => _log = log;

        public UploadObjectResult Result { get; set; } = new(0, "sum");
        public string? ThrowMessage { get; set; }

        public Task<UploadObjectResult> UploadFileAsync(string uploadUrl, string filePath, string contentType, CancellationToken cancellationToken)
        {
            _log.Add("UploadFile");
            if (ThrowMessage != null) throw new Exception(ThrowMessage);
            return Task.FromResult(Result);
        }

        public Task DownloadFileAsync(string downloadUrl, string destinationPath, CancellationToken cancellationToken)
            => throw new NotImplementedException();
    }

    private sealed class StubArchiveService : IArchiveService
    {
        public string ZipPath { get; set; } = "unused.zip";
        public bool WasCalled { get; private set; }

        public Task<string> CreateZipFromDirectoryAsync(string sourceDirectoryPath, CancellationToken cancellationToken)
        {
            WasCalled = true;
            return Task.FromResult(ZipPath);
        }
    }

    private sealed class StubLogicalBackupService : ILogicalBackupService
    {
        public PreparedBackupPayload Payload { get; set; } = new("unused.sql", "unused.sql", "application/sql", true);
        public bool WasCalled { get; private set; }

        public Task<PreparedBackupPayload> CreateDumpAsync(BackupPolicyDto policy, CancellationToken cancellationToken)
        {
            WasCalled = true;
            return Task.FromResult(Payload);
        }
    }

    private sealed class StubAgentState : IAgentState
    {
        private readonly Guid? _agentId;
        public StubAgentState(Guid? agentId) => _agentId = agentId;

        public Task<Guid?> TryGetAgentIdAsync(CancellationToken cancellationToken) => Task.FromResult(_agentId);

        public Task<string?> TryGetServerAddressAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
        public Task<string?> TryGetAccessTokenAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
        public Task SaveAgentIdAsync(Guid agentId, CancellationToken cancellationToken) => throw new NotImplementedException();
        public Task SaveServerAddressAsync(string serverAddress, CancellationToken cancellationToken) => throw new NotImplementedException();
        public Task SaveAccessTokenAsync(string accessToken, CancellationToken cancellationToken) => throw new NotImplementedException();
        public Task ClearAsync(CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
