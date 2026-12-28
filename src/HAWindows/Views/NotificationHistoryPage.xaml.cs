using HAWindows.Platform;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace HAWindows.Views;

public sealed partial class NotificationHistoryPage : Page
{
    public NotificationHistoryViewModel ViewModel { get; }

    public NotificationHistoryPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<NotificationHistoryViewModel>();
        this.InitializeComponent();
        HistoryBreadcrumbBar.ItemsSource = new[]
        {
            ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings"),
            "Notification History",
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        App.Current.NotificationHistory.MarkAllRead();
        ViewModel.Attach();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Detach();
    }

    private void HistoryBreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
            App.Current.SettingsWindow?.ShowSettings();
    }

    private void HistorySearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        ViewModel.SearchQuery = sender.Text;
        ViewModel.Refresh();
    }
}
