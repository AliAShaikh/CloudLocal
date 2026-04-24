using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Models;

namespace CloudLocal.Core.Services;

/// <summary>
/// HTTP client for downloading files from remote CloudLocal peers.
/// Supports chunked transfers with progress reporting.
/// </summary>
public class TransferEngine : IDisposable
{
    private readonly HttpClient _httpClient;

    // 8 MB read buffer for high-speed transfer
    private const int TransferBufferSize = 8 * 1024 * 1024;

    public TransferEngine()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromHours(24) // Large file transfers can take a long time
        };
    }

    /// <summary>
    /// Lists all shared files on a remote device.
    /// </summary>
    public async Task<List<SharedFile>> ListRemoteFilesAsync(DeviceInfo device, CancellationToken ct = default)
    {
        var response = await _httpClient.GetAsync($"{device.BaseUrl}/api/files", ct);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct);
        return JsonSerializer.Deserialize<List<SharedFile>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? [];
    }

    /// <summary>
    /// Downloads a file from a remote device with progress reporting.
    /// </summary>
    /// <param name="device">The remote device to download from.</param>
    /// <param name="fileId">The ID of the file on the remote device.</param>
    /// <param name="savePath">Local path to save the downloaded file.</param>
    /// <param name="progress">Progress reporter: (bytesReceived, totalBytes).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if download succeeded, false otherwise.</returns>
    public async Task<bool> DownloadFileAsync(
        DeviceInfo device,
        Guid fileId,
        string savePath,
        IProgress<(long bytesReceived, long totalBytes)>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync(
                $"{device.BaseUrl}/api/download/{fileId}",
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1;
            await using var contentStream = await response.Content.ReadAsStreamAsync(ct);

            // Ensure directory exists
            var dir = Path.GetDirectoryName(savePath);
            if (dir is not null) Directory.CreateDirectory(dir);

            await using var fileStream = new FileStream(savePath, FileMode.Create, FileAccess.Write,
                FileShare.None, TransferBufferSize, useAsync: true);

            var buffer = new byte[TransferBufferSize];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;
                progress?.Report((totalRead, totalBytes));
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Uploads a file to a remote device with progress reporting.
    /// </summary>
    public async Task<bool> UploadFileAsync(
        DeviceInfo device,
        string filePath,
        IProgress<(long bytesSent, long totalBytes)>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists) return false;

            using var content = new MultipartFormDataContent();
            var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read,
                FileShare.Read, TransferBufferSize, useAsync: true);

            var streamContent = new EngineProgressStreamContent(fileStream, TransferBufferSize, (sent) =>
            {
                progress?.Report((sent, fileInfo.Length));
            });

            content.Add(streamContent, "files", fileInfo.Name);

            using var response = await _httpClient.PostAsync($"{device.BaseUrl}/api/upload", content, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// A stream content wrapper that reports upload progress.
/// </summary>
internal class EngineProgressStreamContent : HttpContent
{
    private readonly Stream _stream;
    private readonly int _bufferSize;
    private readonly Action<long> _onProgress;

    public EngineProgressStreamContent(Stream stream, int bufferSize, Action<long> onProgress)
    {
        _stream = stream;
        _bufferSize = bufferSize;
        _onProgress = onProgress;
    }

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        var buffer = new byte[_bufferSize];
        long totalSent = 0;
        int bytesRead;

        while ((bytesRead = await _stream.ReadAsync(buffer)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, bytesRead));
            totalSent += bytesRead;
            _onProgress(totalSent);
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _stream.Length;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _stream.Dispose();
        base.Dispose(disposing);
    }
}
