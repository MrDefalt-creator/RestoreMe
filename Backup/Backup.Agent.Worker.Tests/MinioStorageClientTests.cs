using System.Net;
using System.Security.Cryptography;
using System.Text;
using Backup.Agent.Worker.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backup.Agent.Worker.Tests;

/// <summary>
/// Pins <see cref="MinioStorageClient"/> against a fake HTTP transport. The
/// headline guarantee is single-pass integrity: the returned SHA256 is computed
/// from exactly the bytes that were streamed to MinIO (not a separate read), so a
/// truncated/altered upload can never report a checksum that disagrees with what
/// actually landed.
/// </summary>
public sealed class MinioStorageClientTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    [Fact]
    public async Task Upload_ComputesChecksum_OverExactlyTheBytesStreamedToServer()
    {
        var bytes = Encoding.UTF8.GetBytes("single-pass-payload-1234567890-abcdef");
        var file = CreateTempFile(bytes);
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK);
        var client = new MinioStorageClient(new HttpClient(handler), NullLogger<MinioStorageClient>.Instance);

        var result = await client.UploadFileAsync("https://minio/put", file, "application/octet-stream", CancellationToken.None);

        Assert.Equal(bytes, handler.CapturedRequestBody);   // the whole file really went out
        Assert.Equal(Sha256Hex(bytes), result.Checksum);    // hash is over those same bytes
        Assert.Equal(bytes.Length, result.Size);
    }

    [Fact]
    public async Task Upload_StalledTransportCancelsOnIdleTimeout()
    {
        using var http = new HttpClient(new StalledHandler()) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new MinioStorageClient(http, NullLogger<MinioStorageClient>.Instance,
            Microsoft.Extensions.Options.Options.Create(new Backup.Agent.Worker.Options.AgentOptions { TransferIdleTimeoutSeconds = 1 }));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.UploadFileAsync("https://minio/put", CreateTempFile([1]), "application/octet-stream", guard.Token));
        Assert.False(guard.IsCancellationRequested);
    }

    private sealed class StalledHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Upload_SetsContentTypeAndContentLength()
    {
        var file = CreateTempFile(Encoding.UTF8.GetBytes("abc"));
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK);
        var client = new MinioStorageClient(new HttpClient(handler), NullLogger<MinioStorageClient>.Instance);

        await client.UploadFileAsync("https://minio/put", file, "application/zstd", CancellationToken.None);

        Assert.Equal("application/zstd", handler.CapturedContentType);
        Assert.Equal(3, handler.CapturedContentLength);
    }

    [Fact]
    public async Task Upload_EmptyFile_ChecksumIsSha256OfEmpty()
    {
        var file = CreateTempFile([]);
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK);
        var client = new MinioStorageClient(new HttpClient(handler), NullLogger<MinioStorageClient>.Instance);

        var result = await client.UploadFileAsync("https://minio/put", file, "application/octet-stream", CancellationToken.None);

        Assert.Equal(Sha256Hex([]), result.Checksum);
        Assert.Equal(0, result.Size);
    }

    [Fact]
    public async Task Upload_NonSuccessStatus_ThrowsWithStatusAndBody()
    {
        var file = CreateTempFile(Encoding.UTF8.GetBytes("abc"));
        var handler = new StubHttpMessageHandler(HttpStatusCode.Forbidden, responseText: "access denied");
        var client = new MinioStorageClient(new HttpClient(handler), NullLogger<MinioStorageClient>.Instance);

        var ex = await Assert.ThrowsAsync<Exception>(
            () => client.UploadFileAsync("https://minio/put", file, "application/octet-stream", CancellationToken.None));

        Assert.Contains("Forbidden", ex.Message);
        Assert.Contains("access denied", ex.Message);
    }

    [Fact]
    public async Task Download_WritesResponseBodyToDestination()
    {
        var payload = Encoding.UTF8.GetBytes("artifact-bytes-on-the-wire");
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK, responseBody: payload);
        var client = new MinioStorageClient(new HttpClient(handler), NullLogger<MinioStorageClient>.Instance);
        var dest = ReserveTempPath();

        await client.DownloadFileAsync("https://minio/get", dest, CancellationToken.None);

        Assert.Equal(payload, File.ReadAllBytes(dest));
    }

    // ---- helpers ---------------------------------------------------------

    private static string Sha256Hex(byte[] data)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(data)).ToLowerInvariant();
    }

    private string CreateTempFile(byte[] contents)
    {
        var path = ReserveTempPath();
        File.WriteAllBytes(path, contents);
        return path;
    }

    private string ReserveTempPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"restorme_minio_test_{Guid.NewGuid():N}.tmp");
        _tempPaths.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var path in _tempPaths)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { /* best-effort cleanup */ }
        }
    }

    // ---- fakes -----------------------------------------------------------

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly byte[]? _responseBody;
        private readonly string? _responseText;

        public StubHttpMessageHandler(HttpStatusCode status, byte[]? responseBody = null, string? responseText = null)
        {
            _status = status;
            _responseBody = responseBody;
            _responseText = responseText;
        }

        public byte[]? CapturedRequestBody { get; private set; }
        public string? CapturedContentType { get; private set; }
        public long? CapturedContentLength { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
            {
                // Reading the content drives the client's hashing stream to EOF,
                // exercising the real single-pass path.
                CapturedRequestBody = await request.Content.ReadAsByteArrayAsync(cancellationToken);
                CapturedContentType = request.Content.Headers.ContentType?.MediaType;
                CapturedContentLength = request.Content.Headers.ContentLength;
            }

            var response = new HttpResponseMessage(_status);
            if (_responseBody is not null) response.Content = new ByteArrayContent(_responseBody);
            else if (_responseText is not null) response.Content = new StringContent(_responseText);
            return response;
        }
    }
}
