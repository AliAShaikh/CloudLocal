using System;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CloudLocal.Core.Models;
using CloudLocal.Services;

namespace CloudLocal.ViewModels;

public partial class DevicesViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ObservableCollection<DeviceItemViewModel> Devices { get; } = [];

    [ObservableProperty]
    private DeviceItemViewModel? _selectedDevice;

    [ObservableProperty]
    private string _peerFilesJson = "";

    [ObservableProperty]
    private bool _isLoadingPeerFiles;

    public DevicesViewModel(AppServices services)
    {
        _services = services;

        // Add local device
        Devices.Add(new DeviceItemViewModel(_services.LocalDevice));

        // Subscribe to discovery events
        _services.Discovery.DeviceDiscovered += OnDeviceDiscovered;
        _services.Discovery.DeviceLost += OnDeviceLost;
    }

    private void OnDeviceDiscovered(DeviceInfo device)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            // Check if already in list
            foreach (var d in Devices)
            {
                if (d.DeviceId == device.DeviceId)
                {
                    d.UpdateFrom(device);
                    return;
                }
            }
            Devices.Add(new DeviceItemViewModel(device));
        });
    }

    private void OnDeviceLost(DeviceInfo device)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            for (int i = Devices.Count - 1; i >= 0; i--)
            {
                if (Devices[i].DeviceId == device.DeviceId)
                {
                    Devices.RemoveAt(i);
                    break;
                }
            }
        });
    }

    [RelayCommand]
    private async Task BrowsePeerFilesAsync()
    {
        if (SelectedDevice is null)
        {
            PeerFilesJson = "Please select a device first.";
            return;
        }
        IsLoadingPeerFiles = true;
        PeerFilesJson = "";
        try
        {
            var json = await _services.Client.GetPeerFilesJsonAsync(SelectedDevice.ToDeviceInfo());
            // Pretty print
            using var doc = JsonDocument.Parse(json);
            PeerFilesJson = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            PeerFilesJson = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoadingPeerFiles = false;
        }
    }
}

public partial class DeviceItemViewModel : ObservableObject
{
    [ObservableProperty] private string _deviceId;
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _ipAddress;
    [ObservableProperty] private int _port;
    [ObservableProperty] private string _deviceType;
    [ObservableProperty] private string _platform;
    [ObservableProperty] private int _sharedFileCount;
    [ObservableProperty] private bool _isLocal;
    [ObservableProperty] private string _lastSeen;

    public DeviceItemViewModel(DeviceInfo info)
    {
        _deviceId = info.DeviceId;
        _name = info.Name;
        _ipAddress = info.IpAddress;
        _port = info.Port;
        _deviceType = info.DeviceType;
        _platform = info.Platform;
        _sharedFileCount = info.SharedFileCount;
        _isLocal = info.IsLocal;
        _lastSeen = info.IsLocal ? "This device" : info.LastSeen.ToLocalTime().ToString("HH:mm:ss");
    }

    public void UpdateFrom(DeviceInfo info)
    {
        Name = info.Name;
        IpAddress = info.IpAddress;
        Port = info.Port;
        SharedFileCount = info.SharedFileCount;
        LastSeen = info.LastSeen.ToLocalTime().ToString("HH:mm:ss");
    }

    public DeviceInfo ToDeviceInfo() => new()
    {
        DeviceId = DeviceId,
        Name = Name,
        IpAddress = IpAddress,
        Port = Port,
        DeviceType = DeviceType,
        Platform = Platform,
        IsLocal = IsLocal,
    };
}
