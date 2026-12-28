using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HAWindows.Dsc;

public sealed class DscSettingsProperties
{
    [JsonPropertyName("configPath")]
    [Description("Optional path to settings.json. Defaults to %LocalAppData%\\HAWindows\\settings.json.")]
    public string? ConfigPath { get; set; }

    [JsonPropertyName("serverUrl")]
    [Description("Home Assistant server base URL (http:// or https://).")]
    public string? ServerUrl { get; set; }

    [JsonPropertyName("deviceName")]
    [Description("Display name registered for this Windows device in Home Assistant.")]
    public string? DeviceName { get; set; }

    [JsonPropertyName("minimizeToTray")]
    [Description("Keep HA Windows running in the system tray when closing the window.")]
    public bool? MinimizeToTray { get; set; }

    [JsonPropertyName("startMinimized")]
    [Description("Start hidden in the system tray when already signed in.")]
    public bool? StartMinimized { get; set; }

    [JsonPropertyName("locationTrackingEnabled")]
    [Description("Enable periodic Windows Geolocation updates to Home Assistant.")]
    public bool? LocationTrackingEnabled { get; set; }

    [JsonPropertyName("sensorUpdateIntervalSeconds")]
    [Description("Sensor push interval in seconds (minimum 15).")]
    public int? SensorUpdateIntervalSeconds { get; set; }

    [JsonPropertyName("notificationsEnabled")]
    [Description("Enable real-time WebSocket push notifications as Windows toasts.")]
    public bool? NotificationsEnabled { get; set; }

    [JsonPropertyName("appTheme")]
    [Description("Application theme: System, HomeAssistant, Light, or Dark.")]
    public string? AppTheme { get; set; }

    [JsonPropertyName("homeWifiSsid")]
    [Description("Optional Home Wi-Fi SSID used to prefer the local server URL over remote UI URL.")]
    public string? HomeWifiSsid { get; set; }

    [JsonPropertyName("pageZoomPercent")]
    [Description("Dashboard WebView zoom percentage (50 to 200).")]
    public int? PageZoomPercent { get; set; }

    [JsonPropertyName("launchInFullscreen")]
    [Description("Open HA Windows directly in fullscreen mode.")]
    public bool? LaunchInFullscreen { get; set; }

    [JsonPropertyName("kioskLockdownEnabled")]
    [Description("Enable kiosk lockdown mode (locks fullscreen, disables WebView context menus/DevTools, blocks external links, and gates settings).")]
    public bool? KioskLockdownEnabled { get; set; }

    [JsonPropertyName("keepScreenOn")]
    [Description("Prevent Windows display sleep while HA Windows is open.")]
    public bool? KeepScreenOn { get; set; }

    [JsonPropertyName("rememberLastPage")]
    [Description("Reopen the last visited Home Assistant dashboard path on launch.")]
    public bool? RememberLastPage { get; set; }

    [JsonPropertyName("autoRefreshOnResume")]
    [Description("Automatically reload the dashboard after extended inactivity or sleep.")]
    public bool? AutoRefreshOnResume { get; set; }

    [JsonPropertyName("confirmExternalLinks")]
    [Description("Prompt for confirmation before launching external links outside Home Assistant.")]
    public bool? ConfirmExternalLinks { get; set; }
}

public sealed class DscSensorProperties
{
    [JsonPropertyName("configPath")]
    [Description("Optional path to settings.json. Defaults to %LocalAppData%\\HAWindows\\settings.json.")]
    public string? ConfigPath { get; set; }

    [JsonPropertyName("uniqueId")]
    [Description("Unique identifier of the Windows device sensor (for example, battery_level).")]
    public string UniqueId { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    [Description("Whether the sensor is enabled and reported to Home Assistant.")]
    public bool? Enabled { get; set; }
}

[JsonSerializable(typeof(DscSettingsProperties))]
[JsonSerializable(typeof(DscSensorProperties))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
public partial class DscJsonContext : JsonSerializerContext;

internal static class DscSchemaHelper
{
    public const string Draft202012SchemaUri = "https://json-schema.org/draft/2020-12/schema";

    public static string GenerateSettingsSchema()
    {
        return ExportSchema(
            DscJsonContext.Default.DscSettingsProperties,
            title: "Shmuelie.HAWindows/Settings",
            description: "Manage non-secret HA Windows application preferences.",
            customize: root =>
            {
                if (root["properties"] is JsonObject props)
                {
                    if (props["sensorUpdateIntervalSeconds"] is JsonObject interval)
                    {
                        interval["minimum"] = 15;
                    }

                    if (props["appTheme"] is JsonObject theme)
                    {
                        theme["enum"] = new JsonArray("System", "HomeAssistant", "Light", "Dark");
                    }

                    if (props["pageZoomPercent"] is JsonObject zoom)
                    {
                        zoom["minimum"] = 50;
                        zoom["maximum"] = 200;
                    }
                }
            });
    }

    public static string GenerateSensorSchema()
    {
        return ExportSchema(
            DscJsonContext.Default.DscSensorProperties,
            title: "Shmuelie.HAWindows/Sensor",
            description: "Manage enablement of an individual HA Windows device sensor.",
            customize: root =>
            {
                root["required"] = new JsonArray("uniqueId");
                if (root["properties"] is JsonObject props &&
                    props["uniqueId"] is JsonObject uniqueIdProp)
                {
                    var sensorIds = HAWindows.Models.AppSettings.CreateDefaultEnabledSensors()
                        .Keys
                        .OrderBy(k => k, StringComparer.Ordinal)
                        .Select(k => JsonValue.Create(k))
                        .ToArray();
                    uniqueIdProp["enum"] = new JsonArray(sensorIds);
                }
            });
    }

    private static string ExportSchema(
        JsonTypeInfo typeInfo,
        string title,
        string description,
        Action<JsonObject>? customize = null)
    {
        var exporterOptions = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (ctx, node) =>
            {
                if (node is JsonObject obj && ctx.PropertyInfo is not null)
                {
                    var desc = ctx.PropertyInfo.AttributeProvider?
                        .GetCustomAttributes(typeof(DescriptionAttribute), inherit: true)
                        .OfType<DescriptionAttribute>()
                        .FirstOrDefault()?.Description;
                    if (!string.IsNullOrWhiteSpace(desc))
                    {
                        obj["description"] = desc;
                    }
                }
                return node;
            },
        };

        var schemaNode = JsonSchemaExporter.GetJsonSchemaAsNode(typeInfo, exporterOptions) as JsonObject
            ?? new JsonObject();

        // Ensure canonical Draft 2020-12 header and closed object schema
        var ordered = new JsonObject
        {
            ["$schema"] = Draft202012SchemaUri,
            ["title"] = title,
            ["description"] = description,
        };

        foreach (var kvp in schemaNode.ToList())
        {
            if (kvp.Key is "$schema" or "title" or "description")
                continue;
            schemaNode.Remove(kvp.Key);
            ordered[kvp.Key] = kvp.Value;
        }

        ordered["additionalProperties"] = false;
        customize?.Invoke(ordered);

        return ordered.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
