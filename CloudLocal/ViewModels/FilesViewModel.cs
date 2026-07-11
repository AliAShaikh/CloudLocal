using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CloudLocal.Core.Models;
using CloudLocal.Services;

namespace CloudLocal.ViewModels;

public partial class FilesViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ObservableCollection<SharedFileViewModel> Files { get; } = [];

    [ObservableProperty]
    private SharedFileViewModel? _selectedFile;

    [ObservableProperty]
    private string _indexPath = "";

    [ObservableProperty]
    private string _indexStatus = "";

    [ObservableProperty]
    private bool _isIndexing;

    [ObservableProperty]
    private string _selectedCategory = "all";

    public FilesViewModel(AppServices services)
    {
        _services = services;
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Files.Clear();
        var category = SelectedCategory == "all" ? null : SelectedCategory;
        var files = await _services.Indexer.GetFilesAsync(category);
        foreach (var f in files)
        {
            Files.Add(new SharedFileViewModel(f));
        }
        IndexStatus = $"{Files.Count} file(s) indexed";

        // Update discovery shared file count
        _services.LocalDevice.SharedFileCount = Files.Count;
    }

    [RelayCommand]
    private async Task IndexDirectoryAsync()
    {
        if (string.IsNullOrWhiteSpace(IndexPath)) return;
        if (!Directory.Exists(IndexPath))
        {
            IndexStatus = "Directory not found";
            return;
        }

        IsIndexing = true;
        IndexStatus = "Indexing…";
        try
        {
            var progress = new Progress<(int current, int total, string fileName)>(p =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    IndexStatus = $"Indexing {p.current}/{p.total}: {p.fileName}";
                });
            });

            var results = await Task.Run(() => _services.Indexer.IndexDirectoryAsync(IndexPath, progress));
            IndexStatus = $"Indexed {results.Count} file(s)";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IndexStatus = $"Error: {ex.Message}";
        }
        finally
        {
            IsIndexing = false;
        }
    }

    [RelayCommand]
    private async Task IndexFileAsync()
    {
        if (string.IsNullOrWhiteSpace(IndexPath)) return;
        if (!File.Exists(IndexPath))
        {
            IndexStatus = "File not found";
            return;
        }

        IsIndexing = true;
        try
        {
            var result = await Task.Run(() => _services.Indexer.IndexFileAsync(IndexPath));
            IndexStatus = result is not null ? $"Indexed: {result.FileName}" : "Already indexed";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IndexStatus = $"Error: {ex.Message}";
        }
        finally
        {
            IsIndexing = false;
        }
    }

    public async Task IndexPathsAsync(System.Collections.Generic.IEnumerable<string> paths)
    {
        IsIndexing = true;
        IndexStatus = "Indexing dropped items…";
        int totalIndexed = 0;

        try
        {
            var progress = new Progress<(int current, int total, string fileName)>(p =>
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    IndexStatus = $"Indexing {p.current}/{p.total}: {p.fileName}";
                });
            });

            foreach (var path in paths)
            {
                if (File.Exists(path))
                {
                    var result = await Task.Run(() => _services.Indexer.IndexFileAsync(path));
                    if (result != null) totalIndexed++;
                }
                else if (Directory.Exists(path))
                {
                    var results = await Task.Run(() => _services.Indexer.IndexDirectoryAsync(path, progress));
                    totalIndexed += results.Count;
                }
            }

            IndexStatus = $"Indexed {totalIndexed} new file(s)";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IndexStatus = $"Error: {ex.Message}";
        }
        finally
        {
            IsIndexing = false;
        }
    }

    [RelayCommand]
    private async Task RemoveFileAsync()
    {
        if (SelectedFile is null) return;
        var removed = await _services.Indexer.RemoveFromIndexAsync(SelectedFile.Id);
        if (removed)
        {
            Files.Remove(SelectedFile);
            IndexStatus = $"{Files.Count} file(s) indexed";
        }
    }

    [RelayCommand]
    private async Task FilterByCategoryAsync(string category)
    {
        SelectedCategory = category;
        await RefreshAsync();
    }
}

public partial class SharedFileViewModel : ObservableObject
{
    public Guid Id { get; }
    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _filePath;
    [ObservableProperty] private string _sizeDisplay;
    [ObservableProperty] private string _mimeType;
    [ObservableProperty] private string _category;
    [ObservableProperty] private string _sha256Hash;
    [ObservableProperty] private string _indexedAt;
    [ObservableProperty] private bool _isAvailable;

    public SharedFileViewModel(SharedFile file)
    {
        Id = file.Id;
        _fileName = file.FileName;
        _filePath = file.FilePath;
        _sizeDisplay = FormatSize(file.SizeBytes);
        _mimeType = file.MimeType;
        _category = file.Category;
        _sha256Hash = file.Sha256Hash;
        _indexedAt = file.IndexedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        _isAvailable = file.IsAvailable;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}
