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
    private readonly AppLogger _logger;
    private Geolocator? _geolocator;
    private Timer? _periodicTimer;

    public bool IsTracking { get; private set; }
    public DateTimeOffset? LastLocationSentUtc { get; private set; }
    public string? LastError { get; private set; }

    public LocationService(WebhookService webhook, SettingsService settings, AppLogger? logger = null)
    {
        _webhook = webhook;
        _settings = settings;
        _logger = logger ?? AppLogger.Shared;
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
        _periodicTimer = new Timer(async _ =>
        {
            try { await SendCurrentLocationAsync(); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Location timer error: {ex.Message}"); }
        }, null, TimeSpan.Zero, TimeSpan.FromMinutes(5));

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

    public async Task<bool> SendSingleLocationAsync()
    {
        if (!_settings.IsRegistered) return false;

        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
                return false;

            var locator = _geolocator ?? new Geolocator { DesiredAccuracy = PositionAccuracy.Default };
            var position = await locator.GetGeopositionAsync();
            return await SendLocationUpdateAsync(position);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to send single location: {ex.Message}");
            return false;
        }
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

    private async Task<bool> SendLocationUpdateAsync(Geoposition position)
    {
        if (!_settings.IsRegistered) return false;

        try
        {
            var coord = position.Coordinate;
            var lat = coord.Point.Position.Latitude;
            var lon = coord.Point.Position.Longitude;
            if (!double.IsFinite(lat) || !double.IsFinite(lon)) return false;

            var alt = coord.Point.Position.Altitude;
            var data = new LocationUpdateData
            {
                Gps = [lat, lon],
                GpsAccuracy = SafeToInt(coord.Accuracy),
                Altitude = (coord.AltitudeAccuracy.HasValue || (double.IsFinite(alt) && alt != 0))
                    ? SafeToInt(alt)
                    : null,
                Speed = SafeToInt(coord.Speed),
                Course = SafeToInt(coord.Heading),
                VerticalAccuracy = SafeToInt(coord.AltitudeAccuracy),
            };

            await _webhook.UpdateLocationAsync(data);
            LastLocationSentUtc = DateTimeOffset.UtcNow;
            LastError = null;
            _logger.Info("Location", "Sent location update to Home Assistant.");
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _logger.Error("Location", "Failed to send location", ex);
            return false;
        }
    }

    internal static int? SafeToInt(double? value)
    {
        if (!value.HasValue || !double.IsFinite(value.Value))
            return null;

        var rounded = Math.Round(value.Value);
        if (rounded < int.MinValue || rounded > int.MaxValue)
            return null;

        return (int)rounded;
    }
}
