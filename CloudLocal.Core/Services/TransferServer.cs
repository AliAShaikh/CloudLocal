using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Data;
using CloudLocal.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CloudLocal.Core.Services;

/// <summary>
/// Embedded Kestrel-based HTTP server for high-speed file transfers.
/// Exposes Minimal API endpoints for listing, uploading, and downloading files.
/// </summary>
public class TransferServer : IDisposable
{
    private WebApplication? _app;
    private readonly int _port;
    private readonly AppDbContext _db;
    private readonly FileIndexer _indexer;

    // 50 GB max request body
    private const long MaxRequestBodySize = 50L * 1024 * 1024 * 1024;

    public TransferServer(int port, AppDbContext db, FileIndexer indexer)
    {
        _port = port;
        _db = db;
        _indexer = indexer;
    }

    /// <summary>
    /// Starts the Kestrel transfer server on the specified port, bound to all interfaces.
    /// </summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        var builder = WebApplication.CreateBuilder();

        // Configure Kestrel for large file transfers
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = MaxRequestBodySize;
            options.ListenAnyIP(_port);
        });

        builder.Services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = MaxRequestBodySize;
        });

        _app = builder.Build();

        // --- Minimal API endpoints ---

        // Health check / device info
        _app.MapGet("/api/info", () =>
        {
            var ips = DiscoveryService.GetLocalIpAddresses();
            return Results.Ok(new
            {
                Name = Environment.MachineName,
                IPs = ips,
                Port = _port,
                DeviceType = "Desktop",
                Platform = Environment.OSVersion.ToString(),
            });
        });

        // List all shared files
        _app.MapGet("/api/files", async () =>
        {
            var files = await _indexer.GetFilesAsync();
            return Results.Ok(files.Select(f => new
            {
                f.Id,
                f.FileName,
                f.SizeBytes,
                f.MimeType,
                f.Category,
                f.Sha256Hash,
                f.IndexedAt,
                f.IsAvailable,
            }));
        });

        // Download a file by ID
        _app.MapGet("/api/download/{id:guid}", async (Guid id) =>
        {
            var file = await _db.SharedFiles.FindAsync(id);
            if (file is null || !File.Exists(file.FilePath))
                return Results.NotFound(new { Error = "File not found" });

            return Results.File(file.FilePath, file.MimeType, file.FileName, enableRangeProcessing: true);
        });

        // Upload a file
        _app.MapPost("/api/upload", async (HttpRequest request) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest(new { Error = "Expected multipart form data" });

            var form = await request.ReadFormAsync();
            var uploaded = new List<object>();

            // Determine save directory
            var saveDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "CloudLocal", "Received");
            Directory.CreateDirectory(saveDir);

            foreach (var formFile in form.Files)
            {
                var savePath = Path.Combine(saveDir, formFile.FileName);

                // Avoid overwriting: append number if file exists
                var counter = 1;
                var baseName = Path.GetFileNameWithoutExtension(formFile.FileName);
                var ext = Path.GetExtension(formFile.FileName);
                while (File.Exists(savePath))
                {
                    savePath = Path.Combine(saveDir, $"{baseName} ({counter}){ext}");
                    counter++;
                }

                await using (var stream = new FileStream(savePath, FileMode.Create))
                {
                    await formFile.CopyToAsync(stream);
                }

                // Index the received file
                var indexed = await _indexer.IndexFileAsync(savePath);

                // Record the transfer
                if (indexed is not null)
                {
                    _db.TransferRecords.Add(new TransferRecord
                    {
                        FileId = indexed.Id,
                        FileName = indexed.FileName,
                        SizeBytes = indexed.SizeBytes,
                        SenderDevice = request.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        ReceiverDevice = Environment.MachineName,
                        Direction = TransferDirection.Download,
                        Status = TransferStatus.Completed,
                        BytesTransferred = indexed.SizeBytes,
                        CompletedAt = DateTime.UtcNow,
                    });
                    await _db.SaveChangesAsync();
                }

                uploaded.Add(new
                {
                    FileName = formFile.FileName,
                    SizeBytes = formFile.Length,
                    SavedTo = savePath,
                });
            }

            return Results.Ok(new { Success = true, Files = uploaded });
        });

        // Get transfer history
        _app.MapGet("/api/transfers", async () =>
        {
            var records = await _db.TransferRecords
                .OrderByDescending(t => t.StartedAt)
                .Take(100)
                .ToListAsync();
            return Results.Ok(records);
        });

        // Get storage stats
        _app.MapGet("/api/stats", async () =>
        {
            var files = await _db.SharedFiles.ToListAsync();
            var totalSize = files.Sum(f => f.SizeBytes);
            var categories = files
                .GroupBy(f => f.Category)
                .ToDictionary(g => g.Key, g => new { Count = g.Count(), Size = g.Sum(f => f.SizeBytes) });

            return Results.Ok(new
            {
                TotalFiles = files.Count,
                TotalSize = totalSize,
                Categories = categories,
            });
        });

        // Simple HTML interface for easy phone-to-PC uploads via browser
        _app.MapGet("/", () => Results.Content(
            "<html><head><meta name='viewport' content='width=device-width, initial-scale=1'>" +
            "<style>body{font-family:sans-serif; padding:20px; background:#1e1e2e; color:#cdd6f4;}" +
            "button{padding:12px 20px; background:#89b4fa; border:none; border-radius:8px; color:#1e1e2e; font-weight:bold; margin-top:16px; width:100%;}" +
            "input[type=file]{margin-top:16px; padding:12px; background:#313244; border-radius:8px; width:100%; box-sizing:border-box;}</style></head>" +
            "<body><h2>☁ CloudLocal Upload</h2>" +
            "<p>Select a file to send to your PC:</p>" +
            "<form action='/api/upload' method='POST' enctype='multipart/form-data'>" +
            "<input type='file' name='file' multiple />" +
            "<button type='submit'>Upload to PC</button>" +
            "</form></body></html>", "text/html"));

        await _app.StartAsync(ct);
    }

    /// <summary>
    /// Stops the transfer server.
    /// </summary>
    public async Task StopAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
    }

    public void Dispose()
    {
        _app?.DisposeAsync().AsTask().Wait();
        GC.SuppressFinalize(this);
    }
}
