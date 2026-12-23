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
    void NavigateToDashboard();
    void NavigateToSensors();
    void NavigateToSettings();
    Task DisconnectAsync();
}

public interface IAppNotificationService
{
    void ShowSimpleNotification(string title, string message);
}

public interface IThemeService
{
    void ApplyTheme(string theme);
}
