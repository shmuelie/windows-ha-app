using HAWindows.Services;
using Microsoft.Web.WebView2.Core;

namespace HAWindows.WebView;

/// <summary>
/// UI-head callback seam implemented by WinUI 3 and UWP Dashboard pages to host <see cref="DashboardWebViewController"/>.
/// </summary>
public interface IDashboardWebViewHost
{
    KioskEnvironmentState KioskState { get; }
    Task<CoreWebView2?> EnsureCoreWebView2Async(CoreWebView2Environment? environment);
    void CloseWebViewControl();
    void OnStatusChanged();
    void OnApplyHomeAssistantTheme(bool isDark);
    void OnNavigateToSetup();
    void OnOpenSettings();
    void OnSetFullscreen(bool enabled);
    void OnToggleFullscreen();
    void OnOpenAssist(string? pipelineId, bool startListening);
    Task OnDisconnectRequestedAsync();
    Task<bool> OnConfirmExternalLinkAsync(Uri externalUri);
    void OnShowUntrustedCertificateError(string title, string guidance);
}
