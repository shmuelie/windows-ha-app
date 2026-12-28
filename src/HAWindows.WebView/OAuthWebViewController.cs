using HAWindows.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace HAWindows.WebView;

/// <summary>
/// UI-head callback seam for <see cref="OAuthWebViewController"/>.
/// </summary>
public interface IOAuthWebViewHost
{
    void OnViewStateChanged();
}

/// <summary>
/// Reusable CoreWebView2 OAuth2 controller shared between WinUI 3 and UWP Setup pages.
/// Intercepts the Home Assistant OAuth callback redirect, validates state, and drives token exchange.
/// </summary>
public sealed partial class OAuthWebViewController : IDisposable
{
    private readonly SetupViewModel _viewModel;
    private readonly IOAuthWebViewHost _host;
    private CoreWebView2? _core;

    public OAuthWebViewController(SetupViewModel viewModel, IOAuthWebViewHost host)
    {
        _viewModel = viewModel;
        _host = host;
    }

    public void Attach(CoreWebView2 core)
    {
        if (ReferenceEquals(_core, core))
            return;

        Detach();
        _core = core;
        _core.NavigationStarting += OnNavigationStarting;
    }

    public void Navigate(string authUrl) => _core?.Navigate(authUrl);

    public void Detach()
    {
        var core = _core;
        _core = null;
        if (core != null)
        {
            core.NavigationStarting -= OnNavigationStarting;
        }
    }

    public void Dispose() => Detach();

    private async void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        await HandleNavigationStartingAsync(args.Uri, () => args.Cancel = true);
    }

    internal async Task<bool> HandleNavigationStartingAsync(string? uriString, Action cancelNavigation)
    {
        if (!Uri.TryCreate(uriString, UriKind.Absolute, out var uri))
            return false;

        if (!SetupViewModel.IsOAuthCallbackUri(uri))
            return false;

        cancelNavigation();

        if (!_viewModel.TryValidateOAuthCallback(uri, out var code) || string.IsNullOrEmpty(code))
        {
            _host.OnViewStateChanged();
            return true;
        }

        _viewModel.CurrentStep = SetupStep.Progress;
        _viewModel.ProgressMessage = "Exchanging tokens...";
        _host.OnViewStateChanged();

        _ = await _viewModel.CompleteAuthAsync(code);
        _host.OnViewStateChanged();
        return true;
    }
}
