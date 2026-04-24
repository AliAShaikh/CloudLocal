using System;
using System.ComponentModel.DataAnnotations;

namespace CloudLocal.Core.Models;

/// <summary>
/// Records a completed or in-progress file transfer between two devices.
/// </summary>
public class TransferRecord
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>FK to the shared file.</summary>
    public Guid FileId { get; set; }

    /// <summary>Name of the file transferred.</summary>
    [MaxLength(512)]
    public string FileName { get; set; } = string.Empty;

    /// <summary>Size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>IP or name of the sender device.</summary>
    [MaxLength(256)]
    public string SenderDevice { get; set; } = string.Empty;

    /// <summary>IP or name of the receiver device.</summary>
    [MaxLength(256)]
    public string ReceiverDevice { get; set; } = string.Empty;

    /// <summary>Transfer direction from this device's perspective.</summary>
    public TransferDirection Direction { get; set; }

    /// <summary>Current status of the transfer.</summary>
    public TransferStatus Status { get; set; } = TransferStatus.Pending;

    /// <summary>Bytes transferred so far.</summary>
    public long BytesTransferred { get; set; }

    /// <summary>When the transfer started.</summary>
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;

    /// <summary>When the transfer completed (if finished).</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>Error message if the transfer failed.</summary>
    [MaxLength(1024)]
    public string? ErrorMessage { get; set; }
}

public enum TransferDirection
{
    Upload,
    Download
}

public enum TransferStatus
{
    Pending,
    InProgress,
    Completed,
    Failed,
    Cancelled
}
