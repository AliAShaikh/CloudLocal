using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();

        _app = builder.Build();

        _app.UseSwagger();
        _app.UseSwaggerUI(c =>
        {
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "CloudLocal API v1");
        });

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

        // Download multiple files as a ZIP archive
        _app.MapPost("/api/download-multiple", async (HttpRequest request) =>
        {
            var ids = await request.ReadFromJsonAsync<List<Guid>>();
            if (ids is null || ids.Count == 0)
                return Results.BadRequest(new { Error = "No files selected" });

            var files = await _db.SharedFiles
                .Where(f => ids.Contains(f.Id) && f.IsAvailable)
                .ToListAsync();

            if (files.Count == 0)
                return Results.NotFound(new { Error = "No valid files found" });

            request.HttpContext.Response.ContentType = "application/zip";
            request.HttpContext.Response.Headers.Append("Content-Disposition", "attachment; filename=\"CloudLocal_Download.zip\"");

            using (var archive = new ZipArchive(request.HttpContext.Response.BodyWriter.AsStream(), ZipArchiveMode.Create))
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    if (!File.Exists(file.FilePath)) continue;
                    
                    var entryName = file.FileName;
                    int counter = 1;
                    while (!names.Add(entryName))
                    {
                        var ext = Path.GetExtension(file.FileName);
                        var baseName = Path.GetFileNameWithoutExtension(file.FileName);
                        entryName = $"{baseName} ({counter}){ext}";
                        counter++;
                    }

                    var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                    using var entryStream = entry.Open();
                    using var fileStream = File.OpenRead(file.FilePath);
                    await fileStream.CopyToAsync(entryStream);
                }
            }

            return Results.Empty;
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
        }).DisableAntiforgery();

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

        // Modern HTML interface for easy phone-to-PC file transfers
        _app.MapGet("/", async () =>
        {
            var assembly = typeof(TransferServer).Assembly;
            using var stream = assembly.GetManifestResourceStream("CloudLocal.Core.Web.index.html");
            if (stream == null) return Results.NotFound("index.html not found in embedded resources.");
            using var reader = new System.IO.StreamReader(stream);
            var html = await reader.ReadToEndAsync();
            return Results.Content(html, "text/html");
        });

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
