using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using HAWindows.Helpers;
using HAWindows.Services;
using HAWindows.ViewModels;

namespace HAWindows.Views;

public sealed partial class DashboardPage : Page
{
    private static readonly TimeSpan FrontendLoadedFallbackTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ExternalCommandTimeout = TimeSpan.FromSeconds(1);

    public DashboardViewModel ViewModel { get; }

    private bool _initialized;
    private string? _pendingPath;
    private long _nextCommandId;
    private int _consecutiveProcessFailures;
    private DateTimeOffset _lastProcessFailureUtc = DateTimeOffset.MinValue;
    private CancellationTokenSource? _loadingFallbackCts;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<bool>> _pendingCommands = new();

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
        CancelLoadingFallback();
        foreach (var kvp in _pendingCommands)
        {
            if (_pendingCommands.TryRemove(kvp.Key, out var tcs))
                tcs.TrySetCanceled();
        }

        if (DashboardWebView.CoreWebView2 is { } core)
        {
            core.NavigationStarting -= OnNavigationStarting;
            core.NavigationCompleted -= OnNavigationCompleted;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.WebMessageReceived -= OnWebMessageReceived;
            core.ClientCertificateRequested -= OnClientCertificateRequested;
            core.ServerCertificateErrorDetected -= OnServerCertificateErrorDetected;
            core.ProcessFailed -= OnWebViewProcessFailed;
        }
        DashboardWebView.Close();
        _initialized = false;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            if (App.Current.KioskState.IsKioskActive)
            {
                try
                {
                    var udf = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "HAWindows",
                        "WebView2");
                    Directory.CreateDirectory(udf);
                    var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, udf, null);
                    await DashboardWebView.EnsureCoreWebView2Async(env);
                }
                catch
                {
                    await DashboardWebView.EnsureCoreWebView2Async();
                }
            }
            else
            {
                await DashboardWebView.EnsureCoreWebView2Async();
            }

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
        settings.IsZoomControlEnabled = true;
        ApplyKioskWebViewLockdown(App.Current.KioskState.IsKioskActive);

        DashboardWebView.CoreWebView2.NavigationStarting += OnNavigationStarting;
        DashboardWebView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
        DashboardWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        DashboardWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        DashboardWebView.CoreWebView2.ClientCertificateRequested += OnClientCertificateRequested;
        DashboardWebView.CoreWebView2.ServerCertificateErrorDetected += OnServerCertificateErrorDetected;
        DashboardWebView.CoreWebView2.ProcessFailed += OnWebViewProcessFailed;

        ApplyZoomPercent(App.Current.Settings.Data.PageZoomPercent);

        await DashboardWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
            ExternalBusProtocol.BuildInjectionScript(ViewModel.GetTrustedOrigins()));
    }

    public void ApplyKioskWebViewLockdown(bool kioskActive)
    {
        if (DashboardWebView.CoreWebView2 is not { } core)
            return;

        core.Settings.AreDefaultContextMenusEnabled = !kioskActive;
        core.Settings.AreBrowserAcceleratorKeysEnabled = !kioskActive;
        core.Settings.AreDevToolsEnabled = !kioskActive;
    }

    private async void OnWebViewProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        App.Current.Logger.Error("DashboardWebView", $"WebView2 process failed: {args.ProcessFailedKind} ({args.Reason}).");
        var now = DateTimeOffset.UtcNow;
        if (now - _lastProcessFailureUtc > TimeSpan.FromMinutes(5))
        {
            _consecutiveProcessFailures = 0;
        }
        _lastProcessFailureUtc = now;
        _consecutiveProcessFailures++;

        var delay = KioskModeResolver.ComputeRecoveryBackoff(_consecutiveProcessFailures);
        if (delay is null)
        {
            App.Current.Logger.Error("DashboardWebView", "Exceeded maximum WebView2 auto-recovery attempts in 5-minute window.");
            ViewModel.OnWebViewUnavailable("WebView2 crashed repeatedly. Please restart HA Windows.");
            SyncStatusFromViewModel();
            return;
        }

        await Task.Delay(delay.Value);

        try
        {
            if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                CleanupWebView();
                _initialized = true;
                await InitializeWebViewAsync();
            }
            else
            {
                DashboardWebView.CoreWebView2?.Reload();
            }
        }
        catch (Exception ex)
        {
            App.Current.Logger.Error("DashboardWebView", "WebView2 auto-recovery failed.", ex);
        }
    }

    public void ApplyZoomPercent(int percent)
    {
        var clamped = Math.Clamp(percent, 50, 200);
        if (DashboardWebView.CoreWebView2 != null)
        {
            _ = DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                $"document.documentElement.style.zoom = '{clamped}%';");
        }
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
        if (string.IsNullOrEmpty(pendingPath) &&
            App.Current.Settings.Data.RememberLastPage &&
            !string.IsNullOrWhiteSpace(App.Current.Settings.Data.LastVisitedPath) &&
            App.Current.Settings.Data.LastVisitedPath.StartsWith('/'))
        {
            pendingPath = App.Current.Settings.Data.LastVisitedPath;
        }

        var targetUrl = !string.IsNullOrEmpty(pendingPath)
            ? $"{baseUrl.TrimEnd('/')}{(pendingPath.StartsWith('/') ? pendingPath : "/" + pendingPath)}"
            : baseUrl;

        DashboardWebView.CoreWebView2.Navigate(DashboardViewModel.BuildDashboardUrl(targetUrl));
    }

    public void NavigateToPath(string relativePath)
    {
        var normalized = relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        if (DashboardWebView.CoreWebView2 == null)
        {
            _pendingPath = normalized;
            return;
        }

        if (ViewModel.IsFrontendLoaded && ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
        {
            _ = NavigateToPathViaExternalBusAsync(normalized);
            return;
        }

        NavigateFullUrl(normalized);
    }

    private void NavigateFullUrl(string normalizedPath)
    {
        if (DashboardWebView.CoreWebView2 == null) return;
        var baseUrl = ViewModel.ResolveDashboardBaseUrl();
        if (string.IsNullOrEmpty(baseUrl)) return;

        DashboardWebView.CoreWebView2.Navigate(
            DashboardViewModel.BuildDashboardUrl($"{baseUrl.TrimEnd('/')}{normalizedPath}"));
    }

    private async Task NavigateToPathViaExternalBusAsync(string normalizedPath)
    {
        var cmdId = Interlocked.Increment(ref _nextCommandId);
        var cmdJson = ExternalBusProtocol.SerializeNavigateCommand(cmdId, normalizedPath);
        var acked = await SendExternalCommandAndWaitAsync(cmdId, cmdJson);
        if (!acked)
        {
            NavigateFullUrl(normalizedPath);
        }
    }

    public Task<bool> SendExternalCommandAsync(string command)
    {
        var cmdId = Interlocked.Increment(ref _nextCommandId);
        var cmdJson = ExternalBusProtocol.SerializeSimpleCommand(cmdId, command);
        return SendExternalCommandAndWaitAsync(cmdId, cmdJson);
    }

    private async Task<bool> SendExternalCommandAndWaitAsync(long cmdId, string serializedCommandJson)
    {
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
            return false;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCommands[cmdId] = tcs;

        try
        {
            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                ExternalBusProtocol.BuildExternalBusDispatchScript(serializedCommandJson));

            var completed = await Task.WhenAny(tcs.Task, Task.Delay(ExternalCommandTimeout));
            return completed == tcs.Task && await tcs.Task;
        }
        catch
        {
            return false;
        }
        finally
        {
            _pendingCommands.TryRemove(cmdId, out _);
        }
    }

    public void ReloadDashboard()
    {
        DashboardWebView.CoreWebView2?.Reload();
    }

    public async Task ClearCacheAndReloadAsync()
    {
        var core = DashboardWebView.CoreWebView2;
        if (core == null) return;

        try
        {
            await core.Profile.ClearBrowsingDataAsync(
                CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"ClearBrowsingDataAsync failed: {ex.Message}");
        }

        core.Reload();
    }

    internal static string BuildDashboardUrl(string serverUrl) =>
        DashboardViewModel.BuildDashboardUrl(serverUrl);

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        CancelLoadingFallback();
        ViewModel.OnNavigationStarted();
        SyncStatusFromViewModel();
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        ViewModel.OnNavigationCompleted(args.IsSuccess, args.WebErrorStatus.ToString());
        SyncStatusFromViewModel();

        if (args.IsSuccess)
        {
            ApplyZoomPercent(App.Current.Settings.Data.PageZoomPercent);
        }

        if (args.IsSuccess &&
            App.Current.Settings.Data.RememberLastPage &&
            ViewModel.IsTrustedHaOrigin(sender.Source) &&
            Uri.TryCreate(sender.Source, UriKind.Absolute, out var visitedUri))
        {
            var path = visitedUri.AbsolutePath;
            if (!string.IsNullOrEmpty(path) &&
                !path.StartsWith("/auth", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(App.Current.Settings.Data.LastVisitedPath, path, StringComparison.Ordinal))
            {
                App.Current.Settings.Data.LastVisitedPath = path;
                _ = App.Current.Settings.SaveAsync();
            }
        }

        if (args.IsSuccess && !ViewModel.IsFrontendLoaded)
        {
            StartLoadingFallback();
        }
    }

    private void StartLoadingFallback()
    {
        CancelLoadingFallback();
        var cts = new CancellationTokenSource();
        _loadingFallbackCts = cts;
        _ = WaitForFrontendLoadedFallbackAsync(cts.Token);
    }

    private void CancelLoadingFallback()
    {
        var existing = Interlocked.Exchange(ref _loadingFallbackCts, null);
        if (existing != null)
        {
            try { existing.Cancel(); } catch { }
            existing.Dispose();
        }
    }

    private async Task WaitForFrontendLoadedFallbackAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(FrontendLoadedFallbackTimeout, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ct.IsCancellationRequested) return;

        DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.OnLoadingFallbackTimeout();
            Bindings.Update();
        });
    }

    private async Task ProvideExternalAuthAsync(bool force)
    {
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
            return;

        var token = await ViewModel.GetAccessTokenAsync(forceRefresh: force);

        // Re-check origin after async token refresh in case navigation occurred
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
            return;

        var script = ExternalBusProtocol.BuildAuthTokenCallbackScript(token, ViewModel.GetRemainingExpirySeconds());
        try
        {
            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(script);
        }
        catch { }
    }

    private async Task SyncHomeAssistantThemeAsync()
    {
        if (DashboardWebView.CoreWebView2 == null || !ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
            return;

        try
        {
            var result = await DashboardWebView.CoreWebView2.ExecuteScriptAsync(ExternalBusProtocol.DetectThemeDarkModeScript);
            if (string.Equals(result, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result, "false", StringComparison.OrdinalIgnoreCase))
            {
                var isDark = string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (App.Current.MainWindow is MainWindow mw)
                    {
                        mw.ApplyHomeAssistantTheme(isDark);
                    }
                });
            }
        }
        catch { }
    }

    private async void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (ViewModel.IsTrustedHaOrigin(args.Uri))
        {
            DashboardWebView.CoreWebView2.Navigate(args.Uri);
            return;
        }

        if (App.Current.KioskState.SuppressExternalNavigation)
        {
            App.Current.Logger.Debug("Kiosk", $"Blocked external URL navigation in kiosk mode: {args.Uri}");
            return;
        }

        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var externalUri) &&
            externalUri.Scheme is "http" or "https")
        {
            if (App.Current.Settings.Data.ConfirmExternalLinks && this.XamlRoot != null)
            {
                var dialog = new ContentDialog
                {
                    Title = "Open external link?",
                    Content = $"Open this URL in your default browser?\n\n{externalUri}",
                    PrimaryButtonText = "Open",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = this.XamlRoot,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                    return;
            }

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
            if (!ExternalBusProtocol.TryParse(message, out var parsed) || parsed == null)
                return;

            switch (parsed)
            {
                case ExternalBusGetAuthMessage getAuth:
                    await ProvideExternalAuthAsync(getAuth.Force);
                    break;

                case ExternalBusRevokeAuthMessage:
                    if (App.Current.KioskState.GateSettingsAndAdminActions)
                    {
                        App.Current.Logger.Warning("Kiosk", "Blocked external bus revoke_auth in kiosk lockdown.");
                        break;
                    }
                    if (DashboardWebView.CoreWebView2 != null && ViewModel.IsTrustedHaOrigin(DashboardWebView.CoreWebView2.Source))
                    {
                        try
                        {
                            await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                                ExternalBusProtocol.BuildRevokeAuthCallbackScript());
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

                case ExternalBusConfigGetMessage configGet:
                {
                    var responseJson = ViewModel.SerializeConfigResponse(configGet.Id);
                    await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                        ExternalBusProtocol.BuildExternalBusDispatchScript(responseJson));
                    break;
                }

                case ExternalBusConfigScreenShowMessage:
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mainWindow)
                        {
                            mainWindow.NavigateToSettings();
                        }
                    });
                    break;

                case ExternalBusFrontendLoadedMessage:
                    CancelLoadingFallback();
                    ViewModel.OnFrontendLoaded();
                    SyncStatusFromViewModel();
                    await SyncHomeAssistantThemeAsync();
                    break;

                case ExternalBusConnectionStatusMessage connStatus:
                    ViewModel.HandleConnectionStatus(connStatus.Event);
                    SyncStatusFromViewModel();
                    break;

                case ExternalBusThemeUpdateMessage:
                    await SyncHomeAssistantThemeAsync();
                    break;

                case ExternalBusReloadAndClearCacheMessage:
                    await ClearCacheAndReloadAsync();
                    break;

                case ExternalBusKioskModeSetMessage kioskSet:
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mw)
                            mw.SetFullscreen(kioskSet.Enabled);
                    });
                    break;

                case ExternalBusKioskModeToggleMessage:
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mw)
                            mw.ToggleFullscreen();
                    });
                    break;

                case ExternalBusAssistShowMessage assistShow:
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (App.Current.MainWindow is MainWindow mw)
                            mw.OpenAssist(assistShow.PipelineId, assistShow.StartListening);
                    });
                    break;

                case ExternalBusEntityAddToGetActionsMessage getActions:
                {
                    var actionsJson = ExternalBusProtocol.SerializeEntityAddToGetActionsResponse(getActions.Id);
                    await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                        ExternalBusProtocol.BuildExternalBusDispatchScript(actionsJson));
                    break;
                }

                case ExternalBusEntityAddToMessage addTo:
                {
                    await App.Current.QuickControls.AddFromFrontendAsync(addTo.EntityId, addTo.AppPayload);
                    if (addTo.Id > 0)
                    {
                        var ackJson = ExternalBusProtocol.SerializeSimpleResultResponse(addTo.Id, success: true);
                        await DashboardWebView.CoreWebView2.ExecuteScriptAsync(
                            ExternalBusProtocol.BuildExternalBusDispatchScript(ackJson));
                    }
                    break;
                }

                case ExternalBusCommandResultMessage cmdResult:
                    if (_pendingCommands.TryRemove(cmdResult.Id, out var tcs))
                    {
                        tcs.TrySetResult(cmdResult.Success);
                    }
                    break;
            }
        }
        catch { }
    }

    private void OnClientCertificateRequested(CoreWebView2 sender, CoreWebView2ClientCertificateRequestedEventArgs args)
    {
        var desiredThumb = ClientCertificateService.NormalizeThumbprint(
            App.Current.Settings.Data.ClientCertificateThumbprint);
        if (string.IsNullOrEmpty(desiredThumb))
            return;

        foreach (var cert in args.MutuallyTrustedCertificates)
        {
            var raw = cert.ToPemEncoding();
            using var x509 = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(raw);
            if (string.Equals(
                ClientCertificateService.NormalizeThumbprint(x509.Thumbprint),
                desiredThumb,
                StringComparison.OrdinalIgnoreCase))
            {
                args.SelectedCertificate = cert;
                args.Handled = true;
                App.Current.Logger.Info("TLS", $"Presented configured mTLS client certificate for {args.Host}.");
                return;
            }
        }
    }

    private void OnServerCertificateErrorDetected(CoreWebView2 sender, CoreWebView2ServerCertificateErrorDetectedEventArgs args)
    {
        // Strict OS trust policy: never bypass untrusted server certificates.
        args.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        var host = Uri.TryCreate(args.RequestUri, UriKind.Absolute, out var uri) ? uri.Host : args.RequestUri;
        App.Current.Logger.Warning("TLS", $"Server certificate error ({args.ErrorStatus}) for {host}.");

        if (ViewModel.IsTrustedHaOrigin(args.RequestUri))
        {
            var guidance = ClientCertificateService.BuildTrustedRootGuidance(host, args.ErrorStatus.ToString());
            DispatcherQueue.TryEnqueue(() =>
            {
                if (App.Current.MainWindow is MainWindow mw)
                {
                    mw.ShowBackgroundError("Untrusted TLS Certificate", guidance);
                }
            });
        }
    }

    private void SyncStatusFromViewModel()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            Bindings.Update();
        });
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        ReloadDashboard();
    }
}
