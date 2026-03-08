using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using HAWindows.Services;

namespace HAWindows.Views;

public sealed partial class DashboardPage : Page
{
    private bool _initialized;

    public DashboardPage()
    {
        this.InitializeComponent();
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;

        await InitializeWebViewAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            await DashboardWebView.EnsureCoreWebView2Async();
            ConfigureWebView();
            await NavigateToDashboardAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebView init failed: {ex.Message}");
            LoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void ConfigureWebView()
    {
        var settings = DashboardWebView.CoreWebView2.Settings;
        settings.IsStatusBarEnabled = false;
        settings.AreDefaultContextMenusEnabled = true;
        settings.IsZoomControlEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = true;

        DashboardWebView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
        DashboardWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        DashboardWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

        _ = DashboardWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(GetInjectionScript());
    }

    private async Task NavigateToDashboardAsync()
    {
        var appSettings = App.Current.Settings;
        var serverUrl = appSettings.Data.ServerUrl;
        if (string.IsNullOrEmpty(serverUrl)) return;

        var token = await App.Current.TokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            if (App.Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.NavigateToSetup();
            }
            return;
        }

        DashboardWebView.CoreWebView2.Navigate(serverUrl);
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        LoadingOverlay.Visibility = Visibility.Collapsed;

        if (args.IsSuccess)
        {
            UpdateConnectionStatus("Connected");
            _ = InjectExternalAuthAsync();
        }
        else
        {
            UpdateConnectionStatus($"Error: {args.WebErrorStatus}");
        }
    }

    private static string EscapeJsString(string value)
    {
        return value
            .Replace("\\", "\\\\")
            .Replace("'", "\\'")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r");
    }

    private async Task InjectExternalAuthAsync()
    {
        var token = await App.Current.TokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token)) return;

        var escapedToken = EscapeJsString(token);
        var escapedUrl = EscapeJsString(App.Current.Settings.Data.ServerUrl ?? "");

        var script = $@"
            if (!window.hassConnection) {{
                localStorage.setItem('hassUrl', '{escapedUrl}');

                if (window._externalAuthResolve) {{
                    window._externalAuthResolve({{
                        access_token: '{escapedToken}',
                        expires_in: 1800
                    }});
                }}
            }}
        ";

        try
        {
            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(script);
        }
        catch { }
    }

    private async Task ProvideExternalAuthAsync()
    {
        var token = await App.Current.TokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token)) return;

        var escapedToken = EscapeJsString(token);
        var script = $@"
            if (window._externalAuthResolve) {{
                window._externalAuthResolve({{
                    access_token: '{escapedToken}',
                    expires_in: 1800
                }});
            }}
        ";

        try
        {
            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(script);
        }
        catch { }
    }

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        DashboardWebView.CoreWebView2.Navigate(args.Uri);
    }

    private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var message = args.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(message)) return;

            using var doc = System.Text.Json.JsonDocument.Parse(message);
            var type = doc.RootElement.GetProperty("type").GetString();

            switch (type)
            {
                case "externalAuth":
                    // HA frontend requesting a fresh token (initial or refresh)
                    await ProvideExternalAuthAsync();
                    break;

                case "revokeExternalAuth":
                    await App.Current.TokenService.RevokeAsync();
                    if (App.Current.MainWindow is MainWindow mw)
                    {
                        mw.DispatcherQueue.TryEnqueue(mw.NavigateToSetup);
                    }
                    break;

                case "config/get":
                    await DashboardWebView.CoreWebView2.ExecuteScriptAsync($@"
                        window.externalBus({{
                            id: {doc.RootElement.GetProperty("id")},
                            type: 'result',
                            success: true,
                            result: {{
                                hasSettingsScreen: true,
                                canWriteTag: false,
                                hasExoPlayer: false
                            }}
                        }});
                    ");
                    break;

                case "config_screen/show":
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mainWindow)
                        {
                            mainWindow.NavigateToSettings();
                        }
                    });
                    break;
            }
        }
        catch { }
    }

    private string GetInjectionScript()
    {
        return @"
            window.externalApp = {
                getExternalAuth: function(options) {
                    return new Promise(function(resolve, reject) {
                        window._externalAuthResolve = resolve;
                        window._externalAuthReject = reject;
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'externalAuth',
                            payload: options
                        }));
                    });
                },
                revokeExternalAuth: function() {
                    return new Promise(function(resolve) {
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'revokeExternalAuth'
                        }));
                        resolve();
                    });
                },
                externalBus: function(msg) {
                    window.chrome.webview.postMessage(JSON.stringify(msg));
                }
            };
        ";
    }

    private void UpdateConnectionStatus(string status)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ConnectionStatus.Text = status;
        });
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        DashboardWebView.CoreWebView2?.Reload();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (DashboardWebView.CoreWebView2?.CanGoBack == true)
            DashboardWebView.CoreWebView2.GoBack();
    }

    private void ForwardButton_Click(object sender, RoutedEventArgs e)
    {
        if (DashboardWebView.CoreWebView2?.CanGoForward == true)
            DashboardWebView.CoreWebView2.GoForward();
    }
}
