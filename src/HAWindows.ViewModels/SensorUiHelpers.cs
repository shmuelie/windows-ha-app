using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HAWindows.Sensors;

namespace HAWindows.ViewModels;

public enum SensorStatusFilter
{
    All = 0,
    Enabled = 1,
    Disabled = 2,
}

public sealed class SensorCategoryGroup
{
    public string Category { get; }
    public ObservableCollection<SensorItemViewModel> Items { get; } = new();
    public string Summary { get; set; } = "";

    public SensorCategoryGroup(string category)
    {
        Category = category;
    }
}

public sealed record SensorAttributeItem(string Key, string Value);

public static class SensorFormatting
{
    public static string MapIconToGlyph(string? mdiIcon, string uniqueId) => uniqueId switch
    {
        "battery_level" or "battery_state" => "\uE83F",
        "power_source" or "power_plan" => "\uE945",
        "energy_saver" => "\uEBC0",
        "pending_reboot" => "\uE777",
        "network_type" => "\uE968",
        "wifi_ssid" or "wifi_signal" => "\uE701",
        "bluetooth_state" or "bluetooth_connected_devices" => "\uE702",
        "cpu_usage" => "\uE950",
        "memory_usage" or "memory_available" => "\uE964",
        "storage_free" or "storage_used_percent" => "\uEDA2",
        "display_count" or "primary_display_resolution" or "display_hdr" => "\uE7F4",
        "display_brightness" => "\uE706",
        "night_light" => "\uE708",
        "dynamic_lighting_devices" => "\uE781",
        "audio_output" => "\uE7F5",
        "audio_input" or "microphone_in_use" => "\uE720",
        "audio_volume" => "\uE767",
        "audio_muted" => "\uE74F",
        "media_session" => "\uE8D6",
        "camera_in_use" => "\uE722",
        "active_window" => "\uE737",
        "screen_state" => "\uE72E",
        "user_active" or "human_presence" => "\uE77B",
        "ambient_light" => "\uE706",
        "focus_assist" => "\uE708",
        "uptime" => "\uE823",
        "process_count" => "\uE9D9",
        "current_user" => "\uE77B",
        "app_version" => "\uE946",
        "system_theme" => "\uE790",
        _ => "\uE957",
    };

    public static string FormatState(ISensor sensor, object? state)
    {
        if (state is null)
            return "Unknown";

        if (state is bool b)
        {
            return sensor.UniqueId switch
            {
                "microphone_in_use" or "camera_in_use" => b ? "In Use" : "Idle",
                "user_active" => b ? "Active" : "Away",
                "human_presence" => b ? "Present" : "Not Present",
                "audio_muted" => b ? "Muted" : "Unmuted",
                "pending_reboot" => b ? "Reboot Required" : "Up to Date",
                _ => b ? "On" : "Off",
            };
        }

        var text = state.ToString() ?? "Unknown";
        if (string.IsNullOrWhiteSpace(text))
            return "Unknown";

        if (!string.IsNullOrEmpty(sensor.UnitOfMeasurement) &&
            !string.Equals(text, "unknown", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(text, "error", StringComparison.OrdinalIgnoreCase))
        {
            return sensor.UnitOfMeasurement == "%"
                ? $"{text}%"
                : $"{text} {sensor.UnitOfMeasurement}";
        }

        return text;
    }
}
