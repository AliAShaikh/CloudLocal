using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CloudLocal.Services;

namespace CloudLocal.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly AppServices _services;

    [ObservableProperty]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    private int _selectedNavIndex;

    [ObservableProperty]
    private string _statusText = "Starting…";

    [ObservableProperty]
    private string _deviceName = Environment.MachineName;

    [ObservableProperty]
    private string _deviceIp = "…";

    public DevicesViewModel DevicesVm { get; }
    public FilesViewModel FilesVm { get; }
    public TransfersViewModel TransfersVm { get; }
    public StatsViewModel StatsVm { get; }

    public MainViewModel() : this(new AppServices()) { }

    public MainViewModel(AppServices services)
    {
        _services = services;
        DeviceIp = _services.LocalDevice.IpAddress;

        DevicesVm = new DevicesViewModel(_services);
        FilesVm = new FilesViewModel(_services);
        TransfersVm = new TransfersViewModel(_services);
        StatsVm = new StatsViewModel(_services);

        _currentPage = DevicesVm;
    }

    partial void OnSelectedNavIndexChanged(int value)
    {
        CurrentPage = value switch
        {
            0 => DevicesVm,
            1 => FilesVm,
            2 => TransfersVm,
            3 => StatsVm,
            _ => DevicesVm,
        };
    }

    public async Task InitializeAsync()
    {
        try
        {
            StatusText = "Starting services…";
            await _services.StartAsync();
            StatusText = $"Online — {_services.LocalDevice.IpAddress}:{_services.LocalDevice.Port}";
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
        }
    }

    public async Task ShutdownAsync()
    {
        await _services.StopAsync();
        _services.Dispose();
    }
}
