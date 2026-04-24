using System;
using System.ComponentModel.DataAnnotations;

namespace CloudLocal.Core.Models;

/// <summary>
/// Represents a file that has been indexed and shared on the local network.
/// </summary>
public class SharedFile
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Full original file name including extension.</summary>
    [Required, MaxLength(512)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Absolute path to the file on the host device.</summary>
    [Required, MaxLength(2048)]
    public string FilePath { get; set; } = string.Empty;

    /// <summary>File size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>SHA-256 hash of the file content for integrity and dedup.</summary>
    [MaxLength(64)]
    public string Sha256Hash { get; set; } = string.Empty;

    /// <summary>MIME type (e.g. "video/mp4", "image/png").</summary>
    [MaxLength(128)]
    public string MimeType { get; set; } = "application/octet-stream";

    /// <summary>Category derived from MIME type.</summary>
    [MaxLength(32)]
    public string Category { get; set; } = "other";

    /// <summary>When the file was first indexed.</summary>
    public DateTime IndexedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When the file was last modified on disk.</summary>
    public DateTime LastModified { get; set; }

    /// <summary>Whether this file is currently available for transfer.</summary>
    public bool IsAvailable { get; set; } = true;
}
