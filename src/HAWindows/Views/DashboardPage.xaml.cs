using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using HAWindows.Services;
using HAWindows.ViewModels;
using HAWindows.WebView;

namespace HAWindows.Views;

public sealed partial class DashboardPage : Page, IDashboardWebViewHost
{
    public DashboardViewModel ViewModel { get; }

    private readonly DashboardWebViewController _controller;

    public DashboardPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<DashboardViewModel>();
        _controller = new DashboardWebViewController(
            ViewModel,
            App.Current.Settings,
            App.Current.QuickControls,
            App.Current.StoragePaths,
            App.Current.Services.GetRequiredService<IUiDispatcher>(),
            App.Current.Logger,
            this);
        this.InitializeComponent();
        this.NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.RegisterDashboardPage(this);

        await _controller.InitializeIfNeededAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
    }

    public void CleanupWebView() => _controller.Cleanup();

    public void ApplyKioskWebViewLockdown(bool kioskActive) => _controller.ApplyKioskLockdown(kioskActive);

    public void ApplyZoomPercent(int percent) => _controller.ApplyZoomPercent(percent);

    public void NavigateToPath(string relativePath) => _controller.NavigateToPath(relativePath);

    public Task<bool> SendExternalCommandAsync(string command) => _controller.SendExternalCommandAsync(command);

    public void ReloadDashboard() => _controller.Reload();

    public Task ClearCacheAndReloadAsync() => _controller.ClearCacheAndReloadAsync();

    internal static string BuildDashboardUrl(string serverUrl) =>
        DashboardViewModel.BuildDashboardUrl(serverUrl);

    KioskEnvironmentState IDashboardWebViewHost.KioskState => App.Current.KioskState;

    async Task<CoreWebView2?> IDashboardWebViewHost.EnsureCoreWebView2Async(CoreWebView2Environment? environment)
    {
        if (environment != null)
            await DashboardWebView.EnsureCoreWebView2Async(environment);
        else
            await DashboardWebView.EnsureCoreWebView2Async();

        return DashboardWebView.CoreWebView2;
    }

    void IDashboardWebViewHost.CloseWebViewControl() => DashboardWebView.Close();

    void IDashboardWebViewHost.OnStatusChanged() => Bindings.Update();

    void IDashboardWebViewHost.OnApplyHomeAssistantTheme(bool isDark)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.ApplyHomeAssistantTheme(isDark);
    }

    void IDashboardWebViewHost.OnNavigateToSetup()
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.NavigateToSetup();
    }

    void IDashboardWebViewHost.OnOpenSettings()
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.NavigateToSettings();
    }

    void IDashboardWebViewHost.OnSetFullscreen(bool enabled)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.SetFullscreen(enabled);
    }

    void IDashboardWebViewHost.OnToggleFullscreen()
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.ToggleFullscreen();
    }

    void IDashboardWebViewHost.OnOpenAssist(string? pipelineId, bool startListening)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.OpenAssist(pipelineId, startListening);
    }

    Task IDashboardWebViewHost.OnDisconnectRequestedAsync() =>
        App.Current.MainWindow is MainWindow mw
            ? mw.DisconnectAsync()
            : App.Current.Session.DisconnectAsync();

    async Task<bool> IDashboardWebViewHost.OnConfirmExternalLinkAsync(Uri externalUri)
    {
        if (this.XamlRoot == null)
            return true;

        var dialog = new ContentDialog
        {
            Title = "Open external link?",
            Content = $"Open this URL in your default browser?\n\n{externalUri}",
            PrimaryButtonText = "Open",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    void IDashboardWebViewHost.OnShowUntrustedCertificateError(string title, string guidance)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.ShowBackgroundError(title, guidance);
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => ReloadDashboard();
}
