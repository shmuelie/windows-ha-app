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
        // Don't close/dispose the WebView - keep it for quick re-navigation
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

        // Inject native app connection script
        _ = DashboardWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(GetInjectionScript());
    }

    private async Task NavigateToDashboardAsync()
    {
        var appSettings = App.Current.Settings;
        var serverUrl = appSettings.Data.ServerUrl;
        if (string.IsNullOrEmpty(serverUrl)) return;

        // Get a fresh token for authentication
        var token = await App.Current.TokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            // Token refresh failed, go back to setup
            if (App.Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.NavigateToSetup();
            }
            return;
        }

        // Navigate to HA frontend with auth token
        // The HA frontend accepts auth via the externalAuth API
        var url = serverUrl;
        DashboardWebView.CoreWebView2.Navigate(url);
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        LoadingOverlay.Visibility = Visibility.Collapsed;

        if (args.IsSuccess)
        {
            UpdateConnectionStatus("Connected");
            // Inject external auth
            _ = InjectExternalAuthAsync();
        }
        else
        {
            UpdateConnectionStatus($"Error: {args.WebErrorStatus}");
        }
    }

    private async Task InjectExternalAuthAsync()
    {
        var token = await App.Current.TokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token)) return;

        // Set external auth on the HA frontend
        var script = $@"
            if (window.hassConnection) {{
                // Already connected
            }} else {{
                window.externalApp = {{
                    getExternalAuth: function(options) {{
                        return JSON.stringify({{
                            access_token: '{token}',
                            expires_in: 1800
                        }});
                    }},
                    externalBus: function(msg) {{
                        window.chrome.webview.postMessage(JSON.stringify(msg));
                    }}
                }};

                // Provide hassUrl for external auth
                localStorage.setItem('hassUrl', '{App.Current.Settings.Data.ServerUrl}');

                // Trigger auth callback if HA frontend is waiting
                if (window._externalAuthResolve) {{
                    window._externalAuthResolve({{
                        access_token: '{token}',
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

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        // Open links in the same WebView
        args.Handled = true;
        DashboardWebView.CoreWebView2.Navigate(args.Uri);
    }

    private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var message = args.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(message)) return;

            var doc = System.Text.Json.JsonDocument.Parse(message);
            var type = doc.RootElement.GetProperty("type").GetString();

            switch (type)
            {
                case "config/get":
                    // Return external auth config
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
                    // Navigate to settings
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mainWindow)
                        {
                            mainWindow.NavigateToSetup();
                        }
                    });
                    break;

                case "externalBus":
                    // Handle external bus messages from HA frontend
                    break;
            }
        }
        catch { }
    }

    private string GetInjectionScript()
    {
        return @"
            // External auth provider for Home Assistant frontend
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
