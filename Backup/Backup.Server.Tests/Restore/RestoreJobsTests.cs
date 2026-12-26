using Backup.Server.Application.Services;
using Backup.Server.Domain.Entities;
using Backup.Server.Domain.Enums;
using Backup.Server.Infrastructure.Configuration;
using Backup.Server.Infrastructure.Services;
using Backup.Shared.Contracts.DTOs.Restore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Backup.Server.Tests.Restore;

public sealed class RestoreJobsTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly AppDbContext _db;
    private readonly RestoreJobsService _service;
    private readonly Agent _agent = new() { Id = Guid.NewGuid(), Name = "agent", MachineName = "m", OsType = "linux", Version = "1" };
    private readonly BackupPolicy _policy;
    private readonly BackupJob _backup;

    public RestoreJobsTests()
    {
        _connection.Open();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options,
            new EphemeralDataProtectionProvider());
        _db.Database.EnsureCreated();
        _policy = new BackupPolicy { Id = Guid.NewGuid(), AgentId = _agent.Id, Name = "test", SourcePath = "/data/site" };
        _backup = new BackupJob { Id = Guid.NewGuid(), AgentId = _agent.Id, PolicyId = _policy.Id, Status = BackupJobStatus.Completed };
        _db.AddRange(_agent, _policy, _backup);
        _db.SaveChanges();
        _service = new RestoreJobsService(new RestoreJobRepository(_db), new BackupArtifactRepository(_db),
            new BackupJobRepository(_db), null!, null!, new AdminEventBroadcaster(), new PolicyRepository(_db));
    }

    private Guid Artifact()
    {
        var id = Guid.NewGuid();
        _db.Add(new BackupArtifact { Id = id, JobId = _backup.Id, FileName = "site.zip", ObjectKey = id.ToString(),
            Checksum = "abc", SizeBytes = 10, PayloadKind = "directory" });
        _db.SaveChanges();
        return id;
    }

    [Fact]
    public async Task DryRun_RoundTripsThroughDatabaseAndWire()
    {
        await _service.CreateRestoreAsync(new(Artifact(), null, "unused", true, false));
        _db.ChangeTracker.Clear();
        var pending = await _service.GetPendingForAgentAsync(_agent.Id);
        var wire = JsonSerializer.Deserialize<PendingRestoreResponse>(JsonSerializer.Serialize(pending));
        Assert.True(wire!.DryRun);
        Assert.Null(wire.TargetName);
        Assert.Equal("directory", wire.PayloadKind);
    }

    [Fact]
    public async Task OldAgent_CannotAccidentallyApplyVerificationJobs()
    {
        var id = await _service.CreateRestoreAsync(new(Artifact(), null, null, true, false));
        Assert.Null(await _service.GetPendingForAgentAsync(_agent.Id, supportsSafeRestore: false));
        Assert.Equal("failed", (await _service.GetStatusAsync(id)).Status);
    }

    [Fact]
    public async Task PendingJobWithoutArtifact_DoesNotBlockNextJob()
    {
        var first = Artifact();
        var id = await _service.CreateRestoreAsync(new(first, null, null, true, false));
        _db.RestoreJobs.Single().CreatedAt = DateTime.UtcNow.AddMinutes(-10);
        _db.SaveChanges();
        var next = await _service.CreateRestoreAsync(new(Artifact(), null, null, true, false));
        await new BackupArtifactRepository(_db).DeleteArtifactAsync(first, default);
        _db.ChangeTracker.Clear();
        Assert.Equal(next, (await _service.GetPendingForAgentAsync(_agent.Id))!.JobId);
        Assert.Equal("failed", (await _service.GetStatusAsync(id)).Status);
    }

    [Fact]
    public async Task LegacyDestination_RequiresConfirmationAndIsFrozenAtQueueTime()
    {
        var artifact = Artifact();
        var destination = await _service.GetDestinationAsync(artifact);
        Assert.True(destination.IsLegacy);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateRestoreAsync(new(artifact, null, null, false, false, "/unexpected")));
        await _service.CreateRestoreAsync(new(artifact, null, "copy", false, false, destination.Source));
        _policy.SourcePath = "/new/location";
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        var pending = await _service.GetPendingForAgentAsync(_agent.Id);
        Assert.Equal("/data/site", pending!.SourcePath);
        Assert.Equal("copy", pending.TargetName);
    }

    [Fact]
    public async Task SourceIsFrozenBeforeEditingPolicy()
    {
        _backup.SourceSnapshot = RestoreSource.Capture(_policy).Serialize();
        _policy.SourcePath = "/new/location";
        var id = Artifact();
        _db.ChangeTracker.Clear();
        var destination = await _service.GetDestinationAsync(id);
        Assert.False(destination.IsLegacy);
        Assert.Equal("/data/site", destination.Source);
    }

    [Theory]
    [InlineData("sub/folder")]
    [InlineData("..")]
    [InlineData("C:\\temp")]
    public async Task DestinationMustBeOneName(string name)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateRestoreAsync(new(Artifact(), null, name, false, false, _policy.SourcePath)));
        Assert.Empty(_db.RestoreJobs);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
