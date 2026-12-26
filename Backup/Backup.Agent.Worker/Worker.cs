using Backup.Agent.Worker.Interfaces;
using Backup.Agent.Worker.Options;
using Backup.Agent.Worker.State;
using Backup.Shared.Contracts.DTOs;
using Backup.Shared.Contracts.DTOs.Agents;
using Microsoft.Extensions.Options;

namespace Backup.Agent.Worker;

public class Worker : BackgroundService
{
    private const int PendingAgentRejectedStatus = 0;

    private readonly ILogger<Worker> _logger;
    private readonly IAgentApiClient _apiClient;
    private readonly IBackupApiClient _backupClient;
    private readonly AgentOptions _agentOptions;
    private readonly IAgentState _agentState;
    private readonly IApiEndpointResolver _apiEndpointResolver;
    private readonly IBackupExecutor _backupExecutor;
    private readonly IRestoreExecutor _restoreExecutor;

    public Worker(ILogger<Worker> logger,
        IAgentApiClient apiClient,
        IOptions<AgentOptions> agentOptions,
        IAgentState agentState,
        IBackupExecutor backupExecutor,
        IRestoreExecutor restoreExecutor,
        IBackupApiClient backupClient,
        IApiEndpointResolver apiEndpointResolver)
    {
        _logger = logger;
        _apiClient = apiClient;
        _agentState = agentState;
        _backupExecutor = backupExecutor;
        _restoreExecutor = restoreExecutor;
        _backupClient = backupClient;
        _apiEndpointResolver = apiEndpointResolver;
        _agentOptions = agentOptions.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {

        if (_agentOptions.HeartbeatIntervalSeconds <= 0)
        {
            _logger.LogError("HeartbeatIntervalSeconds must be greater then zero. Worker stopped");
            return;
        }

        if (_agentOptions.PolicySyncIntervalSeconds <= 0)
        {
            _logger.LogError("PolicySyncIntervalSeconds must be grater then zero. Worker stopped");
            return;
        }
        
        var resolvedApiEndpoint = await _apiEndpointResolver.ResolveAsync(stoppingToken);
        var storedServerAddress = await _agentState.TryGetServerAddressAsync(stoppingToken);

        if (!string.Equals(resolvedApiEndpoint.BaseUrl, storedServerAddress, StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(storedServerAddress))
            {
                _logger.LogWarning(
                    "Server address changed via {Source}. Previous {Previous} -> new {New}. Updating local state.",
                    resolvedApiEndpoint.Source,
                    storedServerAddress,
                    resolvedApiEndpoint.BaseUrl);
            }
            await _agentState.SaveServerAddressAsync(resolvedApiEndpoint.BaseUrl, stoppingToken);
        }

        _logger.LogInformation(
            "Server address resolved from {Source}. BaseUrl: {BaseUrl}",
            resolvedApiEndpoint.Source,
            resolvedApiEndpoint.BaseUrl);

        var agentId = await ResolveAgentId(stoppingToken);
        
        _logger.LogInformation(
            "Backup worker started. AgentId: {AgentId}, MachineName: {MachineName}",
            agentId,
            Environment.MachineName
        );

        await RunAgentAsync(agentId, TimeSpan.FromSeconds(_agentOptions.HeartbeatIntervalSeconds),
            TimeSpan.FromSeconds(_agentOptions.PolicySyncIntervalSeconds), stoppingToken);
    }

    internal async Task RunAgentAsync(Guid agentId, TimeSpan heartbeatInterval, TimeSpan syncInterval, CancellationToken token)
    {
        // Heartbeats must continue while the single job loop compresses or transfers large files.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var connected = false;
        async Task HeartbeatsAsync()
        {
            do
            {
                try
                {
                    Volatile.Write(ref connected, await _apiClient.SendHeartbeatAsync(agentId, stop.Token));
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    Volatile.Write(ref connected, false);
                    _logger.LogWarning(ex, "Heartbeat failed for agent {AgentId}", agentId);
                }
                await Task.Delay(heartbeatInterval, stop.Token);
            } while (!stop.IsCancellationRequested);
        }

        var heartbeats = HeartbeatsAsync();
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!Volatile.Read(ref connected))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token);
                    continue;
                }

                await ProcessJobsAsync(agentId, token);
                await Task.Delay(syncInterval, token);
            }
        }
        finally
        {
            await stop.CancelAsync();
            try { await heartbeats; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        }
    }

    private async Task<Guid> ResolveAgentId(CancellationToken cancellationToken)
    {
        if (_agentOptions.AgentId.HasValue && _agentOptions.AgentId != Guid.Empty)
        {
            _logger.LogInformation("AgentId loaded from configuration. AgentId: {AgentId}", _agentOptions.AgentId);
            
            return _agentOptions.AgentId.Value;
        }
        
        var storedAgentId = await _agentState.TryGetAgentIdAsync(cancellationToken);

        if (storedAgentId.HasValue)
        {
            var storedAccessToken = await _agentState.TryGetAccessTokenAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(storedAccessToken))
            {
                _logger.LogInformation(
                    "AgentId found in local state, but no access token is stored. Issuing a new access token via enrollment flow.");

                var accessToken = await _apiClient.IssueAccessTokenAsync(
                    storedAgentId.Value,
                    Environment.MachineName,
                    cancellationToken);

                await _agentState.SaveAccessTokenAsync(accessToken, cancellationToken);
            }

            _logger.LogInformation("AgentId loaded from local state. AgentId: {AgentId}", storedAgentId.Value);
            return storedAgentId.Value;
        }

        _logger.LogInformation("AgentId not found. Starting pending registration flow");

        var registerResponse = await _apiClient.RegisterPendingAsync(
            new PendingAgentRequest(Environment.MachineName, GetOsType(), Environment.OSVersion.VersionString), cancellationToken);

        // Per-agent install-token flow: server pre-approved this agent
        // and minted its access token in the same response. Skip the
        // legacy polling loop entirely.
        if (registerResponse.AgentId.HasValue && !string.IsNullOrWhiteSpace(registerResponse.AccessToken))
        {
            var approvedAgentId = registerResponse.AgentId.Value;
            await _agentState.SaveAgentIdAsync(approvedAgentId, cancellationToken);
            await _agentState.SaveAccessTokenAsync(registerResponse.AccessToken, cancellationToken);

            _logger.LogInformation(
                "Agent enrolled via install token and approved immediately. AgentId: {AgentId}",
                approvedAgentId);

            return approvedAgentId;
        }

        var pendingId = registerResponse.PendingId;
        _logger.LogInformation("Pending registration succeeded. AgentId: {PendingId}", pendingId);

        while (!cancellationToken.IsCancellationRequested)
        {
            var status = await _apiClient.GetPendingStatusAsync(pendingId, cancellationToken);

            if (status.Status == PendingAgentRejectedStatus)
            {
                _logger.LogError(
                    "Agent registration was rejected by the server. PendingId: {PendingId}. Worker stopped.",
                    pendingId);

                throw new InvalidOperationException("Agent registration was rejected by the server.");
            }

            if (status.ApprovedAgentId.HasValue)
            {
                var approvedAgentId = status.ApprovedAgentId.Value;

                if (string.IsNullOrWhiteSpace(status.AgentAccessToken))
                {
                    throw new InvalidOperationException("Agent approval response did not contain an access token.");
                }
                
                await _agentState.SaveAgentIdAsync(approvedAgentId, cancellationToken);
                await _agentState.SaveAccessTokenAsync(status.AgentAccessToken, cancellationToken);
                
                _logger.LogInformation("Agent approved. AgentId: {AgentId}", approvedAgentId);
                
                return approvedAgentId;
            }
            
            _logger.LogInformation("Waiting for agent approval...");
            
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
        }
        
        throw new OperationCanceledException("Registration flow was cancelled");
        
    }
    
    private static string GetOsType()
    {
        if (OperatingSystem.IsWindows()) return "Windows";
        if (OperatingSystem.IsLinux()) return "Linux";
        if (OperatingSystem.IsMacOS()) return "MacOS";
        
        return "Unknown";
    }
    
    internal async Task ProcessJobsAsync(Guid agentId, CancellationToken token)
    {
        try
        {
            var policies = await _apiClient.GetPoliciesAsync(agentId, token);
            foreach (var policy in policies.Where(x => x.IsEnabled && x.NextRunAt <= DateTime.UtcNow))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    await _backupExecutor.ExecutePolicyAsync(policy, token);
                    await _backupClient.MarkPolicyExecutedAsync(policy.Id, token);
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Policy {PolicyId} failed. Continuing the queue.", policy.Id);
                }
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not synchronize backup policies");
        }

        token.ThrowIfCancellationRequested();
        try
        {
            await _restoreExecutor.ExecutePendingAsync(agentId, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            _logger.LogError(ex, "Restore processing failed for agent {AgentId}", agentId);
        }
    }
}
