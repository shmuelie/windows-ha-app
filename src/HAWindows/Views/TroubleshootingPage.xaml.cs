using HAWindows.Platform;
using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace HAWindows.Views;

public sealed partial class TroubleshootingPage : Page
{
    public TroubleshootingViewModel ViewModel { get; }

    public TroubleshootingPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<TroubleshootingViewModel>();
        this.InitializeComponent();
        TroubleshootingBreadcrumbBar.ItemsSource = new[]
        {
            ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings"),
            ResourceStrings.Get("Troubleshooting_TitleText", "Troubleshooting"),
        };
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Attach();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Detach();
    }

    private void BreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
        {
            App.Current.SettingsWindow?.ShowSettings();
        }
    }

    private void LogLevelFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ViewModel == null) return;
        if (LogLevelFilterComboBox.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            var level = tag switch
            {
                "Info" => AppLogLevel.Info,
                "Warning" => AppLogLevel.Warning,
                "Error" => AppLogLevel.Error,
                _ => AppLogLevel.Debug,
            };
            ViewModel.SetMinLevel(level);
        }
    }
}
