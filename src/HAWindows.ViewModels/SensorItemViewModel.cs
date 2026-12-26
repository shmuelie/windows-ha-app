using CommunityToolkit.Mvvm.ComponentModel;

namespace HAWindows.ViewModels;

public partial class SensorItemViewModel : ObservableObject
{
    public string UniqueId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string IconGlyph { get; init; } = "\uE957";
    public string SensorType { get; init; } = "sensor";
    public bool IsAvailableOnDevice { get; init; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateOpacity))]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial string CurrentState { get; set; }

    public double StateOpacity => IsEnabled && IsAvailableOnDevice ? 0.85 : 0.45;

    public SensorItemViewModel()
    {
        CurrentState = "...";
    }
}
