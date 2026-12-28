using HAWindows.Models;

namespace HAWindows.Services;

public enum AppActionKind
{
    AskAssist = 0,
    RunQuickAction = 1,
    OpenDashboard = 2,
}

public sealed record ParsedAppAction(
    AppActionKind Kind,
    string? Argument);

/// <summary>
/// Parses and dispatches Windows App Actions URI activations (hawindows://app-action/...).
/// </summary>
public static class AppActionService
{
    public static bool TryParseUri(Uri? uri, out ParsedAppAction? action)
    {
        action = null;
        if (uri == null ||
            !string.Equals(uri.Scheme, "hawindows", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, "app-action", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var verb = uri.AbsolutePath.Trim('/').ToLowerInvariant();
        var query = ParseQueryString(uri.Query);

        switch (verb)
        {
            case "ask-assist":
                query.TryGetValue("prompt", out var prompt);
                action = new ParsedAppAction(AppActionKind.AskAssist, prompt?.Trim());
                return true;

            case "quick-action":
                query.TryGetValue("query", out var q);
                if (string.IsNullOrWhiteSpace(q))
                    query.TryGetValue("id", out q);
                action = new ParsedAppAction(AppActionKind.RunQuickAction, q?.Trim());
                return true;

            case "open-dashboard":
                action = new ParsedAppAction(AppActionKind.OpenDashboard, null);
                return true;

            default:
                return false;
        }
    }

    public static QuickActionItem? FindQuickAction(IEnumerable<QuickActionItem> actions, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return null;

        var trimmed = query.Trim();
        var list = actions as IList<QuickActionItem> ?? actions.ToList();

        return list.FirstOrDefault(a => string.Equals(a.Id, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(a => string.Equals(a.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(a => string.Equals(a.EntityId, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(a => a.DisplayName.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static bool CanInvoke(bool isAuthenticated, bool isAppLocked, bool isKioskActive) =>
        isAuthenticated && !isAppLocked && !isKioskActive;

    private static Dictionary<string, string> ParseQueryString(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
            return result;

        var span = query.StartsWith('?') ? query[1..] : query;
        foreach (var pair in span.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0)
            {
                result[Uri.UnescapeDataString(pair.Replace('+', ' '))] = string.Empty;
            }
            else
            {
                var key = Uri.UnescapeDataString(pair[..idx].Replace('+', ' '));
                var val = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
                result[key] = val;
            }
        }

        return result;
    }
}
