namespace HAWindows.ViewModels;

public interface IUiDispatcher
{
    void TryEnqueue(Action action);
}

public interface IDialogService
{
    Task ShowMessageAsync(string title, string message, string closeButtonText = "OK");
    Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText = "Cancel");
}

public enum AppStartupTaskState
{
    Unavailable,
    Disabled,
    DisabledByUser,
    DisabledByPolicy,
    Enabled,
    EnabledByPolicy,
}

public interface IStartupTaskService
{
    Task<AppStartupTaskState> GetStateAsync();
    Task<AppStartupTaskState> SetEnabledAsync(bool enabled);
}

public interface INavigationService
{
    void NavigateToSetup();
    void NavigateToAddServer();
    void NavigateToDashboard();
    void NavigateToSensors();
    void NavigateToSettings();
    void NavigateToTroubleshooting();
    Task SwitchServerAsync(string serverId);
    Task RemoveServerAsync(string serverId);
    Task DisconnectAsync();
}

public interface ITroubleshootingPlatformService
{
    void CopyToClipboard(string text);
    Task<bool> ExportTextFileAsync(string suggestedFileName, string content);
    Task<bool> OpenFolderAsync(string path);
    Task<bool> ClearWebViewCacheAsync();
    Task<bool> ForceReRegisterAndSyncAsync();
}

public sealed record NotificationDeliveryResult(bool Succeeded, string? ErrorMessage = null);

public interface IAppNotificationService
{
    NotificationDeliveryResult ShowSimpleNotification(string title, string message);
}

public interface IThemeService
{
    void ApplyTheme(string theme);
}
