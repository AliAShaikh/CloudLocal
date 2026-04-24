using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Data;
using CloudLocal.Core.Models;

namespace CloudLocal.Core.Services;

/// <summary>
/// HTTP client for transferring files to/from peer devices discovered on the LAN.
/// </summary>
public class TransferClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly AppDbContext _db;

    // 64 KB read buffer for streaming downloads
    private const int BufferSize = 64 * 1024;

    public TransferClient(AppDbContext db)
    {
        _db = db;
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromHours(2), // Large file transfers can take a while
        };
    }

    /// <summary>
    /// Downloads a file from a peer device by file ID.
    /// </summary>
    public async Task<TransferRecord> DownloadFileAsync(
        DeviceInfo peer,
        Guid fileId,
        string fileName,
        string saveDirectory,
        IProgress<(long bytesTransferred, long totalBytes)>? progress = null,
        CancellationToken ct = default)
    {
        var record = new TransferRecord
        {
            FileId = fileId,
            FileName = fileName,
            SenderDevice = peer.Name,
            ReceiverDevice = Environment.MachineName,
            Direction = TransferDirection.Download,
            Status = TransferStatus.InProgress,
        };
        _db.TransferRecords.Add(record);
        await _db.SaveChangesAsync(ct);

        try
        {
            var url = $"{peer.BaseUrl}/api/download/{fileId}";
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1;
            record.SizeBytes = totalBytes;

            Directory.CreateDirectory(saveDirectory);
            var savePath = Path.Combine(saveDirectory, fileName);

            // Avoid overwriting
            var counter = 1;
            var baseName = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            while (File.Exists(savePath))
            {
                savePath = Path.Combine(saveDirectory, $"{baseName} ({counter}){ext}");
                counter++;
            }

            await using var contentStream = await response.Content.ReadAsStreamAsync(ct);
            await using var fileStream = new FileStream(savePath, FileMode.Create, FileAccess.Write,
                FileShare.None, BufferSize, useAsync: true);

            var buffer = new byte[BufferSize];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await contentStream.ReadAsync(buffer, ct)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                totalRead += bytesRead;
                record.BytesTransferred = totalRead;
                progress?.Report((totalRead, totalBytes));
            }

            record.Status = TransferStatus.Completed;
            record.CompletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return record;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            record.Status = TransferStatus.Failed;
            record.ErrorMessage = ex.Message;
            await _db.SaveChangesAsync(CancellationToken.None);
            return record;
        }
        catch (OperationCanceledException)
        {
            record.Status = TransferStatus.Cancelled;
            await _db.SaveChangesAsync(CancellationToken.None);
            return record;
        }
    }

    /// <summary>
    /// Uploads a local file to a peer device.
    /// </summary>
    public async Task<TransferRecord> UploadFileAsync(
        DeviceInfo peer,
        string filePath,
        IProgress<(long bytesTransferred, long totalBytes)>? progress = null,
        CancellationToken ct = default)
    {
        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
            throw new FileNotFoundException("File not found", filePath);

        var record = new TransferRecord
        {
            FileName = fileInfo.Name,
            SizeBytes = fileInfo.Length,
            SenderDevice = Environment.MachineName,
            ReceiverDevice = peer.Name,
            Direction = TransferDirection.Upload,
            Status = TransferStatus.InProgress,
        };
        _db.TransferRecords.Add(record);
        await _db.SaveChangesAsync(ct);

        try
        {
            var url = $"{peer.BaseUrl}/api/upload";

            await using var fileStream = fileInfo.OpenRead();
            var streamContent = new ClientProgressStreamContent(fileStream, BufferSize, (transferred) =>
            {
                record.BytesTransferred = transferred;
                progress?.Report((transferred, fileInfo.Length));
            });
            streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

            using var form = new MultipartFormDataContent();
            form.Add(streamContent, "file", fileInfo.Name);

            using var response = await _http.PostAsync(url, form, ct);
            response.EnsureSuccessStatusCode();

            record.Status = TransferStatus.Completed;
            record.BytesTransferred = fileInfo.Length;
            record.CompletedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return record;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            record.Status = TransferStatus.Failed;
            record.ErrorMessage = ex.Message;
            await _db.SaveChangesAsync(CancellationToken.None);
            return record;
        }
        catch (OperationCanceledException)
        {
            record.Status = TransferStatus.Cancelled;
            await _db.SaveChangesAsync(CancellationToken.None);
            return record;
        }
    }

    /// <summary>
    /// Lists files available on a peer device.
    /// </summary>
    public async Task<string> GetPeerFilesJsonAsync(DeviceInfo peer, CancellationToken ct = default)
    {
        var url = $"{peer.BaseUrl}/api/files";
        return await _http.GetStringAsync(url, ct);
    }

    /// <summary>
    /// Gets stats from a peer device.
    /// </summary>
    public async Task<string> GetPeerStatsJsonAsync(DeviceInfo peer, CancellationToken ct = default)
    {
        var url = $"{peer.BaseUrl}/api/stats";
        return await _http.GetStringAsync(url, ct);
    }

    public void Dispose()
    {
        _http.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// A stream content wrapper that reports upload progress.
/// </summary>
internal class ClientProgressStreamContent : StreamContent
{
    private readonly Stream _innerStream;
    private readonly int _bufferSize;
    private readonly Action<long> _onProgress;

    public ClientProgressStreamContent(Stream stream, int bufferSize, Action<long> onProgress)
        : base(stream, bufferSize)
    {
        _innerStream = stream;
        _bufferSize = bufferSize;
        _onProgress = onProgress;
    }

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        var buffer = new byte[_bufferSize];
        long totalSent = 0;
        int bytesRead;

        while ((bytesRead = await _innerStream.ReadAsync(buffer)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, bytesRead));
            totalSent += bytesRead;
            _onProgress(totalSent);
        }
    }
}
