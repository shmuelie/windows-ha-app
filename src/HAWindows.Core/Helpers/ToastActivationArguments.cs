using System.Text;

namespace HAWindows.Helpers;

public sealed record ParsedToastActivation(
    string? Url,
    string? Action,
    string? ConfirmId,
    string? ReplyText)
{
    public static ParsedToastActivation Empty { get; } = new(null, null, null, null);

    public bool HasActionOrUrl =>
        !string.IsNullOrEmpty(Action) || !string.IsNullOrEmpty(Url);
}

/// <summary>
/// Encodes and parses Windows toast launch/action argument payloads.
/// </summary>
public static class ToastActivationArguments
{
    public const string UrlKey = "url";
    public const string ActionKey = "action";
    public const string ConfirmIdKey = "confirm_id";
    public const string ReplyTextInputId = "reply_text";

    public static string Encode(string? action = null, string? url = null, string? confirmId = null)
    {
        var sb = new StringBuilder();
        AppendPair(sb, ActionKey, action);
        AppendPair(sb, UrlKey, url);
        AppendPair(sb, ConfirmIdKey, confirmId);
        return sb.ToString();
    }

    public static ParsedToastActivation Parse(
        string? rawArguments,
        IReadOnlyDictionary<string, string>? userInput = null)
    {
        string? url = null;
        string? action = null;
        string? confirmId = null;

        if (!string.IsNullOrWhiteSpace(rawArguments))
        {
            foreach (var segment in rawArguments.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eqIndex = segment.IndexOf('=');
                if (eqIndex <= 0)
                    continue;

                var key = UnescapeSafe(segment[..eqIndex]);
                var value = UnescapeSafe(segment[(eqIndex + 1)..]);
                if (string.IsNullOrEmpty(value))
                    continue;

                switch (key)
                {
                    case UrlKey:
                        url = value;
                        break;
                    case ActionKey:
                        action = value;
                        break;
                    case ConfirmIdKey:
                        confirmId = value;
                        break;
                }
            }
        }

        string? replyText = null;
        if (userInput != null && userInput.TryGetValue(ReplyTextInputId, out var input))
        {
            replyText = input;
        }

        return new ParsedToastActivation(url, action, confirmId, replyText);
    }

    public static ParsedToastActivation FromDictionary(
        IDictionary<string, string>? arguments,
        IDictionary<string, string>? userInput = null)
    {
        string? url = null;
        string? action = null;
        string? confirmId = null;

        if (arguments != null)
        {
            if (arguments.TryGetValue(UrlKey, out var u) && !string.IsNullOrEmpty(u))
                url = u;
            if (arguments.TryGetValue(ActionKey, out var a) && !string.IsNullOrEmpty(a))
                action = a;
            if (arguments.TryGetValue(ConfirmIdKey, out var c) && !string.IsNullOrEmpty(c))
                confirmId = c;
        }

        string? replyText = null;
        if (userInput != null && userInput.TryGetValue(ReplyTextInputId, out var input))
        {
            replyText = input;
        }

        return new ParsedToastActivation(url, action, confirmId, replyText);
    }

    private static void AppendPair(StringBuilder sb, string key, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;

        if (sb.Length > 0)
            sb.Append('&');

        sb.Append(Uri.EscapeDataString(key));
        sb.Append('=');
        sb.Append(Uri.EscapeDataString(value));
    }

    private static string UnescapeSafe(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }
}
