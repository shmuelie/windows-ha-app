using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using HAWindows.Helpers;
using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace HAWindows.WebView;

/// <summary>
/// Reusable CoreWebView2 dashboard controller shared between WinUI 3 desktop and UWP heads.
/// Owns External Bus injection and dispatch, SPA navigation with fallback, certificate policy,
/// kiosk lockdown settings, zoom synchronization, and ProcessFailed backoff recovery.
/// </summary>
public sealed partial class DashboardWebViewController : IDisposable
{
    private static readonly TimeSpan FrontendLoadedFallbackTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ExternalCommandTimeout = TimeSpan.FromSeconds(1);

    private readonly DashboardViewModel _viewModel;
    private readonly SettingsService _settings;
    private readonly QuickControlsService _quickControls;
    private readonly IAppStoragePaths _storagePaths;
    private readonly IUiDispatcher _dispatcher;
    private readonly AppLogger _logger;
    private readonly IDashboardWebViewHost _host;
    private readonly WebViewProcessRecoveryTracker _recoveryTracker = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<bool>> _pendingCommands = new();

    private CoreWebView2? _core;
    private bool _initialized;
    private string? _pendingPath;
    private long _nextCommandId;
    private CancellationTokenSource? _loadingFallbackCts;

    public DashboardWebViewController(
        DashboardViewModel viewModel,
        SettingsService settings,
        QuickControlsService quickControls,
        IAppStoragePaths storagePaths,
        IUiDispatcher dispatcher,
        AppLogger logger,
        IDashboardWebViewHost host)
    {
        _viewModel = viewModel;
        _settings = settings;
        _quickControls = quickControls;
        _storagePaths = storagePaths;
        _dispatcher = dispatcher;
        _logger = logger;
        _host = host;
    }

    public async Task InitializeIfNeededAsync()
    {
        if (_initialized)
            return;
        _initialized = true;
        await InitializeCoreAsync();
    }

    private async Task InitializeCoreAsync()
    {
        try
        {
            CoreWebView2? core;
            if (_host.KioskState.IsKioskActive)
            {
                try
                {
                    var udf = _storagePaths.WebViewUserDataDirectory;
                    Directory.CreateDirectory(udf);
                    var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, udf, null);
                    core = await _host.EnsureCoreWebView2Async(env);
                }
                catch
                {
                    core = await _host.EnsureCoreWebView2Async(null);
                }
            }
            else
            {
                core = await _host.EnsureCoreWebView2Async(null);
            }

            if (core == null)
            {
                _viewModel.OnWebViewUnavailable("WebView2 Runtime unavailable");
                NotifyStatusChanged();
                return;
            }

            _core = core;
            await ConfigureCoreAsync(core);
            await NavigateToDashboardAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebView init failed: {ex.Message}");
            _viewModel.OnWebViewUnavailable($"WebView2 error: {ex.Message}");
            NotifyStatusChanged();
        }
    }

    private async Task ConfigureCoreAsync(CoreWebView2 core)
    {
        var settings = core.Settings;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = true;
        ApplyKioskLockdown(_host.KioskState.IsKioskActive);

        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.ClientCertificateRequested += OnClientCertificateRequested;
        core.ServerCertificateErrorDetected += OnServerCertificateErrorDetected;
        core.ProcessFailed += OnWebViewProcessFailed;

        ApplyZoomPercent(_settings.Data.PageZoomPercent);

        await core.AddScriptToExecuteOnDocumentCreatedAsync(
            ExternalBusProtocol.BuildInjectionScript(_viewModel.GetTrustedOrigins()));
    }

    public void Cleanup()
    {
        CancelLoadingFallback();
        foreach (var kvp in _pendingCommands)
        {
            if (_pendingCommands.TryRemove(kvp.Key, out var tcs))
                tcs.TrySetCanceled();
        }

        var core = _core;
        _core = null;
        if (core != null)
        {
            core.NavigationStarting -= OnNavigationStarting;
            core.NavigationCompleted -= OnNavigationCompleted;
            core.NewWindowRequested -= OnNewWindowRequested;
            core.WebMessageReceived -= OnWebMessageReceived;
            core.ClientCertificateRequested -= OnClientCertificateRequested;
            core.ServerCertificateErrorDetected -= OnServerCertificateErrorDetected;
            core.ProcessFailed -= OnWebViewProcessFailed;
        }

        _host.CloseWebViewControl();
        _initialized = false;
    }

    public void Dispose() => Cleanup();

    public void ApplyKioskLockdown(bool kioskActive)
    {
        if (_core is not { } core)
            return;

        core.Settings.AreDefaultContextMenusEnabled = !kioskActive;
        core.Settings.AreBrowserAcceleratorKeysEnabled = !kioskActive;
        core.Settings.AreDevToolsEnabled = !kioskActive;
    }

    public void ApplyZoomPercent(int percent)
    {
        var clamped = Math.Clamp(percent, 50, 200);
        if (_core != null)
        {
            _ = _core.ExecuteScriptAsync($"document.documentElement.style.zoom = '{clamped}%';");
        }
    }

    public void Reload() => _core?.Reload();

    public async Task ClearCacheAndReloadAsync()
    {
        var core = _core;
        if (core == null)
            return;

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

    public void NavigateToPath(string relativePath)
    {
        var normalized = relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        if (_core == null)
        {
            _pendingPath = normalized;
            return;
        }

        if (_viewModel.IsFrontendLoaded && _viewModel.IsTrustedHaOrigin(_core.Source))
        {
            _ = NavigateToPathViaExternalBusAsync(normalized);
            return;
        }

        NavigateFullUrl(normalized);
    }

    public Task<bool> SendExternalCommandAsync(string command)
    {
        var cmdId = Interlocked.Increment(ref _nextCommandId);
        var cmdJson = ExternalBusProtocol.SerializeSimpleCommand(cmdId, command);
        return SendExternalCommandAndWaitAsync(cmdId, cmdJson);
    }

    private async Task NavigateToDashboardAsync()
    {
        var baseUrl = _viewModel.ResolveDashboardBaseUrl();
        if (string.IsNullOrEmpty(baseUrl) || _core == null)
            return;

        var token = await _viewModel.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            _dispatcher.TryEnqueue(_host.OnNavigateToSetup);
            return;
        }

        var pendingPath = Interlocked.Exchange(ref _pendingPath, null);
        if (string.IsNullOrEmpty(pendingPath) &&
            _settings.Data.RememberLastPage &&
            !string.IsNullOrWhiteSpace(_settings.Data.LastVisitedPath) &&
            _settings.Data.LastVisitedPath.StartsWith('/'))
        {
            pendingPath = _settings.Data.LastVisitedPath;
        }

        var targetUrl = !string.IsNullOrEmpty(pendingPath)
            ? $"{baseUrl.TrimEnd('/')}{(pendingPath.StartsWith('/') ? pendingPath : "/" + pendingPath)}"
            : baseUrl;

        _core.Navigate(DashboardViewModel.BuildDashboardUrl(targetUrl));
    }

    private void NavigateFullUrl(string normalizedPath)
    {
        if (_core == null)
            return;
        var baseUrl = _viewModel.ResolveDashboardBaseUrl();
        if (string.IsNullOrEmpty(baseUrl))
            return;

        _core.Navigate(DashboardViewModel.BuildDashboardUrl($"{baseUrl.TrimEnd('/')}{normalizedPath}"));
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

    private async Task<bool> SendExternalCommandAndWaitAsync(long cmdId, string serializedCommandJson)
    {
        if (_core == null || !_viewModel.IsTrustedHaOrigin(_core.Source))
            return false;

        return await SendExternalCommandCoreAsync(
            cmdId,
            serializedCommandJson,
            async script => await _core.ExecuteScriptAsync(script),
            ExternalCommandTimeout);
    }

    internal async Task<bool> SendExternalCommandCoreAsync(
        long cmdId,
        string serializedCommandJson,
        Func<string, Task> executeScriptAsync,
        TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingCommands[cmdId] = tcs;

        try
        {
            await executeScriptAsync(ExternalBusProtocol.BuildExternalBusDispatchScript(serializedCommandJson));
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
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

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        CancelLoadingFallback();
        _viewModel.OnNavigationStarted();
        NotifyStatusChanged();
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        _viewModel.OnNavigationCompleted(args.IsSuccess, args.WebErrorStatus.ToString());
        NotifyStatusChanged();

        if (args.IsSuccess)
        {
            ApplyZoomPercent(_settings.Data.PageZoomPercent);
        }

        if (args.IsSuccess &&
            _settings.Data.RememberLastPage &&
            _viewModel.IsTrustedHaOrigin(sender.Source) &&
            Uri.TryCreate(sender.Source, UriKind.Absolute, out var visitedUri))
        {
            var path = visitedUri.AbsolutePath;
            if (!string.IsNullOrEmpty(path) &&
                !path.StartsWith("/auth", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(_settings.Data.LastVisitedPath, path, StringComparison.Ordinal))
            {
                _settings.Data.LastVisitedPath = path;
                _ = _settings.SaveAsync();
            }
        }

        if (args.IsSuccess && !_viewModel.IsFrontendLoaded)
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

        if (ct.IsCancellationRequested)
            return;

        _dispatcher.TryEnqueue(() =>
        {
            _viewModel.OnLoadingFallbackTimeout();
            _host.OnStatusChanged();
        });
    }

    private async void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (_viewModel.IsTrustedHaOrigin(args.Uri))
        {
            _core?.Navigate(args.Uri);
            return;
        }

        if (_host.KioskState.SuppressExternalNavigation)
        {
            _logger.Debug("Kiosk", $"Blocked external URL navigation in kiosk mode: {args.Uri}");
            return;
        }

        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var externalUri) &&
            externalUri.Scheme is "http" or "https")
        {
            if (_settings.Data.ConfirmExternalLinks)
            {
                if (!await _host.OnConfirmExternalLinkAsync(externalUri))
                    return;
            }

            _ = Windows.System.Launcher.LaunchUriAsync(externalUri);
        }
    }

    private async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var rawMessage = args.TryGetWebMessageAsString();
            await HandleWebMessageCoreAsync(
                sender.Source,
                rawMessage,
                () => _core?.Source,
                async script => _core != null ? await _core.ExecuteScriptAsync(script) : null,
                ClearCacheAndReloadAsync);
        }
        catch { }
    }

    internal async Task HandleWebMessageCoreAsync(
        string? sourceUri,
        string? rawMessage,
        Func<string?> getCurrentSourceUri,
        Func<string, Task<string?>> executeScriptAsync,
        Func<Task> clearCacheAndReloadAsync)
    {
        if (!_viewModel.IsTrustedHaOrigin(sourceUri))
            return;

        if (!ExternalBusProtocol.TryParse(rawMessage, out var parsed) || parsed == null)
            return;

        switch (parsed)
        {
            case ExternalBusGetAuthMessage getAuth:
            {
                var token = await _viewModel.GetAccessTokenAsync(forceRefresh: getAuth.Force);
                if (!_viewModel.IsTrustedHaOrigin(getCurrentSourceUri()))
                    return;

                var script = ExternalBusProtocol.BuildAuthTokenCallbackScript(token, _viewModel.GetRemainingExpirySeconds());
                try { await executeScriptAsync(script); } catch { }
                break;
            }

            case ExternalBusRevokeAuthMessage:
                if (_host.KioskState.GateSettingsAndAdminActions)
                {
                    _logger.Warning("Kiosk", "Blocked external bus revoke_auth in kiosk lockdown.");
                    break;
                }

                if (_viewModel.IsTrustedHaOrigin(getCurrentSourceUri()))
                {
                    try { await executeScriptAsync(ExternalBusProtocol.BuildRevokeAuthCallbackScript()); } catch { }
                }

                await _host.OnDisconnectRequestedAsync();
                break;

            case ExternalBusConfigGetMessage configGet:
            {
                var responseJson = _viewModel.SerializeConfigResponse(configGet.Id);
                await executeScriptAsync(ExternalBusProtocol.BuildExternalBusDispatchScript(responseJson));
                break;
            }

            case ExternalBusConfigScreenShowMessage:
                _dispatcher.TryEnqueue(_host.OnOpenSettings);
                break;

            case ExternalBusFrontendLoadedMessage:
                CancelLoadingFallback();
                _viewModel.OnFrontendLoaded();
                NotifyStatusChanged();
                await SyncHomeAssistantThemeCoreAsync(getCurrentSourceUri, executeScriptAsync);
                break;

            case ExternalBusConnectionStatusMessage connStatus:
                _viewModel.HandleConnectionStatus(connStatus.Event);
                NotifyStatusChanged();
                break;

            case ExternalBusThemeUpdateMessage:
                await SyncHomeAssistantThemeCoreAsync(getCurrentSourceUri, executeScriptAsync);
                break;

            case ExternalBusReloadAndClearCacheMessage:
                await clearCacheAndReloadAsync();
                break;

            case ExternalBusKioskModeSetMessage kioskSet:
                _dispatcher.TryEnqueue(() => _host.OnSetFullscreen(kioskSet.Enabled));
                break;

            case ExternalBusKioskModeToggleMessage:
                _dispatcher.TryEnqueue(_host.OnToggleFullscreen);
                break;

            case ExternalBusAssistShowMessage assistShow:
                _dispatcher.TryEnqueue(() => _host.OnOpenAssist(assistShow.PipelineId, assistShow.StartListening));
                break;

            case ExternalBusEntityAddToGetActionsMessage getActions:
            {
                var actionsJson = ExternalBusProtocol.SerializeEntityAddToGetActionsResponse(getActions.Id);
                await executeScriptAsync(ExternalBusProtocol.BuildExternalBusDispatchScript(actionsJson));
                break;
            }

            case ExternalBusEntityAddToMessage addTo:
            {
                await _quickControls.AddFromFrontendAsync(addTo.EntityId, addTo.AppPayload);
                if (addTo.Id > 0)
                {
                    var ackJson = ExternalBusProtocol.SerializeSimpleResultResponse(addTo.Id, success: true);
                    await executeScriptAsync(ExternalBusProtocol.BuildExternalBusDispatchScript(ackJson));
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

    private async Task SyncHomeAssistantThemeCoreAsync(
        Func<string?> getCurrentSourceUri,
        Func<string, Task<string?>> executeScriptAsync)
    {
        if (!_viewModel.IsTrustedHaOrigin(getCurrentSourceUri()))
            return;

        try
        {
            var result = await executeScriptAsync(ExternalBusProtocol.DetectThemeDarkModeScript);
            if (string.Equals(result, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(result, "false", StringComparison.OrdinalIgnoreCase))
            {
                var isDark = string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
                _dispatcher.TryEnqueue(() => _host.OnApplyHomeAssistantTheme(isDark));
            }
        }
        catch { }
    }

    private void OnClientCertificateRequested(CoreWebView2 sender, CoreWebView2ClientCertificateRequestedEventArgs args)
    {
        var desiredThumb = ClientCertificateService.NormalizeThumbprint(
            _settings.Data.ClientCertificateThumbprint);
        if (string.IsNullOrEmpty(desiredThumb))
            return;

        foreach (var cert in args.MutuallyTrustedCertificates)
        {
            var raw = cert.ToPemEncoding();
            using var x509 = X509Certificate2.CreateFromPem(raw);
            if (string.Equals(
                ClientCertificateService.NormalizeThumbprint(x509.Thumbprint),
                desiredThumb,
                StringComparison.OrdinalIgnoreCase))
            {
                args.SelectedCertificate = cert;
                args.Handled = true;
                _logger.Info("TLS", $"Presented configured mTLS client certificate for {args.Host}.");
                return;
            }
        }
    }

    private void OnServerCertificateErrorDetected(CoreWebView2 sender, CoreWebView2ServerCertificateErrorDetectedEventArgs args)
    {
        // Strict OS trust policy: never bypass untrusted server certificates.
        args.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        var host = Uri.TryCreate(args.RequestUri, UriKind.Absolute, out var uri) ? uri.Host : args.RequestUri;
        _logger.Warning("TLS", $"Server certificate error ({args.ErrorStatus}) for {host}.");

        if (_viewModel.IsTrustedHaOrigin(args.RequestUri))
        {
            var guidance = ClientCertificateService.BuildTrustedRootGuidance(host, args.ErrorStatus.ToString());
            _dispatcher.TryEnqueue(() => _host.OnShowUntrustedCertificateError("Untrusted TLS Certificate", guidance));
        }
    }

    private async void OnWebViewProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs args)
    {
        _logger.Error("DashboardWebView", $"WebView2 process failed: {args.ProcessFailedKind} ({args.Reason}).");
        var delay = _recoveryTracker.RecordFailure(DateTimeOffset.UtcNow);
        if (delay is null)
        {
            _logger.Error("DashboardWebView", "Exceeded maximum WebView2 auto-recovery attempts in 5-minute window.");
            _viewModel.OnWebViewUnavailable("WebView2 crashed repeatedly. Please restart HA Windows.");
            NotifyStatusChanged();
            return;
        }

        await Task.Delay(delay.Value);

        try
        {
            if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                Cleanup();
                _initialized = true;
                await InitializeCoreAsync();
            }
            else
            {
                _core?.Reload();
            }
        }
        catch (Exception ex)
        {
            _logger.Error("DashboardWebView", "WebView2 auto-recovery failed.", ex);
        }
    }

    private void NotifyStatusChanged() => _dispatcher.TryEnqueue(_host.OnStatusChanged);
}
