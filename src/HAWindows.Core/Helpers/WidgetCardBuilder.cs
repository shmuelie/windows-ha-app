using System.Text;
using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Helpers;

/// <summary>
/// Builds Native AOT-safe Adaptive Card 1.5 JSON payloads for the Windows 11 Widgets Board.
/// </summary>
public static class WidgetCardBuilder
{
    public const int MaxWidgetEntities = 6;

    public static string BuildQuickControlsCardJson(
        string serverName,
        IReadOnlyList<QuickActionItem> actions,
        IReadOnlyDictionary<string, string>? liveStates = null)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            w.WriteString("type", "AdaptiveCard");
            w.WriteString("version", "1.5");

            w.WriteStartArray("body");

            // Header
            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteStartArray("columns");

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "stretch");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", string.IsNullOrWhiteSpace(serverName) ? "Home Assistant" : serverName);
            w.WriteString("weight", "Bolder");
            w.WriteString("size", "Medium");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "auto");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "ActionSet");
            w.WriteStartArray("actions");
            w.WriteStartObject();
            w.WriteString("type", "Action.Execute");
            w.WriteString("title", "Refresh");
            w.WriteString("verb", "ha_refresh");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteEndArray(); // columns
            w.WriteEndObject(); // ColumnSet

            var visible = actions.Where(a => a.PinToWidget).Take(MaxWidgetEntities).ToList();
            if (visible.Count == 0)
            {
                w.WriteStartObject();
                w.WriteString("type", "TextBlock");
                w.WriteString("text", "No pinned quick controls yet. Pin entities from Home Assistant's More Info dialog or Companion App Settings.");
                w.WriteBoolean("wrap", true);
                w.WriteBoolean("isSubtle", true);
                w.WriteEndObject();
            }
            else
            {
                foreach (var item in visible)
                {
                    var stateText = liveStates != null && liveStates.TryGetValue(item.EntityId, out var st)
                        ? st
                        : item.EffectiveService;

                    w.WriteStartObject();
                    w.WriteString("type", "ColumnSet");
                    w.WriteBoolean("separator", true);
                    w.WriteStartArray("columns");

                    // Name & state
                    w.WriteStartObject();
                    w.WriteString("type", "Column");
                    w.WriteString("width", "stretch");
                    w.WriteString("verticalContentAlignment", "Center");
                    w.WriteStartArray("items");
                    w.WriteStartObject();
                    w.WriteString("type", "TextBlock");
                    w.WriteString("text", item.DisplayName);
                    w.WriteString("weight", "Bolder");
                    w.WriteBoolean("wrap", true);
                    w.WriteEndObject();
                    w.WriteStartObject();
                    w.WriteString("type", "TextBlock");
                    w.WriteString("text", stateText);
                    w.WriteString("size", "Small");
                    w.WriteBoolean("isSubtle", true);
                    w.WriteString("spacing", "None");
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // Action button
                    w.WriteStartObject();
                    w.WriteString("type", "Column");
                    w.WriteString("width", "auto");
                    w.WriteString("verticalContentAlignment", "Center");
                    w.WriteStartArray("items");
                    w.WriteStartObject();
                    w.WriteString("type", "ActionSet");
                    w.WriteStartArray("actions");
                    w.WriteStartObject();
                    w.WriteString("type", "Action.Execute");
                    w.WriteString("title", FormatButtonLabel(item, stateText));
                    w.WriteString("verb", "ha_toggle");
                    w.WriteStartObject("data");
                    w.WriteString("actionId", item.Id);
                    w.WriteString("entityId", item.EntityId);
                    w.WriteEndObject();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();

                    w.WriteEndArray(); // columns
                    w.WriteEndObject(); // ColumnSet
                }
            }

            w.WriteEndArray(); // body

            // Footer action to open full dashboard
            w.WriteStartArray("actions");
            w.WriteStartObject();
            w.WriteString("type", "Action.OpenUrl");
            w.WriteString("title", "Open Home Assistant");
            w.WriteString("url", LaunchArguments.DashboardUri);
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string FormatButtonLabel(QuickActionItem item, string stateText)
    {
        if (string.Equals(stateText, "on", StringComparison.OrdinalIgnoreCase))
            return "Turn Off";
        if (string.Equals(stateText, "off", StringComparison.OrdinalIgnoreCase))
            return "Turn On";
        return item.EffectiveService switch
        {
            "press" => "Press",
            "trigger" => "Run",
            "turn_on" => "Activate",
            _ => "Toggle",
        };
    }
}
