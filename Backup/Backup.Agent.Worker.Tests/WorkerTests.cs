using Backup.Agent.Worker.Interfaces;
using Backup.Agent.Worker.Options;
using Backup.Shared.Contracts.DTOs.Agents;
using Backup.Shared.Contracts.DTOs.Jobs;
using Backup.Shared.Contracts.DTOs.Policies;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backup.Agent.Worker.Tests;

public sealed class WorkerTests : IAgentApiClient, IBackupExecutor, IRestoreExecutor, IBackupApiClient
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _pulse = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<Guid> _finished = [];
    private bool _block;
    private bool _restored;
    private readonly BackupPolicyDto[] _policies = new[] { "bad", "good" }
        .Select(name => new BackupPolicyDto(Guid.NewGuid(), "filesystem", name, "/data", true, DateTime.UtcNow, null))
        .ToArray();

    private Worker Build() => new(NullLogger<Worker>.Instance, this, Microsoft.Extensions.Options.Options.Create(new AgentOptions()),
        null!, this, this, this, null!);

    [Fact]
    public async Task PolicyFailureDoesNotSkipLaterPoliciesOrRestore()
    {
        await Build().ProcessJobsAsync(Guid.NewGuid(), default);
        Assert.Equal(_policies[1].Id, Assert.Single(_finished));
        Assert.True(_restored);
    }

    [Fact]
    public async Task HeartbeatsContinueDuringLongJobAndCancellationStopsIt()
    {
        _block = true;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = Build().RunAgentAsync(Guid.NewGuid(), TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMinutes(5), stop.Token);
        await _pulse.Task.WaitAsync(stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Empty(_finished);
        Assert.False(_restored);
    }

    public Task<bool> SendHeartbeatAsync(Guid id, CancellationToken ct)
    {
        if (_started.Task.IsCompleted) _pulse.TrySetResult();
        return Task.FromResult(true);
    }

    public Task<IReadOnlyCollection<BackupPolicyDto>> GetPoliciesAsync(Guid id, CancellationToken ct) =>
        Task.FromResult<IReadOnlyCollection<BackupPolicyDto>>(_policies);

    async Task IBackupExecutor.ExecutePolicyAsync(BackupPolicyDto policy, CancellationToken ct)
    {
        _started.TrySetResult();
        if (_block) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        if (policy.Name == "bad") throw new IOException("source unavailable");
    }

    Task IBackupApiClient.MarkPolicyExecutedAsync(Guid id, CancellationToken ct)
    {
        _finished.Add(id);
        return Task.CompletedTask;
    }

    Task IRestoreExecutor.ExecutePendingAsync(Guid id, CancellationToken ct)
    {
        _restored = true;
        return Task.CompletedTask;
    }

    public Task<Guid> StartBackupJobAsync(Guid a, Guid p, CancellationToken ct, BackupSource? source = null) => throw new NotSupportedException();
    Task IBackupApiClient.FinishBackupJobAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    Task IBackupApiClient.FailBackupJobAsync(Guid id, string message, CancellationToken ct) => throw new NotSupportedException();
    Task IBackupApiClient.AddArtifactAsync(Guid id, string name, string key, long size, string checksum, CancellationToken ct, string? kind) => throw new NotSupportedException();
    public Task<UploadTicketResponse> RequestUploadTicketAsync(RequestUploadTicketRequest r, CancellationToken ct) => throw new NotSupportedException();
    public Task<PendingAgentRegisterResponse> RegisterPendingAsync(PendingAgentRequest r, CancellationToken ct) => throw new NotSupportedException();
    public Task<string> IssueAccessTokenAsync(Guid id, string machine, CancellationToken ct) => throw new NotSupportedException();
    public Task<PendingAgentStatusResponse> GetPendingStatusAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
}
