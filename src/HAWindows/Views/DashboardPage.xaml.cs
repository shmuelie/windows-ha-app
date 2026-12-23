using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using HAWindows.ViewModels;

namespace HAWindows.Views;

public sealed partial class DashboardPage : Page
{
    public DashboardViewModel ViewModel { get; }

    private bool _initialized;
    private string? _pendingPath;

    public DashboardPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<DashboardViewModel>();
        this.InitializeComponent();
        this.NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (App.Current.MainWindow is MainWindow mw)
            mw.RegisterDashboardPage(this);

        if (_initialized) return;
        _initialized = true;

        await InitializeWebViewAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
    }

    public void CleanupWebView()
    {
        if (DashboardWebView.CoreWebView2 is { } core)
        {
            core.NavigationCompleted -= OnNavigationCompleted;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.WebMessageReceived -= OnWebMessageReceived;
        }
        DashboardWebView.Close();
        _initialized = false;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            await DashboardWebView.EnsureCoreWebView2Async();
            if (DashboardWebView.CoreWebView2 == null)
            {
                ViewModel.OnWebViewUnavailable("WebView2 Runtime unavailable");
                SyncStatusFromViewModel();
                return;
            }

            await ConfigureWebViewAsync();
            await NavigateToDashboardAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebView init failed: {ex.Message}");
            ViewModel.OnWebViewUnavailable($"WebView2 error: {ex.Message}");
            SyncStatusFromViewModel();
        }
    }

    private async Task ConfigureWebViewAsync()
    {
        var settings = DashboardWebView.CoreWebView2.Settings;
        settings.IsStatusBarEnabled = false;
        settings.AreDefaultContextMenusEnabled = true;
        settings.IsZoomControlEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = true;

        DashboardWebView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
        DashboardWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        DashboardWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

        await DashboardWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(GetInjectionScript());
    }

    private async Task NavigateToDashboardAsync()
    {
        var baseUrl = ViewModel.ResolveDashboardBaseUrl();
        if (string.IsNullOrEmpty(baseUrl)) return;

        var token = await ViewModel.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            if (App.Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.NavigateToSetup();
            }
            return;
        }

        var pendingPath = Interlocked.Exchange(ref _pendingPath, null);
        var targetUrl = !string.IsNullOrEmpty(pendingPath)
            ? $"{baseUrl.TrimEnd('/')}{(pendingPath.StartsWith('/') ? pendingPath : "/" + pendingPath)}"
            : baseUrl;

        DashboardWebView.CoreWebView2.Navigate(DashboardViewModel.BuildDashboardUrl(targetUrl));
    }

    public void NavigateToPath(string relativePath)
    {
        if (DashboardWebView.CoreWebView2 == null)
        {
            _pendingPath = relativePath;
            return;
        }
        var baseUrl = ViewModel.ResolveDashboardBaseUrl();
        if (string.IsNullOrEmpty(baseUrl)) return;

        var normalized = relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        DashboardWebView.CoreWebView2.Navigate(DashboardViewModel.BuildDashboardUrl($"{baseUrl.TrimEnd('/')}{normalized}"));
    }

    internal static string BuildDashboardUrl(string serverUrl) =>
        DashboardViewModel.BuildDashboardUrl(serverUrl);

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        ViewModel.OnNavigationCompleted(args.IsSuccess, args.WebErrorStatus.ToString());
        SyncStatusFromViewModel();
    }

    private async Task ProvideExternalAuthAsync(string callback, bool force)
    {
        if (!DashboardViewModel.IsValidJsIdentifier(callback)) return;
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source)) return;

        var token = await ViewModel.GetAccessTokenAsync(forceRefresh: force);

        // Re-check origin after async token refresh in case navigation occurred
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source)) return;

        string script;
        var callbackJson = JsonSerializer.Serialize(callback, AppJsonContext.Default.String);
        if (string.IsNullOrEmpty(token))
        {
            script = $"if (typeof window[{callbackJson}] === 'function') window[{callbackJson}](false);";
        }
        else
        {
            var payload = new ExternalAuthTokenPayload
            {
                AccessToken = token,
                ExpiresIn = ViewModel.GetRemainingExpirySeconds(),
            };
            var payloadJson = JsonSerializer.Serialize(payload, AppJsonContext.Default.ExternalAuthTokenPayload);
            script = $"if (typeof window[{callbackJson}] === 'function') window[{callbackJson}](true, {payloadJson});";
        }

        try
        {
            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(script);
        }
        catch { }
    }

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.IsTrustedHaOrigin(args.Uri))
        {
            DashboardWebView.CoreWebView2.Navigate(args.Uri);
            return;
        }

        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var externalUri) &&
            externalUri.Scheme is "http" or "https")
        {
            _ = Windows.System.Launcher.LaunchUriAsync(externalUri);
        }
    }

    private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            if (!ViewModel.IsTrustedHaOrigin(sender.Source))
                return;

            var message = args.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(message)) return;

            using var doc = JsonDocument.Parse(message);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            if (!doc.RootElement.TryGetProperty("type", out var typeProp)) return;
            var type = typeProp.GetString();

            switch (type)
            {
                case "getExternalAuth":
                case "externalAuth":
                {
                    var callback = doc.RootElement.TryGetProperty("callback", out var cbProp) && cbProp.ValueKind == JsonValueKind.String
                        ? cbProp.GetString() ?? "externalAuthSetToken"
                        : "externalAuthSetToken";
                    var force = doc.RootElement.TryGetProperty("force", out var forceProp) && forceProp.ValueKind == JsonValueKind.True;
                    await ProvideExternalAuthAsync(callback, force);
                    break;
                }

                case "revokeExternalAuth":
                {
                    var callback = doc.RootElement.TryGetProperty("callback", out var cbProp) && cbProp.ValueKind == JsonValueKind.String
                        ? cbProp.GetString()
                        : null;

                    if (!string.IsNullOrEmpty(callback) && DashboardViewModel.IsValidJsIdentifier(callback) &&
                        DashboardWebView.CoreWebView2 != null && ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
                    {
                        try
                        {
                            var cbJson = JsonSerializer.Serialize(callback, AppJsonContext.Default.String);
                            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                                $"if (typeof window[{cbJson}] === 'function') window[{cbJson}](true);");
                        }
                        catch { }
                    }

                    if (App.Current.MainWindow is MainWindow mw)
                    {
                        await mw.DisconnectAsync();
                    }
                    else
                    {
                        App.Current.SensorManager.Reset();
                        App.Current.Location.StopTracking();
                        App.Current.Webhook.Reset();
                        await App.Current.WebSocket.DisconnectAsync();
                        await App.Current.TokenService.RevokeAsync();
                    }
                    break;
                }

                case "config/get":
                {
                    if (!doc.RootElement.TryGetProperty("id", out var idProp) ||
                        idProp.ValueKind != JsonValueKind.Number ||
                        !idProp.TryGetInt64(out var msgId))
                    {
                        return;
                    }

                    var response = new ExternalBusConfigResponse { Id = msgId };
                    var responseJson = JsonSerializer.Serialize(response, AppJsonContext.Default.ExternalBusConfigResponse);
                    await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                        $"if (typeof window.externalBus === 'function') window.externalBus({responseJson});");
                    break;
                }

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
        var originsJson = JsonSerializer.Serialize(ViewModel.GetTrustedOrigins(), AppJsonContext.Default.StringArray);
        return $$"""
            (function() {
                var allowedOrigins = {{originsJson}};
                var currentOrigin = (window.location && window.location.origin || '').toLowerCase();
                var isAllowed = allowedOrigins.some(function(o) { return o.toLowerCase() === currentOrigin; });
                if (!isAllowed) return;

                function parseOptions(options) {
                    if (!options) return {};
                    if (typeof options === 'string') {
                        try { return JSON.parse(options); } catch (e) { return {}; }
                    }
                    return options;
                }

                window.externalApp = {
                    getExternalAuth: function(options) {
                        var parsed = parseOptions(options);
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'getExternalAuth',
                            callback: parsed.callback || 'externalAuthSetToken',
                            force: !!parsed.force
                        }));
                    },
                    revokeExternalAuth: function(options) {
                        var parsed = parseOptions(options);
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'revokeExternalAuth',
                            callback: parsed.callback || 'externalAuthRevokeToken'
                        }));
                    },
                    externalBus: function(msg) {
                        window.chrome.webview.postMessage(typeof msg === 'string' ? msg : JSON.stringify(msg));
                    }
                };
            })();
            """;
    }

    private void SyncStatusFromViewModel()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            LoadingOverlay.Visibility = ViewModel.IsLoading ? Visibility.Visible : Visibility.Collapsed;
            ConnectionStatus.Text = ViewModel.ConnectionStatus;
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
