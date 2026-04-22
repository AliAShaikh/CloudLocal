using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CloudLocal.Services;
using Microsoft.EntityFrameworkCore;

namespace CloudLocal.ViewModels;

public partial class StatsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    [ObservableProperty] private int _totalFiles;
    [ObservableProperty] private string _totalSizeDisplay = "0 B";
    [ObservableProperty] private int _totalTransfers;
    [ObservableProperty] private int _completedTransfers;
    [ObservableProperty] private int _failedTransfers;
    [ObservableProperty] private string _dbPath = "";

    public ObservableCollection<CategoryStatViewModel> Categories { get; } = [];

    public StatsViewModel(AppServices services)
    {
        _services = services;
        DbPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudLocal", "cloudlocal.db");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var files = await _services.Db.SharedFiles.ToListAsync();
        TotalFiles = files.Count;
        TotalSizeDisplay = FormatSize(files.Sum(f => f.SizeBytes));

        Categories.Clear();
        var groups = files.GroupBy(f => f.Category).OrderByDescending(g => g.Sum(f => f.SizeBytes));
        foreach (var g in groups)
        {
            Categories.Add(new CategoryStatViewModel
            {
                Category = g.Key,
                FileCount = g.Count(),
                SizeDisplay = FormatSize(g.Sum(f => f.SizeBytes)),
            });
        }

        var transfers = await _services.Db.TransferRecords.ToListAsync();
        TotalTransfers = transfers.Count;
        CompletedTransfers = transfers.Count(t => t.Status == Core.Models.TransferStatus.Completed);
        FailedTransfers = transfers.Count(t => t.Status == Core.Models.TransferStatus.Failed);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}

public partial class CategoryStatViewModel : ObservableObject
{
    [ObservableProperty] private string _category = "";
    [ObservableProperty] private int _fileCount;
    [ObservableProperty] private string _sizeDisplay = "";
}
