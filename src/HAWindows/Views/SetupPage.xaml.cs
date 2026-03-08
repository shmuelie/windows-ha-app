using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using HAWindows.Services;

namespace HAWindows.Views;

public sealed partial class SetupPage : Page
{
    private string? _serverUrl;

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
        if (e.Key == Windows.System.VirtualKey.Enter)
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

        if (!url.StartsWith("http://") && !url.StartsWith("https://"))
        {
            url = $"http://{url}";
        }

        _serverUrl = url;
        ConnectButton.IsEnabled = false;
        ErrorBar.IsOpen = false;

        try
        {
            // Verify the server is reachable
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var response = await client.GetAsync($"{url}/api/config");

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

    private bool _authHandlerAttached;

    private async Task ShowAuthWebViewAsync(string serverUrl)
    {
        ServerPanel.Visibility = Visibility.Collapsed;
        AuthPanel.Visibility = Visibility.Visible;

        await AuthWebView.EnsureCoreWebView2Async();
        if (!_authHandlerAttached)
        {
            AuthWebView.CoreWebView2.NavigationStarting += OnNavigationStarting;
            _authHandlerAttached = true;
        }

        var clientId = Uri.EscapeDataString(TokenService.ClientId);
        var redirectUri = Uri.EscapeDataString($"{TokenService.ClientId}/auth/callback");

        var authUrl = $"{serverUrl}/auth/authorize?client_id={clientId}&redirect_uri={redirectUri}";
        AuthWebView.CoreWebView2.Navigate(authUrl);
    }

    private async void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        var uri = new Uri(args.Uri);

        // Check if this is our redirect URI
        if (args.Uri.StartsWith($"{TokenService.ClientId}/auth/callback", StringComparison.OrdinalIgnoreCase))
        {
            args.Cancel = true;

            var queryParams = ParseQueryString(uri.Query);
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
