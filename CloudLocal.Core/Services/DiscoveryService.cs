using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CloudLocal.Core.Models;

namespace CloudLocal.Core.Services;

/// <summary>
/// UDP broadcast-based device discovery for the local network.
/// Devices announce themselves and listen for other devices on the same subnet.
/// </summary>
public class DiscoveryService : IDisposable
{
    private const int DiscoveryPort = 5051;
    private const string MagicHeader = "CLOUDLOCAL_V1";
    private const int AnnounceIntervalMs = 3000;
    private const int DeviceTimeoutMs = 10000;

    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private readonly DeviceInfo _localDevice;
    private readonly Dictionary<string, DeviceInfo> _discoveredDevices = new();
    private readonly object _lock = new();

    /// <summary>Fired when a new device is discovered on the network.</summary>
    public event Action<DeviceInfo>? DeviceDiscovered;

    /// <summary>Fired when a device goes offline (timed out).</summary>
    public event Action<DeviceInfo>? DeviceLost;

    /// <summary>Fired whenever the device list changes.</summary>
    public event Action<IReadOnlyList<DeviceInfo>>? DevicesChanged;

    public DiscoveryService(DeviceInfo localDevice)
    {
        _localDevice = localDevice;
        _localDevice.IsLocal = true;
    }

    /// <summary>
    /// Gets all currently discovered devices (including local).
    /// </summary>
    public IReadOnlyList<DeviceInfo> GetDevices()
    {
        lock (_lock)
        {
            var list = new List<DeviceInfo> { _localDevice };
            list.AddRange(_discoveredDevices.Values);
            return list;
        }
    }

    /// <summary>
    /// Starts broadcasting presence and listening for other devices.
    /// </summary>
    public void Start()
    {
        _cts = new CancellationTokenSource();

        try
        {
            _udpClient = new UdpClient();
            _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            _udpClient.EnableBroadcast = true;
        }
        catch (SocketException)
        {
            // Port might be in use; try without binding (send-only mode)
            _udpClient = new UdpClient();
            _udpClient.EnableBroadcast = true;
        }

        // Start announce loop
        _ = AnnounceLoopAsync(_cts.Token);

        // Start listener loop
        _ = ListenLoopAsync(_cts.Token);

        // Start cleanup loop
        _ = CleanupLoopAsync(_cts.Token);
    }

    /// <summary>
    /// Stops discovery and releases resources.
    /// </summary>
    public void Stop()
    {
        _cts?.Cancel();
        _udpClient?.Close();
        _udpClient?.Dispose();
        _udpClient = null;
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var announcement = new
                {
                    Header = MagicHeader,
                    _localDevice.DeviceId,
                    _localDevice.Name,
                    _localDevice.Port,
                    _localDevice.DeviceType,
                    _localDevice.Platform,
                    _localDevice.SharedFileCount,
                };

                var json = JsonSerializer.Serialize(announcement);
                var data = Encoding.UTF8.GetBytes(json);
                var endpoint = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);

                if (_udpClient is not null)
                {
                    await _udpClient.SendAsync(data, data.Length, endpoint);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Swallow transient network errors
            }

            try { await Task.Delay(AnnounceIntervalMs, ct); }
            catch (TaskCanceledException) { break; }
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udpClient is not null)
        {
            try
            {
                var result = await _udpClient.ReceiveAsync(ct);
                var json = Encoding.UTF8.GetString(result.Buffer);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                // Validate magic header
                if (!root.TryGetProperty("Header", out var header) ||
                    header.GetString() != MagicHeader)
                    continue;

                var deviceId = root.GetProperty("DeviceId").GetString()!;

                // Skip our own announcements
                if (deviceId == _localDevice.DeviceId)
                    continue;

                var device = new DeviceInfo
                {
                    DeviceId = deviceId,
                    Name = root.GetProperty("Name").GetString() ?? "Unknown",
                    IpAddress = result.RemoteEndPoint.Address.ToString(),
                    Port = root.GetProperty("Port").GetInt32(),
                    DeviceType = root.GetProperty("DeviceType").GetString() ?? "Desktop",
                    Platform = root.GetProperty("Platform").GetString() ?? "Unknown",
                    SharedFileCount = root.TryGetProperty("SharedFileCount", out var sfc) ? sfc.GetInt32() : 0,
                    LastSeen = DateTime.UtcNow,
                    IsLocal = false,
                };

                bool isNew;
                lock (_lock)
                {
                    isNew = !_discoveredDevices.ContainsKey(deviceId);
                    _discoveredDevices[deviceId] = device;
                }

                if (isNew)
                {
                    DeviceDiscovered?.Invoke(device);
                }
                DevicesChanged?.Invoke(GetDevices());
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                await Task.Delay(500, CancellationToken.None);
            }
        }
    }

    private async Task CleanupLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(5000, ct); }
            catch (TaskCanceledException) { break; }

            var now = DateTime.UtcNow;
            List<DeviceInfo> removed = [];

            lock (_lock)
            {
                var stale = _discoveredDevices
                    .Where(kvp => (now - kvp.Value.LastSeen).TotalMilliseconds > DeviceTimeoutMs)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var key in stale)
                {
                    removed.Add(_discoveredDevices[key]);
                    _discoveredDevices.Remove(key);
                }
            }

            foreach (var device in removed)
            {
                DeviceLost?.Invoke(device);
            }

            if (removed.Count > 0)
            {
                DevicesChanged?.Invoke(GetDevices());
            }
        }
    }

    /// <summary>
    /// Gets all local IPv4 addresses (non-loopback).
    /// </summary>
    public static List<string> GetLocalIpAddresses()
    {
        var addresses = new List<string>();
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                {
                    addresses.Add(ip.ToString());
                }
            }
        }
        catch
        {
            addresses.Add("127.0.0.1");
        }
        return addresses;
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
        GC.SuppressFinalize(this);
    }
}
