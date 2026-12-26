using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Sensors;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class SensorDetailViewModel : ObservableObject
{
    private readonly SensorManager _sensorManager;
    private readonly SettingsService _settings;
    private readonly IUiDispatcher _dispatcher;
    private ISensor? _sensor;

    public ObservableCollection<SensorAttributeItem> Attributes { get; } = new();

    [ObservableProperty]
    public partial string UniqueId { get; set; } = "";

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string Category { get; set; } = "";

    [ObservableProperty]
    public partial string IconGlyph { get; set; } = "\uE957";

    [ObservableProperty]
    public partial string SensorType { get; set; } = "";

    [ObservableProperty]
    public partial string DeviceClass { get; set; } = "None";

    [ObservableProperty]
    public partial string UnitOfMeasurement { get; set; } = "None";

    [ObservableProperty]
    public partial string EntityCategory { get; set; } = "None";

    [ObservableProperty]
    public partial string CurrentState { get; set; } = "...";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsAvailableOnDevice { get; set; } = true;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasAttributes { get; set; }

    [ObservableProperty]
    public partial bool SupportsIdleThreshold { get; set; }

    [ObservableProperty]
    public partial int IdleThresholdSeconds { get; set; } = 300;

    public bool IsToggleSuppressed { get; private set; }

    public SensorDetailViewModel(
        SensorManager sensorManager,
        SettingsService settings,
        IUiDispatcher dispatcher)
    {
        _sensorManager = sensorManager;
        _settings = settings;
        _dispatcher = dispatcher;
    }

    public async Task LoadAsync(string uniqueId)
    {
        _sensor = _sensorManager.AllSensors.FirstOrDefault(s =>
            string.Equals(s.UniqueId, uniqueId, StringComparison.OrdinalIgnoreCase));
        if (_sensor == null)
            return;

        IsToggleSuppressed = true;
        try
        {
            UniqueId = _sensor.UniqueId;
            Name = _sensor.Name;
            Category = _sensor.Category;
            IconGlyph = SensorFormatting.MapIconToGlyph(_sensor.Icon, _sensor.UniqueId);
            SensorType = _sensor.SensorType;
            DeviceClass = string.IsNullOrEmpty(_sensor.DeviceClass) ? "None" : _sensor.DeviceClass;
            UnitOfMeasurement = string.IsNullOrEmpty(_sensor.UnitOfMeasurement) ? "None" : _sensor.UnitOfMeasurement;
            EntityCategory = string.IsNullOrEmpty(_sensor.EntityCategory) ? "None" : _sensor.EntityCategory;
            IsAvailableOnDevice = _sensor.IsAvailableOnDevice();
            IsEnabled = _sensorManager.IsSensorEnabled(_sensor.UniqueId);
            SupportsIdleThreshold = string.Equals(_sensor.UniqueId, "user_active", StringComparison.Ordinal);
            IdleThresholdSeconds = Math.Max(15, _settings.Data.UserIdleThresholdSeconds);
        }
        finally
        {
            IsToggleSuppressed = false;
        }

        await RefreshLiveReadingAsync();
    }

    public async Task RefreshLiveReadingAsync()
    {
        if (_sensor == null) return;

        if (!IsAvailableOnDevice)
        {
            CurrentState = "Unavailable on this device";
            Attributes.Clear();
            HasAttributes = false;
            return;
        }

        if (!IsEnabled)
        {
            CurrentState = "Disabled";
            Attributes.Clear();
            HasAttributes = false;
            return;
        }

        IsBusy = true;
        try
        {
            var sensor = _sensor;
            var (state, attrs) = await Task.Run(async () =>
            {
                var s = await sensor.GetStateAsync();
                var a = await sensor.GetAttributesAsync();
                return (s, a);
            });

            var formatted = SensorFormatting.FormatState(sensor, state);
            _dispatcher.TryEnqueue(() =>
            {
                CurrentState = formatted;
                Attributes.Clear();
                if (attrs != null)
                {
                    foreach (var kv in attrs.OrderBy(k => k.Key, StringComparer.Ordinal))
                    {
                        Attributes.Add(new SensorAttributeItem(kv.Key, kv.Value?.ToString() ?? ""));
                    }
                }
                HasAttributes = Attributes.Count > 0;
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SetEnabledAsync(bool enabled)
    {
        if (IsToggleSuppressed || _sensor == null) return;
        IsEnabled = enabled;
        await _sensorManager.SetSensorEnabledAsync(_sensor.UniqueId, enabled);
        await RefreshLiveReadingAsync();
    }

    public async Task SaveIdleThresholdAsync(int seconds)
    {
        var clamped = Math.Clamp(seconds, 15, 3600);
        IdleThresholdSeconds = clamped;
        _settings.Data.UserIdleThresholdSeconds = clamped;
        await _settings.SaveAsync();
        await RefreshLiveReadingAsync();
    }

    [RelayCommand]
    private async Task UpdateNowAsync()
    {
        if (_sensor == null) return;
        IsBusy = true;
        try
        {
            await _sensorManager.UpdateAllSensorsAsync(forceAll: true);
            await RefreshLiveReadingAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }
}
