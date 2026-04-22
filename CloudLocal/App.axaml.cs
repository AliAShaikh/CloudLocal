using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using System.Linq;
using Avalonia.Markup.Xaml;
using CloudLocal.Services;
using CloudLocal.ViewModels;
using CloudLocal.Views;

namespace CloudLocal;

public partial class App : Application
{
    private MainViewModel? _mainVm;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit. 
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();

            var services = new AppServices();
            _mainVm = new MainViewModel(services);

            desktop.MainWindow = new MainWindow
            {
                DataContext = _mainVm,
            };

            // Start backend services after window is shown
            desktop.MainWindow.Opened += async (_, _) =>
            {
                await _mainVm.InitializeAsync();
            };

            desktop.ShutdownRequested += async (_, _) =>
            {
                if (_mainVm is not null)
                    await _mainVm.ShutdownAsync();
            };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            var services = new AppServices();
            _mainVm = new MainViewModel(services);
            singleViewPlatform.MainView = new MainView
            {
                DataContext = _mainVm,
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        // Get an array of plugins to remove
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();

        // remove each entry found
        foreach (var plugin in dataValidationPluginsToRemove)
        {
            BindingPlugins.DataValidators.Remove(plugin);
        }
    }
}