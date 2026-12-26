using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;

namespace HAWindows.Platform;

internal sealed class MsixAppInfoProvider : IAppInfoProvider
{
    public string AppName => "HA Windows";
    public string Version { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        try
        {
            var v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        catch
        {
            return AssemblyAppInfoProvider.ResolveAssemblyVersion(typeof(App).Assembly);
        }
    }
}

internal sealed class WinUiDispatcher : IUiDispatcher
{
    public void TryEnqueue(Action action)
    {
        var queue = App.Current.SettingsWindow?.DispatcherQueue ?? App.Current.MainWindow?.DispatcherQueue;
        if (queue is not null)
        {
            queue.TryEnqueue(() => action());
        }
        else
        {
            action();
        }
    }
}

internal sealed class WinUiDialogService : IDialogService
{
    private static Microsoft.UI.Xaml.XamlRoot? ResolveXamlRoot() =>
        App.Current.SettingsWindow?.Content?.XamlRoot ?? App.Current.MainWindow?.Content?.XamlRoot;

    public async Task ShowMessageAsync(string title, string message, string closeButtonText = "OK")
    {
        var xamlRoot = ResolveXamlRoot();
        if (xamlRoot is null) return;

        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = closeButtonText,
            XamlRoot = xamlRoot,
        };
        await dialog.ShowAsync();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText = "Cancel")
    {
        var xamlRoot = ResolveXamlRoot();
        if (xamlRoot is null) return false;

        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = closeButtonText,
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}

internal sealed class MsixStartupTaskService : IStartupTaskService
{
    private const string StartupTaskId = "HAWindowsStartup";

    public async Task<AppStartupTaskState> GetStateAsync()
    {
        try
        {
            var task = await StartupTask.GetAsync(StartupTaskId);
            return MapState(task.State);
        }
        catch
        {
            return AppStartupTaskState.Unavailable;
        }
    }

    public async Task<AppStartupTaskState> SetEnabledAsync(bool enabled)
    {
        var task = await StartupTask.GetAsync(StartupTaskId);
        if (enabled)
        {
            var state = await task.RequestEnableAsync();
            return MapState(state);
        }

        task.Disable();
        return MapState(task.State);
    }

    private static AppStartupTaskState MapState(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => AppStartupTaskState.Enabled,
        StartupTaskState.EnabledByPolicy => AppStartupTaskState.EnabledByPolicy,
        StartupTaskState.Disabled => AppStartupTaskState.Disabled,
        StartupTaskState.DisabledByUser => AppStartupTaskState.DisabledByUser,
        StartupTaskState.DisabledByPolicy => AppStartupTaskState.DisabledByPolicy,
        _ => AppStartupTaskState.Unavailable,
    };
}

internal sealed class MainWindowNavigationService : INavigationService
{
    public void NavigateToSetup() => App.Current.MainWindow?.NavigateToSetup();
    public void NavigateToDashboard() => App.Current.MainWindow?.NavigateToDashboard();
    public void NavigateToSensors() => App.Current.MainWindow?.NavigateToSensors();
    public void NavigateToSettings() => App.Current.MainWindow?.NavigateToSettings();

    public Task DisconnectAsync() =>
        App.Current.MainWindow is { } window ? window.DisconnectAsync() : Task.CompletedTask;
}

internal sealed class WinUiThemeService : IThemeService
{
    public void ApplyTheme(string theme) => App.Current.MainWindow?.ApplyRequestedTheme(theme);
}
