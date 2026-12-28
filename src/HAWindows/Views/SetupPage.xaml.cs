using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using HAWindows.ViewModels;
using HAWindows.WebView;

namespace HAWindows.Views;

public sealed partial class SetupPage : Page, IOAuthWebViewHost
{
    public SetupViewModel ViewModel { get; }

    private readonly OAuthWebViewController _oauthController;
    private bool _initHandlerAttached;
    private Exception? _webViewInitException;
    private CancellationTokenSource? _discoveryCts;

    public SetupPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SetupViewModel>();
        _oauthController = new OAuthWebViewController(ViewModel, this);
        this.InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.IsAddingAdditionalServer = e.Parameter is string p &&
            string.Equals(p, "add-server", StringComparison.OrdinalIgnoreCase);
        CancelAddServerButton.Visibility = ViewModel.IsAddingAdditionalServer
            ? Visibility.Visible
            : Visibility.Collapsed;
        await RunDiscoveryAsync();
    }

    private async Task RunDiscoveryAsync()
    {
        _discoveryCts?.Cancel();
        _discoveryCts?.Dispose();
        _discoveryCts = new CancellationTokenSource();
        await ViewModel.DiscoverLocalServersAsync(_discoveryCts.Token);
    }

    private async void RescanButton_Click(object sender, RoutedEventArgs e)
    {
        await RunDiscoveryAsync();
    }

    private async void DiscoveredServersList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HAWindows.Services.DiscoveredHomeAssistantServer server)
        {
            ViewModel.SelectDiscoveredServer(server);
            ServerUrlBox.Text = server.Url;
            await StartConnectionAsync();
        }
    }

    private void CancelAddServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.MainWindow is MainWindow mw)
        {
            mw.NavigateToDashboard();
        }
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
        ViewModel.ServerUrl = ServerUrlBox.Text;
        ConnectButton.IsEnabled = false;
        ErrorBar.IsOpen = false;

        try
        {
            var authUrl = await ViewModel.ValidateAndBuildAuthUrlAsync();
            SyncViewFromViewModel();
            if (authUrl is not null)
            {
                await ShowAuthWebViewAsync(authUrl);
            }
        }
        finally
        {
            ConnectButton.IsEnabled = !ViewModel.IsConnecting;
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _discoveryCts?.Cancel();
        _discoveryCts?.Dispose();
        _discoveryCts = null;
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

        _oauthController.Detach();

        try
        {
            AuthWebView.Close();
        }
        catch { }
    }

    private async Task ShowAuthWebViewAsync(string authUrl)
    {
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
            ViewModel.ShowError($"Unable to open sign-in view: {reason}");
            SyncViewFromViewModel();
            return;
        }

        _oauthController.Attach(AuthWebView.CoreWebView2);
        _oauthController.Navigate(authUrl);
    }

    void IOAuthWebViewHost.OnViewStateChanged() => SyncViewFromViewModel();

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.BackToServerEntry();
        SyncViewFromViewModel();
    }

    private void SyncViewFromViewModel()
    {
        ServerPanel.Visibility = ViewModel.CurrentStep == SetupStep.ServerEntry ? Visibility.Visible : Visibility.Collapsed;
        AuthPanel.Visibility = ViewModel.CurrentStep == SetupStep.OAuth ? Visibility.Visible : Visibility.Collapsed;
        ProgressPanel.Visibility = ViewModel.CurrentStep == SetupStep.Progress ? Visibility.Visible : Visibility.Collapsed;
        ProgressText.Text = ViewModel.ProgressMessage;
        ErrorBar.Message = ViewModel.ErrorMessage;
        ErrorBar.IsOpen = ViewModel.IsErrorOpen;
    }
}
