using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using HAWindows.Services;

namespace HAWindows.Views;

public sealed partial class SetupPage : Page
{
    private static readonly Uri OAuthCallbackUri = new($"{TokenService.ClientId}/auth/callback");
    private string? _serverUrl;
    private string? _oauthState;

    public SetupPage()
    {
        this.InitializeComponent();
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        await StartConnectionAsync();
    }

    private async void ServerUrlBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && ConnectButton.IsEnabled)
        {
            await StartConnectionAsync();
        }
    }

    private async Task StartConnectionAsync()
    {
        var url = ServerUrlBox.Text.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(url))
        {
            ShowError("Please enter a server URL");
            return;
        }

        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = $"http://{url}";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) ||
            parsedUri.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(parsedUri.Host))
        {
            ShowError("Please enter a valid http:// or https:// server URL");
            return;
        }

        url = parsedUri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + parsedUri.AbsolutePath.TrimEnd('/');
        _serverUrl = url;
        ConnectButton.IsEnabled = false;
        ErrorBar.IsOpen = false;

        try
        {
            // Verify the server is reachable
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var response = await client.GetAsync($"{url}/api/config");

            if (!response.IsSuccessStatusCode)
            {
                ShowError($"Could not connect to server (HTTP {(int)response.StatusCode})");
                return;
            }

            // Show OAuth WebView
            await ShowAuthWebViewAsync(url);
        }
        catch (Exception ex)
        {
            ShowError($"Connection failed: {ex.Message}");
        }
        finally
        {
            ConnectButton.IsEnabled = true;
        }
    }

    private bool _initHandlerAttached;
    private bool _authHandlerAttached;
    private Exception? _webViewInitException;

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        CleanupAuthWebView();
    }

    private void OnCoreWebView2Initialized(WebView2 sender, CoreWebView2InitializedEventArgs args)
    {
        _webViewInitException = args.Exception;
    }

    private void CleanupAuthWebView()
    {
        if (_initHandlerAttached)
        {
            AuthWebView.CoreWebView2Initialized -= OnCoreWebView2Initialized;
            _initHandlerAttached = false;
        }

        if (_authHandlerAttached && AuthWebView.CoreWebView2 is { } core)
        {
            core.NavigationStarting -= OnNavigationStarting;
        }
        _authHandlerAttached = false;

        try
        {
            AuthWebView.Close();
        }
        catch { }
    }

    private async Task ShowAuthWebViewAsync(string serverUrl)
    {
        ServerPanel.Visibility = Visibility.Collapsed;
        AuthPanel.Visibility = Visibility.Visible;

        if (!_initHandlerAttached)
        {
            AuthWebView.CoreWebView2Initialized += OnCoreWebView2Initialized;
            _initHandlerAttached = true;
        }

        _webViewInitException = null;
        await AuthWebView.EnsureCoreWebView2Async();
        if (AuthWebView.CoreWebView2 == null)
        {
            var reason = _webViewInitException?.Message ?? "Microsoft Edge WebView2 Runtime could not be initialized.";
            ShowError($"Unable to open sign-in view: {reason}");
            return;
        }

        if (!_authHandlerAttached)
        {
            AuthWebView.CoreWebView2.NavigationStarting += OnNavigationStarting;
            _authHandlerAttached = true;
        }

        var clientId = Uri.EscapeDataString(TokenService.ClientId);
        var redirectUri = Uri.EscapeDataString(OAuthCallbackUri.AbsoluteUri);
        _oauthState = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var state = Uri.EscapeDataString(_oauthState);

        var authUrl = $"{serverUrl}/auth/authorize?client_id={clientId}&redirect_uri={redirectUri}&state={state}";
        AuthWebView.CoreWebView2.Navigate(authUrl);
    }

    private static bool IsOAuthCallbackUri(Uri uri) =>
        string.Equals(uri.Scheme, OAuthCallbackUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(uri.Host, OAuthCallbackUri.Host, StringComparison.OrdinalIgnoreCase) &&
        uri.Port == OAuthCallbackUri.Port &&
        string.Equals(uri.AbsolutePath.TrimEnd('/'), OAuthCallbackUri.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    private async void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
            return;

        // Check if this is our exact redirect URI
        if (IsOAuthCallbackUri(uri))
        {
            args.Cancel = true;

            var queryParams = ParseQueryString(uri.Query);
            var returnedState = queryParams.GetValueOrDefault("state");
            var expectedState = _oauthState;
            _oauthState = null;

            if (string.IsNullOrEmpty(expectedState) ||
                string.IsNullOrEmpty(returnedState) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expectedState), Encoding.UTF8.GetBytes(returnedState)))
            {
                ShowError("Authentication failed: invalid or missing OAuth state parameter");
                BackToServerEntry();
                return;
            }

            var code = queryParams.GetValueOrDefault("code");

            if (!string.IsNullOrEmpty(code) && _serverUrl != null)
            {
                await CompleteAuthAsync(code);
            }
            else
            {
                ShowError("Authentication failed: no authorization code received");
                BackToServerEntry();
            }
        }
    }

    private async Task CompleteAuthAsync(string code)
    {
        AuthPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressText.Text = "Exchanging tokens...";

        try
        {
            var app = App.Current;
            var tokenResponse = await app.TokenService.ExchangeCodeAsync(_serverUrl!, code);
            if (tokenResponse == null)
            {
                ShowError("Failed to exchange authorization code for tokens");
                BackToServerEntry();
                return;
            }

            ProgressText.Text = "Registering device...";
            var registered = await app.Registration.RegisterDeviceAsync();
            if (!registered)
            {
                ShowError("Failed to register device with Home Assistant. Ensure mobile_app integration is loaded.");
                BackToServerEntry();
                return;
            }

            ProgressText.Text = "Connected!";

            // Navigate to dashboard
            await Task.Delay(500);
            if (App.Current.MainWindow is MainWindow mainWindow)
            {
                mainWindow.NavigateToDashboard();
            }
        }
        catch (Exception ex)
        {
            ShowError($"Setup failed: {ex.Message}");
            BackToServerEntry();
        }
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        BackToServerEntry();
    }

    private void BackToServerEntry()
    {
        AuthPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Collapsed;
        ServerPanel.Visibility = Visibility.Visible;
    }

    private void ShowError(string message)
    {
        AuthPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Collapsed;
        ServerPanel.Visibility = Visibility.Visible;
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    private static Dictionary<string, string> ParseQueryString(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query)) return result;

        var q = query.TrimStart('?');
        foreach (var pair in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
            result[key] = value;
        }
        return result;
    }
}
