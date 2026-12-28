using System.Globalization;
using System.Text.Json;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.Foundation.Metadata;
using Windows.UI;

namespace HAWindows.Services;

public sealed record DynamicLightingDeviceSummary(
    string Id,
    string Name,
    int LampCount,
    string Kind);

public sealed record DynamicLightingCommand(
    string Effect,
    byte? Red = null,
    byte? Green = null,
    byte? Blue = null,
    double? Brightness = null,
    int DurationMs = 3000);

/// <summary>
/// Opt-in Windows 11 Dynamic Lighting (HID LampArray) integration for Home Assistant commands and diagnostics.
/// </summary>
public sealed partial class DynamicLightingService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly AppLogger _logger;
    private readonly object _lock = new();
    private readonly Dictionary<string, (DynamicLightingDeviceSummary Summary, LampArray? Array)> _devices = new(StringComparer.OrdinalIgnoreCase);
    private DeviceWatcher? _watcher;
    private CancellationTokenSource? _flashCts;
    private (byte R, byte G, byte B, double Brightness)? _lastSolidState;
    private bool _disposed;

    public DynamicLightingService(SettingsService settings, AppLogger? logger = null)
    {
        _settings = settings;
        _logger = logger ?? AppLogger.Shared;
    }

    public static bool IsApiSupported()
    {
        try
        {
            return ApiInformation.IsTypePresent("Windows.Devices.Lights.LampArray");
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<DynamicLightingDeviceSummary> GetConnectedDevices()
    {
        lock (_lock)
        {
            return _devices.Values.Select(v => v.Summary).ToList();
        }
    }

    public void Start()
    {
        if (_disposed || !_settings.Data.DynamicLightingEnabled || !IsApiSupported())
            return;

        lock (_lock)
        {
            if (_watcher != null) return;
            try
            {
                var watcher = DeviceInformation.CreateWatcher(LampArray.GetDeviceSelector());
                watcher.Added += OnDeviceAdded;
                watcher.Removed += OnDeviceRemoved;
                _watcher = watcher;
                watcher.Start();
            }
            catch (Exception ex)
            {
                _logger.Warning("DynamicLighting", $"Failed to start LampArray watcher: {ex.Message}");
            }
        }
    }

    public void Stop()
    {
        CancelPendingFlash();

        DeviceWatcher? watcher;
        lock (_lock)
        {
            watcher = _watcher;
            _watcher = null;
            _devices.Clear();
            _lastSolidState = null;
        }

        if (watcher != null)
        {
            try
            {
                watcher.Added -= OnDeviceAdded;
                watcher.Removed -= OnDeviceRemoved;
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            }
            catch { }
        }
    }

    public async Task<bool> ApplyCommandAsync(DynamicLightingCommand command)
    {
        if (_disposed || !_settings.Data.DynamicLightingEnabled || !IsApiSupported())
            return false;

        Start();
        await EnsureDevicesDiscoveredAsync();

        var effect = (command.Effect ?? "solid").Trim().ToLowerInvariant();
        if (effect == "restore")
        {
            CancelPendingFlash();
            ReleaseLampArrays();
            return true;
        }

        var arrays = GetActiveLampArrays();
        if (arrays.Count == 0)
            return false;

        if (effect == "off")
        {
            CancelPendingFlash();
            ApplyColorToArrays(arrays, 0, 0, 0, 0.0);
            _lastSolidState = (0, 0, 0, 0.0);
            return true;
        }

        byte r = command.Red ?? 255;
        byte g = command.Green ?? 255;
        byte b = command.Blue ?? 255;
        double brightness = Math.Clamp(command.Brightness ?? 1.0, 0.0, 1.0);

        if (effect == "flash")
        {
            var previous = _lastSolidState;
            CancelPendingFlash();
            var cts = new CancellationTokenSource();
            _flashCts = cts;
            ApplyColorToArrays(arrays, r, g, b, brightness);
            var duration = Math.Clamp(command.DurationMs, 100, 60000);
            _ = RestoreAfterFlashAsync(previous, duration, cts.Token);
            return true;
        }

        // Default: solid
        CancelPendingFlash();
        ApplyColorToArrays(arrays, r, g, b, brightness);
        _lastSolidState = (r, g, b, brightness);
        return true;
    }

    private async Task RestoreAfterFlashAsync((byte R, byte G, byte B, double Brightness)? previous, int durationMs, CancellationToken ct)
    {
        try
        {
            await Task.Delay(durationMs, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_disposed || ct.IsCancellationRequested)
            return;

        if (previous is { } prev)
        {
            ApplyColorToArrays(GetActiveLampArrays(), prev.R, prev.G, prev.B, prev.Brightness);
        }
        else
        {
            ReleaseLampArrays();
        }
    }

    private void CancelPendingFlash()
    {
        var cts = Interlocked.Exchange(ref _flashCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    private void ReleaseLampArrays()
    {
        lock (_lock)
        {
            foreach (var key in _devices.Keys.ToList())
            {
                _devices[key] = (_devices[key].Summary, null);
            }
            _lastSolidState = null;
        }
    }

    private List<LampArray> GetActiveLampArrays()
    {
        lock (_lock)
        {
            return _devices.Values
                .Where(v => v.Array is { IsConnected: true })
                .Select(v => v.Array!)
                .ToList();
        }
    }

    private static void ApplyColorToArrays(IReadOnlyList<LampArray> arrays, byte r, byte g, byte b, double brightness)
    {
        var color = Color.FromArgb(255, r, g, b);
        foreach (var arr in arrays)
        {
            try
            {
                arr.IsEnabled = true;
                arr.BrightnessLevel = Math.Clamp(brightness, 0.0, 1.0);
                arr.SetColor(color);
            }
            catch { }
        }
    }

    private async Task EnsureDevicesDiscoveredAsync()
    {
        bool needsProbe;
        lock (_lock)
        {
            needsProbe = _devices.Count == 0 || _devices.Values.All(v => v.Array == null);
        }
        if (!needsProbe) return;

        try
        {
            var found = await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector());
            foreach (var info in found)
            {
                await AttachDeviceAsync(info);
            }
        }
        catch { }
    }

    private async void OnDeviceAdded(DeviceWatcher sender, DeviceInformation args)
    {
        await AttachDeviceAsync(args);
    }

    private void OnDeviceRemoved(DeviceWatcher sender, DeviceInformationUpdate args)
    {
        lock (_lock)
        {
            _devices.Remove(args.Id);
        }
    }

    private async Task AttachDeviceAsync(DeviceInformation info)
    {
        if (_disposed) return;
        try
        {
            var lampArray = await LampArray.FromIdAsync(info.Id);
            if (lampArray == null) return;

            var summary = new DynamicLightingDeviceSummary(
                Id: info.Id,
                Name: string.IsNullOrWhiteSpace(info.Name) ? "Dynamic Lighting Device" : info.Name,
                LampCount: lampArray.LampCount,
                Kind: lampArray.LampArrayKind.ToString());

            lock (_lock)
            {
                if (_disposed) return;
                _devices[info.Id] = (summary, lampArray);
            }
        }
        catch { }
    }

    public static DynamicLightingCommand ParseCommand(JsonElement data)
    {
        string? rawCmd = GetString(data, "command");
        string? effect = GetString(data, "effect");
        string? colorStr = GetString(data, "color");
        double? brightness = TryGetBrightness(data);
        int durationMs = TryGetInt(data, "duration_ms") ?? 3000;

        if (string.IsNullOrWhiteSpace(effect))
        {
            if (string.Equals(rawCmd, "off", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawCmd, "restore", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawCmd, "flash", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawCmd, "solid", StringComparison.OrdinalIgnoreCase))
            {
                effect = rawCmd!.Trim().ToLowerInvariant();
            }
            else if (string.IsNullOrWhiteSpace(colorStr) && !string.IsNullOrWhiteSpace(rawCmd))
            {
                colorStr = rawCmd;
                effect = "solid";
            }
            else
            {
                effect = "solid";
            }
        }
        else
        {
            effect = effect.Trim().ToLowerInvariant();
        }

        byte? r = null, g = null, b = null;
        if (TryParseColor(colorStr, out var pr, out var pg, out var pb))
        {
            r = pr;
            g = pg;
            b = pb;
        }

        return new DynamicLightingCommand(
            Effect: effect,
            Red: r,
            Green: g,
            Blue: b,
            Brightness: brightness,
            DurationMs: Math.Clamp(durationMs, 100, 60000));
    }

    public static bool TryParseColor(string? input, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var trimmed = input.Trim().ToLowerInvariant();
        switch (trimmed)
        {
            case "red": r = 255; g = 0; b = 0; return true;
            case "green": r = 0; g = 255; b = 0; return true;
            case "blue": r = 0; g = 0; b = 255; return true;
            case "white": r = 255; g = 255; b = 255; return true;
            case "warm_white": r = 255; g = 214; b = 170; return true;
            case "yellow": r = 255; g = 255; b = 0; return true;
            case "orange": r = 255; g = 128; b = 0; return true;
            case "purple": r = 160; g = 32; b = 240; return true;
            case "cyan": r = 0; g = 255; b = 255; return true;
            case "black" or "off": r = 0; g = 0; b = 0; return true;
        }

        // Hex (#RRGGBB or RRGGBB)
        var hex = trimmed.StartsWith('#') ? trimmed[1..] : trimmed;
        if (hex.Length == 6 &&
            byte.TryParse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
            byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
            byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
        {
            return true;
        }

        // Comma-separated RGB ("255,128,0")
        var parts = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 &&
            byte.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out r) &&
            byte.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out g) &&
            byte.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b))
        {
            return true;
        }

        return false;
    }

    private static double? TryGetBrightness(JsonElement data)
    {
        if (!data.TryGetProperty("brightness", out var prop))
            return null;

        double val;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out val))
        {
            return val > 1.0 ? Math.Clamp(val / 100.0, 0.0, 1.0) : Math.Clamp(val, 0.0, 1.0);
        }
        if (prop.ValueKind == JsonValueKind.String &&
            double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
        {
            return val > 1.0 ? Math.Clamp(val / 100.0, 0.0, 1.0) : Math.Clamp(val, 0.0, 1.0);
        }
        return null;
    }

    private static int? TryGetInt(JsonElement data, string propName)
    {
        if (!data.TryGetProperty(propName, out var prop))
            return null;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var i))
            return i;
        if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out i))
            return i;
        return null;
    }

    private static string? GetString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
