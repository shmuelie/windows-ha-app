using System.Text.Json;
using System.Text.Json.Nodes;
using HAWindows.Helpers;
using HAWindows.Models;
using Shmuelie.Dsc.Hosting;

namespace HAWindows.Dsc;

/// <summary>
/// Safe, atomic, JsonNode-based reader/writer for HA Windows settings.json.
/// Preserves DPAPI-encrypted secrets, DeviceId, window bounds, sibling sections,
/// and any unknown JSON keys across partial DSC updates.
/// </summary>
public static class DscSettingsStore
{
    public const int MinimumSensorUpdateIntervalSeconds = 15;

    private static readonly HashSet<string> ValidThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "HomeAssistant",
        "Light",
        "Dark",
    };

    private static readonly IReadOnlyDictionary<string, bool> KnownSensorDefaults =
        AppSettings.CreateDefaultEnabledSensors();

    public static string GetDefaultSettingsPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HAWindows",
            "settings.json");

    public static string ResolveConfigPath(string? propertyConfigPath, string? cliConfigPath)
    {
        if (!string.IsNullOrWhiteSpace(propertyConfigPath))
            return Path.GetFullPath(propertyConfigPath.Trim());
        if (!string.IsNullOrWhiteSpace(cliConfigPath))
            return Path.GetFullPath(cliConfigPath.Trim());
        return GetDefaultSettingsPath();
    }

    public static bool IsKnownSensor(string? uniqueId) =>
        !string.IsNullOrWhiteSpace(uniqueId) && KnownSensorDefaults.ContainsKey(uniqueId);

    public static IReadOnlyList<string> GetKnownSensorIds() =>
        KnownSensorDefaults.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    public static string NormalizeAndValidateTheme(string theme)
    {
        if (string.IsNullOrWhiteSpace(theme))
            throw new DscResourceInputException("appTheme cannot be empty. Valid values: System, HomeAssistant, Light, Dark.");

        var trimmed = theme.Trim();
        if (!ValidThemes.Contains(trimmed))
            throw new DscResourceInputException($"Invalid appTheme '{theme}'. Valid values: System, HomeAssistant, Light, Dark.");

        return trimmed.ToLowerInvariant() switch
        {
            "homeassistant" => "HomeAssistant",
            "light" => "Light",
            "dark" => "Dark",
            _ => "System",
        };
    }

    public static string ValidateAndNormalizeServerUrl(string serverUrl)
    {
        var trimmed = serverUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme is not ("http" or "https")) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new DscResourceInputException(
                $"Invalid serverUrl '{serverUrl}'. Expected an absolute http:// or https:// URL.");
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + uri.AbsolutePath.TrimEnd('/');
    }

    public static void ValidateSettingsInput(DscSettingsProperties input)
    {
        if (input.ServerUrl is not null)
        {
            if (string.IsNullOrWhiteSpace(input.ServerUrl))
                throw new DscResourceInputException("serverUrl cannot be empty or whitespace.");
            _ = ValidateAndNormalizeServerUrl(input.ServerUrl);
        }

        if (input.SensorUpdateIntervalSeconds is int interval && interval < MinimumSensorUpdateIntervalSeconds)
        {
            throw new DscResourceInputException(
                $"sensorUpdateIntervalSeconds must be at least {MinimumSensorUpdateIntervalSeconds} (got {interval}).");
        }

        if (input.AppTheme is not null)
        {
            _ = NormalizeAndValidateTheme(input.AppTheme);
        }

        if (input.PageZoomPercent is int zoom && (zoom < 50 || zoom > 200))
        {
            throw new DscResourceInputException(
                $"pageZoomPercent must be between 50 and 200 (got {zoom}).");
        }
    }

    public static void ValidateSensorInput(DscSensorProperties input)
    {
        if (string.IsNullOrWhiteSpace(input.UniqueId))
            throw new DscResourceInputException("uniqueId is required.");

        if (!IsKnownSensor(input.UniqueId))
        {
            throw new DscResourceInputException(
                $"Unknown sensor uniqueId '{input.UniqueId}'.");
        }
    }

    public static DscSettingsProperties ReadSettings(string filePath, string? explicitConfigPath)
    {
        using var _ = SettingsFileLock.Acquire(filePath);
        var root = LoadRootObjectUnlocked(filePath);
        return ExtractSettings(root, explicitConfigPath);
    }

    public static (DscSettingsProperties Before, DscSettingsProperties After, IReadOnlyList<string> Changed)
        ApplySettings(string filePath, DscSettingsProperties desired, string? explicitConfigPath, bool whatIf)
    {
        ValidateSettingsInput(desired);

        using var _ = SettingsFileLock.Acquire(filePath);
        var root = LoadRootObjectUnlocked(filePath);
        var before = ExtractSettings(root, explicitConfigPath);
        var changed = ComputeSettingsDiff(before, desired);

        if (changed.Count == 0)
        {
            return (before, before, changed);
        }

        if (desired.ServerUrl is not null)
            root["serverUrl"] = ValidateAndNormalizeServerUrl(desired.ServerUrl);
        if (desired.DeviceName is not null)
            root["deviceName"] = desired.DeviceName;
        if (desired.MinimizeToTray is bool minToTray)
            root["minimizeToTray"] = minToTray;
        if (desired.StartMinimized is bool startMin)
            root["startMinimized"] = startMin;
        if (desired.LocationTrackingEnabled is bool loc)
            root["locationTrackingEnabled"] = loc;
        if (desired.SensorUpdateIntervalSeconds is int interval)
            root["sensorUpdateIntervalSeconds"] = interval;
        if (desired.NotificationsEnabled is bool notif)
            root["notificationsEnabled"] = notif;
        if (desired.AppTheme is not null)
            root["appTheme"] = NormalizeAndValidateTheme(desired.AppTheme);
        if (desired.HomeWifiSsid is not null)
            root["homeWifiSsid"] = desired.HomeWifiSsid;
        if (desired.PageZoomPercent is int zoom)
            root["pageZoomPercent"] = zoom;
        if (desired.LaunchInFullscreen is bool fullscreen)
            root["launchInFullscreen"] = fullscreen;
        if (desired.KioskLockdownEnabled is bool kiosk)
            root["kioskLockdownEnabled"] = kiosk;
        if (desired.KeepScreenOn is bool keepScreen)
            root["keepScreenOn"] = keepScreen;
        if (desired.RememberLastPage is bool remember)
            root["rememberLastPage"] = remember;
        if (desired.AutoRefreshOnResume is bool autoRefresh)
            root["autoRefreshOnResume"] = autoRefresh;
        if (desired.ConfirmExternalLinks is bool confirmLinks)
            root["confirmExternalLinks"] = confirmLinks;

        var after = ExtractSettings(root, explicitConfigPath);

        if (!whatIf)
        {
            WriteRootObjectUnlocked(filePath, root);
        }

        return (before, after, changed);
    }

    public static IReadOnlyList<string> ComputeSettingsDiff(DscSettingsProperties actual, DscSettingsProperties desired)
    {
        var diff = new List<string>();

        if (desired.ServerUrl is not null)
        {
            var normalizedDesired = ValidateAndNormalizeServerUrl(desired.ServerUrl);
            var normalizedActual = string.IsNullOrWhiteSpace(actual.ServerUrl)
                ? null
                : actual.ServerUrl.Trim().TrimEnd('/');
            if (!string.Equals(normalizedActual, normalizedDesired, StringComparison.OrdinalIgnoreCase))
                diff.Add("serverUrl");
        }

        if (desired.DeviceName is not null && !string.Equals(actual.DeviceName, desired.DeviceName, StringComparison.Ordinal))
            diff.Add("deviceName");

        if (desired.MinimizeToTray is bool minToTray && actual.MinimizeToTray != minToTray)
            diff.Add("minimizeToTray");

        if (desired.StartMinimized is bool startMin && actual.StartMinimized != startMin)
            diff.Add("startMinimized");

        if (desired.LocationTrackingEnabled is bool loc && actual.LocationTrackingEnabled != loc)
            diff.Add("locationTrackingEnabled");

        if (desired.SensorUpdateIntervalSeconds is int interval && actual.SensorUpdateIntervalSeconds != interval)
            diff.Add("sensorUpdateIntervalSeconds");

        if (desired.NotificationsEnabled is bool notif && actual.NotificationsEnabled != notif)
            diff.Add("notificationsEnabled");

        if (desired.AppTheme is not null)
        {
            var normalizedTheme = NormalizeAndValidateTheme(desired.AppTheme);
            if (!string.Equals(actual.AppTheme, normalizedTheme, StringComparison.Ordinal))
                diff.Add("appTheme");
        }

        if (desired.HomeWifiSsid is not null && !string.Equals(actual.HomeWifiSsid, desired.HomeWifiSsid, StringComparison.Ordinal))
            diff.Add("homeWifiSsid");

        if (desired.PageZoomPercent is int zoom && actual.PageZoomPercent != zoom)
            diff.Add("pageZoomPercent");

        if (desired.LaunchInFullscreen is bool fullscreen && actual.LaunchInFullscreen != fullscreen)
            diff.Add("launchInFullscreen");

        if (desired.KioskLockdownEnabled is bool kiosk && actual.KioskLockdownEnabled != kiosk)
            diff.Add("kioskLockdownEnabled");

        if (desired.KeepScreenOn is bool keepScreen && actual.KeepScreenOn != keepScreen)
            diff.Add("keepScreenOn");

        if (desired.RememberLastPage is bool remember && actual.RememberLastPage != remember)
            diff.Add("rememberLastPage");

        if (desired.AutoRefreshOnResume is bool autoRefresh && actual.AutoRefreshOnResume != autoRefresh)
            diff.Add("autoRefreshOnResume");

        if (desired.ConfirmExternalLinks is bool confirmLinks && actual.ConfirmExternalLinks != confirmLinks)
            diff.Add("confirmExternalLinks");

        return diff;
    }

    public static DscSensorProperties ReadSensor(string filePath, string uniqueId, string? explicitConfigPath)
    {
        if (!IsKnownSensor(uniqueId))
            throw new DscResourceInputException($"Unknown sensor uniqueId '{uniqueId}'.");

        using var _ = SettingsFileLock.Acquire(filePath);
        var root = LoadRootObjectUnlocked(filePath);
        return ExtractSensor(root, uniqueId, explicitConfigPath);
    }

    public static IReadOnlyList<DscSensorProperties> ExportSensors(string filePath, string? explicitConfigPath)
    {
        using var _ = SettingsFileLock.Acquire(filePath);
        var root = LoadRootObjectUnlocked(filePath);
        var list = new List<DscSensorProperties>(KnownSensorDefaults.Count);
        foreach (var id in GetKnownSensorIds())
        {
            list.Add(ExtractSensor(root, id, explicitConfigPath));
        }
        return list;
    }

    public static (DscSensorProperties Before, DscSensorProperties After, IReadOnlyList<string> Changed)
        ApplySensor(string filePath, DscSensorProperties desired, string? explicitConfigPath, bool whatIf)
    {
        ValidateSensorInput(desired);

        using var _ = SettingsFileLock.Acquire(filePath);
        var root = LoadRootObjectUnlocked(filePath);
        var before = ExtractSensor(root, desired.UniqueId, explicitConfigPath);
        var changed = new List<string>();

        if (desired.Enabled is bool targetEnabled && before.Enabled != targetEnabled)
        {
            changed.Add("enabled");
        }

        if (changed.Count == 0)
        {
            return (before, before, changed);
        }

        if (root["enabledSensors"] is not JsonObject sensorsObj)
        {
            sensorsObj = new JsonObject();
            foreach (var (id, defVal) in KnownSensorDefaults)
            {
                sensorsObj[id] = defVal;
            }
            root["enabledSensors"] = sensorsObj;
        }

        sensorsObj[desired.UniqueId] = desired.Enabled!.Value;
        var after = ExtractSensor(root, desired.UniqueId, explicitConfigPath);

        if (!whatIf)
        {
            WriteRootObjectUnlocked(filePath, root);
        }

        return (before, after, changed);
    }

    private static DscSettingsProperties ExtractSettings(JsonObject root, string? explicitConfigPath)
    {
        var defaults = new AppSettings();
        return new DscSettingsProperties
        {
            ConfigPath = explicitConfigPath,
            ServerUrl = TryGetString(root, "serverUrl"),
            DeviceName = TryGetString(root, "deviceName"),
            MinimizeToTray = TryGetBool(root, "minimizeToTray") ?? defaults.MinimizeToTray,
            StartMinimized = TryGetBool(root, "startMinimized") ?? defaults.StartMinimized,
            LocationTrackingEnabled = TryGetBool(root, "locationTrackingEnabled") ?? defaults.LocationTrackingEnabled,
            SensorUpdateIntervalSeconds = TryGetInt(root, "sensorUpdateIntervalSeconds") ?? defaults.SensorUpdateIntervalSeconds,
            NotificationsEnabled = TryGetBool(root, "notificationsEnabled") ?? defaults.NotificationsEnabled,
            AppTheme = TryGetString(root, "appTheme") ?? defaults.AppTheme,
            HomeWifiSsid = TryGetString(root, "homeWifiSsid"),
            PageZoomPercent = TryGetInt(root, "pageZoomPercent") ?? defaults.PageZoomPercent,
            LaunchInFullscreen = TryGetBool(root, "launchInFullscreen") ?? defaults.LaunchInFullscreen,
            KioskLockdownEnabled = TryGetBool(root, "kioskLockdownEnabled") ?? defaults.KioskLockdownEnabled,
            KeepScreenOn = TryGetBool(root, "keepScreenOn") ?? defaults.KeepScreenOn,
            RememberLastPage = TryGetBool(root, "rememberLastPage") ?? defaults.RememberLastPage,
            AutoRefreshOnResume = TryGetBool(root, "autoRefreshOnResume") ?? defaults.AutoRefreshOnResume,
            ConfirmExternalLinks = TryGetBool(root, "confirmExternalLinks") ?? defaults.ConfirmExternalLinks,
        };
    }

    private static DscSensorProperties ExtractSensor(JsonObject root, string uniqueId, string? explicitConfigPath)
    {
        bool enabled = KnownSensorDefaults[uniqueId];
        if (root["enabledSensors"] is JsonObject sensorsObj &&
            sensorsObj.TryGetPropertyValue(uniqueId, out var node) &&
            node is JsonValue val &&
            val.TryGetValue<bool>(out var parsed))
        {
            enabled = parsed;
        }

        return new DscSensorProperties
        {
            ConfigPath = explicitConfigPath,
            UniqueId = uniqueId,
            Enabled = enabled,
        };
    }

    private static JsonObject LoadRootObjectUnlocked(string filePath)
    {
        if (!File.Exists(filePath))
            return new JsonObject();

        var text = File.ReadAllText(filePath);
        if (string.IsNullOrWhiteSpace(text))
            return new JsonObject();

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Settings file '{filePath}' contains invalid JSON: {ex.Message}", ex);
        }

        if (parsed is not JsonObject obj)
            throw new InvalidOperationException($"Settings file '{filePath}' root must be a JSON object.");

        return obj;
    }

    private static void WriteRootObjectUnlocked(string filePath, JsonObject root)
    {
        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        DscFileUtilities.WriteAllTextUtf8NoBomAtomic(filePath, json);
    }

    private static string? TryGetString(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<string>(out var s) ? s : null;

    private static bool? TryGetBool(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<bool>(out var b) ? b : null;

    private static int? TryGetInt(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var node) && node is JsonValue val && val.TryGetValue<int>(out var i) ? i : null;
}
