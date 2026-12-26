using HAWindows.Platform;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace HAWindows.Views;

public sealed partial class QuickControlsPage : Page
{
    public QuickControlsViewModel ViewModel { get; }

    public QuickControlsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<QuickControlsViewModel>();
        this.InitializeComponent();
        QuickControlsBreadcrumbBar.ItemsSource = new[]
        {
            ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings"),
            "Quick Controls & Widgets",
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

    private void QuickControlsBreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
            App.Current.SettingsWindow?.ShowSettings();
    }

    private async void RunAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
            await ViewModel.TestActionAsync(id);
    }

    private async void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
            await ViewModel.MoveActionAsync(id, -1);
    }

    private async void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
            await ViewModel.MoveActionAsync(id, 1);
    }

    private async void RemoveAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
            await ViewModel.RemoveActionAsync(id);
    }
}
