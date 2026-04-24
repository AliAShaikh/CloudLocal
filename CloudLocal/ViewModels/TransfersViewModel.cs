using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CloudLocal.Core.Models;
using CloudLocal.Services;
using Microsoft.EntityFrameworkCore;

namespace CloudLocal.ViewModels;

public partial class TransfersViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ObservableCollection<TransferItemViewModel> Transfers { get; } = [];

    [ObservableProperty]
    private string _statusText = "";

    public TransfersViewModel(AppServices services)
    {
        _services = services;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Transfers.Clear();
        var records = await _services.Db.TransferRecords
            .OrderByDescending(t => t.StartedAt)
            .Take(100)
            .ToListAsync();

        foreach (var r in records)
        {
            Transfers.Add(new TransferItemViewModel(r));
        }
        StatusText = $"{Transfers.Count} transfer(s)";
    }
}

public partial class TransferItemViewModel : ObservableObject
{
    public Guid Id { get; }
    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _sizeDisplay;
    [ObservableProperty] private string _direction;
    [ObservableProperty] private string _status;
    [ObservableProperty] private string _senderDevice;
    [ObservableProperty] private string _receiverDevice;
    [ObservableProperty] private string _startedAt;
    [ObservableProperty] private string _completedAt;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private double _progressPercent;

    public TransferItemViewModel(TransferRecord record)
    {
        Id = record.Id;
        _fileName = record.FileName;
        _sizeDisplay = FormatSize(record.SizeBytes);
        _direction = record.Direction == TransferDirection.Upload ? "↑ Upload" : "↓ Download";
        _status = record.Status.ToString();
        _senderDevice = record.SenderDevice;
        _receiverDevice = record.ReceiverDevice;
        _startedAt = record.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        _completedAt = record.CompletedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—";
        _errorMessage = record.ErrorMessage;
        _progressPercent = record.SizeBytes > 0
            ? (double)record.BytesTransferred / record.SizeBytes * 100
            : 0;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}
