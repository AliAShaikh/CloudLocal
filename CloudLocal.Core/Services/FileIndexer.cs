using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Data;
using CloudLocal.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace CloudLocal.Core.Services;

/// <summary>
/// Indexes files for sharing using SHA-256 hashing for integrity and deduplication.
/// </summary>
public class FileIndexer
{
    private readonly AppDbContext _db;

    // Buffer size for hashing large files (1 MB chunks)
    private const int HashBufferSize = 1024 * 1024;

    private static readonly Dictionary<string, string> MimeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        [".mp4"] = "video/mp4", [".mkv"] = "video/x-matroska", [".avi"] = "video/x-msvideo",
        [".mov"] = "video/quicktime", [".wmv"] = "video/x-ms-wmv", [".webm"] = "video/webm",
        // Image
        [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".png"] = "image/png",
        [".gif"] = "image/gif", [".bmp"] = "image/bmp", [".webp"] = "image/webp",
        [".svg"] = "image/svg+xml", [".ico"] = "image/x-icon",
        // Audio
        [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav", [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg", [".aac"] = "audio/aac",
        // Document
        [".pdf"] = "application/pdf", [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".ppt"] = "application/vnd.ms-powerpoint", [".txt"] = "text/plain",
        [".csv"] = "text/csv", [".json"] = "application/json", [".xml"] = "application/xml",
        // Archive
        [".zip"] = "application/zip", [".rar"] = "application/x-rar-compressed",
        [".7z"] = "application/x-7z-compressed", [".tar"] = "application/x-tar",
        [".gz"] = "application/gzip",
    };

    public FileIndexer(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Computes the SHA-256 hash of a file. Reads in chunks for memory efficiency on large files.
    /// </summary>
    public static async Task<string> ComputeHashAsync(string filePath, CancellationToken ct = default)
    {
        using var sha256 = SHA256.Create();
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read,
            FileShare.Read, HashBufferSize, useAsync: true);

        var buffer = new byte[HashBufferSize];
        int bytesRead;
        while ((bytesRead = await stream.ReadAsync(buffer, ct)) > 0)
        {
            sha256.TransformBlock(buffer, 0, bytesRead, null, 0);
        }
        sha256.TransformFinalBlock([], 0, 0);

        return Convert.ToHexStringLower(sha256.Hash!);
    }

    /// <summary>
    /// Indexes a single file: computes hash, detects MIME type, and stores in the database.
    /// Returns null if the file path is already indexed.
    /// </summary>
    public async Task<SharedFile?> IndexFileAsync(string filePath, CancellationToken ct = default)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath)) return null;

        // Check if already indexed
        var existing = await _db.SharedFiles
            .FirstOrDefaultAsync(f => f.FilePath == fullPath, ct);
        if (existing is not null)
        {
            // Re-check if file changed
            var info = new FileInfo(fullPath);
            if (info.LastWriteTimeUtc == existing.LastModified && info.Length == existing.SizeBytes)
                return existing;

            // File changed, update it
            existing.SizeBytes = info.Length;
            existing.LastModified = info.LastWriteTimeUtc;
            existing.Sha256Hash = await ComputeHashAsync(fullPath, ct);
            existing.IndexedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return existing;
        }

        var fileInfo = new FileInfo(fullPath);
        var ext = fileInfo.Extension;
        var mimeType = MimeMap.GetValueOrDefault(ext, "application/octet-stream");

        var sharedFile = new SharedFile
        {
            FileName = fileInfo.Name,
            FilePath = fullPath,
            SizeBytes = fileInfo.Length,
            MimeType = mimeType,
            Category = GetCategory(mimeType),
            LastModified = fileInfo.LastWriteTimeUtc,
            Sha256Hash = await ComputeHashAsync(fullPath, ct),
        };

        _db.SharedFiles.Add(sharedFile);
        await _db.SaveChangesAsync(ct);
        return sharedFile;
    }

    /// <summary>
    /// Indexes all files in a directory recursively.
    /// </summary>
    public async Task<List<SharedFile>> IndexDirectoryAsync(string directoryPath,
        IProgress<(int current, int total, string fileName)>? progress = null,
        CancellationToken ct = default)
    {
        var files = Directory.GetFiles(directoryPath, "*", SearchOption.AllDirectories);
        var indexed = new List<SharedFile>();

        for (int i = 0; i < files.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((i + 1, files.Length, Path.GetFileName(files[i])));

            var result = await IndexFileAsync(files[i], ct);
            if (result is not null) indexed.Add(result);
        }

        return indexed;
    }

    /// <summary>
    /// Gets all indexed files, optionally filtered by category.
    /// </summary>
    public async Task<List<SharedFile>> GetFilesAsync(string? category = null, CancellationToken ct = default)
    {
        var query = _db.SharedFiles.AsQueryable();
        if (!string.IsNullOrEmpty(category) && category != "all")
            query = query.Where(f => f.Category == category);

        return await query.OrderByDescending(f => f.IndexedAt).ToListAsync(ct);
    }

    /// <summary>
    /// Removes a file from the index (does not delete from disk).
    /// </summary>
    public async Task<bool> RemoveFromIndexAsync(Guid fileId, CancellationToken ct = default)
    {
        var file = await _db.SharedFiles.FindAsync([fileId], ct);
        if (file is null) return false;

        _db.SharedFiles.Remove(file);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Verifies file integrity by recomputing the SHA-256 hash.
    /// </summary>
    public static async Task<bool> VerifyIntegrityAsync(string filePath, string expectedHash,
        CancellationToken ct = default)
    {
        var actualHash = await ComputeHashAsync(filePath, ct);
        return string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetCategory(string mimeType)
    {
        if (mimeType.StartsWith("image/")) return "image";
        if (mimeType.StartsWith("video/")) return "video";
        if (mimeType.StartsWith("audio/")) return "audio";
        if (mimeType.StartsWith("text/") || mimeType.Contains("document") || mimeType.Contains("pdf"))
            return "document";
        if (mimeType.Contains("zip") || mimeType.Contains("tar") || mimeType.Contains("compress")
            || mimeType.Contains("archive") || mimeType.Contains("7z") || mimeType.Contains("rar"))
            return "archive";
        return "other";
    }
}
