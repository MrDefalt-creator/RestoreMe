using System.Net;
using System.Net.Http.Headers;
using Backup.Agent.Worker.Options;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using Backup.Agent.Worker.DTOs;
using Backup.Agent.Worker.Interfaces;

namespace Backup.Agent.Worker.Services;

public class MinioStorageClient : IMinioStorageClient
{
    
    private readonly TimeSpan _idleTimeout;
    private readonly HttpClient _httpClient;
    private readonly ILogger<MinioStorageClient> _logger;

    public MinioStorageClient(HttpClient httpClient, ILogger<MinioStorageClient> logger, IOptions<AgentOptions>? options = null)
    {
        _idleTimeout = TimeSpan.FromSeconds(options?.Value.TransferIdleTimeoutSeconds ?? 300);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<UploadObjectResult> UploadFileAsync(
        string uploadUrl,
        string filePath,
        string contentType,
        CancellationToken cancellationToken)
    {
        using var idle = StartTimer(cancellationToken);

        // Single pass over the artifact: the SHA256 is computed from the same bytes
        // as they stream out to MinIO, instead of a separate full read to hash and a
        // second full read to upload. Halves the disk I/O for every backup.
        await using var fileStream = File.OpenRead(filePath);
        var length = fileStream.Length;
        using var sha256 = SHA256.Create();
        var hashingStream = new CryptoStream(fileStream, sha256, CryptoStreamMode.Read);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, uploadUrl);
            using var streamContent = new UploadContent(hashingStream, length, idle, _idleTimeout);

            streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            streamContent.Headers.ContentLength = length;

            request.Content = streamContent;

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                idle.Token
            );

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new Exception($"Upload failed. StatusCode: {response.StatusCode}. Body: {body}");
            }
        }
        finally
        {
            // Dispose flushes the final SHA256 block so sha256.Hash is populated,
            // even on the error path.
            await hashingStream.DisposeAsync();
        }

        var checksum = Convert.ToHexString(sha256.Hash!).ToLowerInvariant();

        _logger.LogInformation(
            "Upload completed successfully. File: {FilePath}, Size: {Size}, Checksum: {Checksum}",
            filePath,
            length,
            checksum);

        return new UploadObjectResult(length, checksum);
    }

    public async Task DownloadFileAsync(
        string downloadUrl,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        using var idle = StartTimer(cancellationToken);
        using var response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, idle.Token);
        response.EnsureSuccessStatusCode();

        await using var fileStream = File.Create(destinationPath);
        await using var responseStream = await response.Content.ReadAsStreamAsync(idle.Token);
        await CopyWithProgressAsync(responseStream, fileStream, idle, _idleTimeout);
    }

    private CancellationTokenSource StartTimer(CancellationToken cancellationToken)
    {
        var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(_idleTimeout);
        return idle;
    }

    private static async Task CopyWithProgressAsync(Stream input, Stream output,
        CancellationTokenSource idle, TimeSpan timeout)
    {
        var buffer = new byte[64 * 1024];
        int count;
        while ((count = await input.ReadAsync(buffer, idle.Token)) != 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, count), idle.Token);
            idle.CancelAfter(timeout);
        }
    }

    private sealed class UploadContent(Stream source, long size, CancellationTokenSource idle, TimeSpan timeout)
        : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            CopyWithProgressAsync(source, stream, idle, timeout);

        protected override bool TryComputeLength(out long length)
        {
            length = size;
            return true;
        }
    }
}