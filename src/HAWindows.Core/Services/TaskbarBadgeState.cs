namespace HAWindows.Services;

public enum TaskbarBadgeKind
{
    None = 0,
    Count = 1,
    Error = 2,
}

public sealed record TaskbarBadgeSnapshot(
    TaskbarBadgeKind Kind,
    int Count,
    string? Glyph,
    string TooltipText);

/// <summary>
/// Resolves taskbar badge and tray tooltip state from connection status and unread notification count.
/// </summary>
public static class TaskbarBadgeResolver
{
    public const string DefaultTooltip = "HA Windows - Home Assistant";

    public static TaskbarBadgeSnapshot Resolve(
        bool enabled,
        bool isAuthenticated,
        bool isConnected,
        int unreadCount)
    {
        if (!enabled || !isAuthenticated)
            return new TaskbarBadgeSnapshot(TaskbarBadgeKind.None, 0, null, DefaultTooltip);

        if (!isConnected)
        {
            return new TaskbarBadgeSnapshot(
                TaskbarBadgeKind.Error,
                0,
                "error",
                "HA Windows - Disconnected (reconnecting...)");
        }

        if (unreadCount > 0)
        {
            int clamped = Math.Min(unreadCount, 99);
            string suffix = unreadCount == 1 ? "notification" : "notifications";
            return new TaskbarBadgeSnapshot(
                TaskbarBadgeKind.Count,
                clamped,
                null,
                $"HA Windows - {unreadCount} unread {suffix}");
        }

        return new TaskbarBadgeSnapshot(TaskbarBadgeKind.None, 0, null, DefaultTooltip);
    }

    public static string? BuildBadgeXml(TaskbarBadgeSnapshot snapshot) => snapshot.Kind switch
    {
        TaskbarBadgeKind.Error when !string.IsNullOrEmpty(snapshot.Glyph) =>
            $"<badge value=\"{snapshot.Glyph}\"/>",
        TaskbarBadgeKind.Count when snapshot.Count > 0 =>
            $"<badge value=\"{Math.Clamp(snapshot.Count, 1, 99)}\"/>",
        _ => null,
    };
}
