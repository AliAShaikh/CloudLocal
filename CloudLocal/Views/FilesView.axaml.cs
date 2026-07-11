using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CloudLocal.ViewModels;
using System.Linq;

namespace CloudLocal.Views;

public partial class FilesView : UserControl
{
    public FilesView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DropEvent, OnDrop);

        var browseFileBtn = this.FindControl<Button>("BrowseFileButton");
        if (browseFileBtn != null)
            browseFileBtn.Click += OnBrowseFileClick;

        var browseFolderBtn = this.FindControl<Button>("BrowseFolderButton");
        if (browseFolderBtn != null)
            browseFolderBtn.Click += OnBrowseFolderClick;
    }

    private async void OnBrowseFileClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select File to Index",
            AllowMultiple = false
        });

        if (files.Count >= 1 && DataContext is FilesViewModel vm)
        {
            vm.IndexPath = files[0].Path.LocalPath;
        }
    }

    private async void OnBrowseFolderClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Directory to Index",
            AllowMultiple = false
        });

        if (folders.Count >= 1 && DataContext is FilesViewModel vm)
        {
            vm.IndexPath = folders[0].Path.LocalPath;
        }
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (e.Data.Contains(DataFormats.Files))
        {
            var files = e.Data.GetFiles()?.Select(f => f.Path.LocalPath).ToList();
            if (files != null && files.Any() && DataContext is FilesViewModel vm)
            {
                if (files.Count == 1)
                {
                    vm.IndexPath = files[0];
                }
                _ = vm.IndexPathsAsync(files);
            }
        }
    }
}
