using HAWindows.Models;
using Windows.Devices.Geolocation;

namespace HAWindows.Services;

/// <summary>
/// Tracks device location using Windows.Devices.Geolocation and sends updates to HA.
/// </summary>
public sealed class LocationService
{
    private readonly WebhookService _webhook;
    private readonly SettingsService _settings;
    private Geolocator? _geolocator;
    private Timer? _periodicTimer;

    public bool IsTracking { get; private set; }

    public LocationService(WebhookService webhook, SettingsService settings)
    {
        _webhook = webhook;
        _settings = settings;
    }

    public async Task<bool> StartTrackingAsync()
    {
        if (IsTracking) return true;

        var access = await Geolocator.RequestAccessAsync();
        if (access != GeolocationAccessStatus.Allowed)
        {
            System.Diagnostics.Debug.WriteLine("Location access denied");
            return false;
        }

        _geolocator = new Geolocator
        {
            DesiredAccuracy = PositionAccuracy.Default,
            ReportInterval = 60000 // 1 minute minimum
        };

        _geolocator.PositionChanged += OnPositionChanged;
        _geolocator.StatusChanged += OnStatusChanged;

        // Also do periodic updates
        _periodicTimer = new Timer(async _ => await SendCurrentLocationAsync(),
            null, TimeSpan.Zero, TimeSpan.FromMinutes(5));

        IsTracking = true;
        return true;
    }

    public void StopTracking()
    {
        if (_geolocator != null)
        {
            _geolocator.PositionChanged -= OnPositionChanged;
            _geolocator.StatusChanged -= OnStatusChanged;
            _geolocator = null;
        }

        _periodicTimer?.Dispose();
        _periodicTimer = null;
        IsTracking = false;
    }

    private async void OnPositionChanged(Geolocator sender, PositionChangedEventArgs args)
    {
        await SendLocationUpdateAsync(args.Position);
    }

    private void OnStatusChanged(Geolocator sender, StatusChangedEventArgs args)
    {
        System.Diagnostics.Debug.WriteLine($"Location status: {args.Status}");
    }

    public async Task SendCurrentLocationAsync()
    {
        if (_geolocator == null) return;

        try
        {
            var position = await _geolocator.GetGeopositionAsync();
            await SendLocationUpdateAsync(position);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to get location: {ex.Message}");
        }
    }

    private async Task SendLocationUpdateAsync(Geoposition position)
    {
        try
        {
            var coord = position.Coordinate;
            var data = new LocationUpdateData
            {
                Gps = [coord.Point.Position.Latitude, coord.Point.Position.Longitude],
                GpsAccuracy = (int)coord.Accuracy,
                Altitude = coord.Point.Position.Altitude > 0 ? (int)coord.Point.Position.Altitude : null,
                Speed = coord.Speed.HasValue ? (int)coord.Speed.Value : null,
                Course = coord.Heading.HasValue ? (int)coord.Heading.Value : null,
                VerticalAccuracy = coord.AltitudeAccuracy.HasValue ? (int)coord.AltitudeAccuracy.Value : null,
            };

            await _webhook.UpdateLocationAsync(data);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to send location: {ex.Message}");
        }
    }
}
