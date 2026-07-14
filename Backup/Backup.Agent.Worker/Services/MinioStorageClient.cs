using System.Net.Http.Headers;
using System.Security.Cryptography;
using Backup.Agent.Worker.DTOs;
using Backup.Agent.Worker.Interfaces;

namespace Backup.Agent.Worker.Services;

public class MinioStorageClient : IMinioStorageClient
{
    
    private readonly HttpClient _httpClient;
    private readonly ILogger<MinioStorageClient> _logger;

    public MinioStorageClient(HttpClient httpClient, ILogger<MinioStorageClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<UploadObjectResult> UploadFileAsync(
        string uploadUrl,
        string filePath,
        string contentType,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(filePath);

        // Single pass over the artifact: the SHA256 is computed from the same bytes
        // as they stream out to MinIO, instead of a separate full read to hash and a
        // second full read to upload. Halves the disk I/O for every backup.
        await using var fileStream = File.OpenRead(filePath);
        using var sha256 = SHA256.Create();
        var hashingStream = new CryptoStream(fileStream, sha256, CryptoStreamMode.Read);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, uploadUrl);
            using var streamContent = new StreamContent(hashingStream);

            streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            streamContent.Headers.ContentLength = fileInfo.Length;

            request.Content = streamContent;

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                cancellationToken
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
            fileInfo.Length,
            checksum);

        return new UploadObjectResult(fileInfo.Length, checksum);
    }

    public async Task DownloadFileAsync(
        string downloadUrl,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var fileStream = File.Create(destinationPath);
        await response.Content.CopyToAsync(fileStream, cancellationToken);
    }
}