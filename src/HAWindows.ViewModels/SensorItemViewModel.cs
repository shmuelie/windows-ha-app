using CommunityToolkit.Mvvm.ComponentModel;

namespace HAWindows.ViewModels;

public partial class SensorItemViewModel : ObservableObject
{
    public string UniqueId { get; init; } = "";
    public string Name { get; init; } = "";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial string CurrentState { get; set; }

    public SensorItemViewModel()
    {
        CurrentState = "...";
    }
}
