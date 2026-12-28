using HAWindows.Models;

namespace HAWindows.Services;

public sealed record SharedPayload(
    string? Title,
    string? Description,
    string? Text,
    string? Url,
    IReadOnlyList<string> FileNames)
{
    public bool HasContent =>
        !string.IsNullOrWhiteSpace(Title) ||
        !string.IsNullOrWhiteSpace(Text) ||
        !string.IsNullOrWhiteSpace(Url) ||
        FileNames.Count > 0;
}

/// <summary>
/// Normalizes Windows Share Target payloads and routes them to Home Assistant events, Assist, or Dashboard.
/// </summary>
public static class ShareTargetService
{
    public const string DefaultEventType = "hawindows_share";
    public const int MaxTextLength = 4000;

    public static SharedPayload Normalize(
        string? title,
        string? description,
        string? text,
        Uri? webLink,
        IEnumerable<string>? fileNames = null)
    {
        var cleanTitle = Clean(title, 256);
        var cleanDescription = Clean(description, 512);
        var cleanText = Clean(text, MaxTextLength);
        string? cleanUrl = null;

        if (webLink != null && webLink.IsAbsoluteUri && webLink.Scheme is "http" or "https")
        {
            cleanUrl = webLink.AbsoluteUri;
        }
        else if (!string.IsNullOrWhiteSpace(cleanText) &&
                 Uri.TryCreate(cleanText, UriKind.Absolute, out var parsedFromText) &&
                 parsedFromText.Scheme is "http" or "https")
        {
            cleanUrl = parsedFromText.AbsoluteUri;
        }

        var files = (fileNames ?? [])
            .Select(f => Clean(Path.GetFileName(f), 256))
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        return new SharedPayload(cleanTitle, cleanDescription, cleanText, cleanUrl, files);
    }

    public static bool TryGetTrustedDashboardPath(
        SharedPayload payload,
        IEnumerable<string?> serverUrls,
        out string? relativePath)
    {
        relativePath = null;
        if (string.IsNullOrWhiteSpace(payload.Url) ||
            !Uri.TryCreate(payload.Url, UriKind.Absolute, out var target))
        {
            return false;
        }

        foreach (var rawServer in serverUrls)
        {
            if (string.IsNullOrWhiteSpace(rawServer) ||
                !Uri.TryCreate(rawServer.Trim(), UriKind.Absolute, out var server))
            {
                continue;
            }

            if (string.Equals(target.Scheme, server.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(target.Host, server.Host, StringComparison.OrdinalIgnoreCase) &&
                target.Port == server.Port)
            {
                relativePath = string.IsNullOrEmpty(target.AbsolutePath) ? "/" : target.AbsolutePath + target.Query;
                return true;
            }
        }

        return false;
    }

    public static string BuildAssistPrompt(SharedPayload payload)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(payload.Title))
            parts.Add(payload.Title!);
        if (!string.IsNullOrWhiteSpace(payload.Text) &&
            !string.Equals(payload.Text, payload.Title, StringComparison.OrdinalIgnoreCase))
            parts.Add(payload.Text!);
        if (!string.IsNullOrWhiteSpace(payload.Url) &&
            !string.Equals(payload.Url, payload.Text, StringComparison.OrdinalIgnoreCase))
            parts.Add(payload.Url!);
        if (payload.FileNames.Count > 0)
            parts.Add($"Files: {string.Join(", ", payload.FileNames)}");

        return string.Join(" — ", parts);
    }

    public static Dictionary<string, object> BuildEventData(SharedPayload payload)
    {
        var data = new Dictionary<string, object>
        {
            ["source"] = "windows_share_target",
        };

        if (!string.IsNullOrWhiteSpace(payload.Title))
            data["title"] = payload.Title!;
        if (!string.IsNullOrWhiteSpace(payload.Description))
            data["description"] = payload.Description!;
        if (!string.IsNullOrWhiteSpace(payload.Text))
            data["text"] = payload.Text!;
        if (!string.IsNullOrWhiteSpace(payload.Url))
            data["url"] = payload.Url!;
        if (payload.FileNames.Count > 0)
        {
            data["file_count"] = payload.FileNames.Count;
            data["file_names"] = string.Join(", ", payload.FileNames);
        }

        return data;
    }

    public static async Task<bool> FireShareEventAsync(
        WebhookService webhook,
        SharedPayload payload,
        CancellationToken ct = default)
    {
        if (!payload.HasContent)
            return false;

        var result = await webhook.SendAsync("fire_event", new FireEventData
        {
            EventType = DefaultEventType,
            EventData = BuildEventData(payload),
        });

        return result != null;
    }

    private static string? Clean(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length > maxLen ? trimmed[..maxLen] : trimmed;
    }
}
