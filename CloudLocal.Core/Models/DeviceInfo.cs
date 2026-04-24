using System;

namespace CloudLocal.Core.Models;

/// <summary>
/// Represents a device discovered on the local network.
/// </summary>
public class DeviceInfo
{
    /// <summary>Unique identifier for this device instance.</summary>
    public string DeviceId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Human-readable device name (e.g. hostname).</summary>
    public string Name { get; set; } = Environment.MachineName;

    /// <summary>IP address on the LAN.</summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>Port the transfer server is listening on.</summary>
    public int Port { get; set; } = 5050;

    /// <summary>Device type: Desktop, Phone, Tablet.</summary>
    public string DeviceType { get; set; } = "Desktop";

    /// <summary>Operating system info.</summary>
    public string Platform { get; set; } = Environment.OSVersion.ToString();

    /// <summary>When the device was last seen on the network.</summary>
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;

    /// <summary>Whether this device is the current local device.</summary>
    public bool IsLocal { get; set; }

    /// <summary>Number of shared files on this device.</summary>
    public int SharedFileCount { get; set; }

    /// <summary>Base URL for the transfer API.</summary>
    public string BaseUrl => $"http://{IpAddress}:{Port}";
}
