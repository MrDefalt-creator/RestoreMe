using System.Net.Http.Json;
using Backup.Agent.Worker.Interfaces;
using Backup.Shared.Contracts.DTOs;
using Backup.Shared.Contracts.DTOs.Jobs;

namespace Backup.Agent.Worker.ApiClients;

public class BackupApiClient : IBackupApiClient
{
    public const string VerificationClient = "artifact-verification";
    private readonly IHttpClientFactory _clients;
    private readonly HttpClient _httpClient;
    private readonly ILogger<BackupApiClient> _logger;

    public BackupApiClient(HttpClient httpClient, ILogger<BackupApiClient> logger, IHttpClientFactory clients)
    {
        _clients = clients;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<Guid> StartBackupJobAsync(Guid agentId, Guid policyId, CancellationToken cancellationToken, BackupSource? source = null)
    {
        _logger.LogInformation("Starting backup job");

        var response = await _httpClient.PostAsJsonAsync(
            "/api/BackupJobs/start",
            new StartBackupJobRequest(agentId, policyId, source),
            cancellationToken
        );
        
        response.EnsureSuccessStatusCode();
        
        var result = await response.Content.ReadFromJsonAsync<StartBackupJobResponse>();

        if (result == null)
        {
            throw new InvalidOperationException("StartBackupJobResponse is null.");
        }
        
        _logger.LogInformation("Backup job started");
        
        return result.Id;
        
    }

    public async Task FinishBackupJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Finishing backup job");
        
        var response = await _httpClient.PostAsync(
            $"/api/BackupJobs/complete/{jobId}",
            null,
            cancellationToken
        );
        
        response.EnsureSuccessStatusCode();
        
        _logger.LogInformation("Backup job finished");
    }

    public async Task FailBackupJobAsync(Guid jobId, string errorMessage, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Failing backup job");
        
        var response = await _httpClient.PostAsJsonAsync(
            $"/api/BackupJobs/failed/",
            new FailedBackupJobRequest(jobId, errorMessage),
            cancellationToken);
        
        response.EnsureSuccessStatusCode();
        
        _logger.LogInformation("Backup job failed");
    }

    public async Task AddArtifactAsync(Guid jobId, string fileName, string objectKey, long size, string checksum,
        CancellationToken cancellationToken, string? payloadKind = null)
    {
        _logger.LogInformation("Adding artifact");

        using var verification = _clients.CreateClient(VerificationClient);
        using var response = await verification.PostAsJsonAsync(
            "api/BackupJobs/add_artifact/",
            new AddArtifactBackupJobRequest(jobId, fileName, objectKey, size, checksum, payloadKind),
            cancellationToken
        );
        
        response.EnsureSuccessStatusCode();
        
        _logger.LogInformation("Artifact added");
    }

    public async Task MarkPolicyExecutedAsync(Guid policyId, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Marking policy executed");

        var response = await _httpClient.PostAsync(
            $"api/Policies/mark_policy_executed/{policyId}",
            null,
            cancellationToken);
        
        response.EnsureSuccessStatusCode();
        
        _logger.LogInformation("Policy executed");
    }

    public async Task<UploadTicketResponse> RequestUploadTicketAsync(
        RequestUploadTicketRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _httpClient.PostAsJsonAsync(
            "api/BackupJobs/upload_ticket",
            request,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<UploadTicketResponse>(
            cancellationToken: cancellationToken);

        if (result == null)
        {
            throw new InvalidOperationException("Upload ticket response is empty.");
        }

        return result;
    }
    
    
}