using System.Xml.Linq;
using HAWindows.Services;

namespace HAWindows.Helpers;

/// <summary>
/// Builds AOT-safe Windows ToastGeneric XML payloads for inbox WinRT ToastNotificationManager.
/// </summary>
public static class ToastNotificationXmlBuilder
{
    public const int MaxTagOrGroupLength = 64;
    public const int MaxToastActions = 5;

    public static string? NormalizeTagOrGroup(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= MaxTagOrGroupLength
            ? trimmed
            : trimmed[..MaxTagOrGroupLength];
    }

    public static string BuildSimple(string title, string message, Uri? appLogoUri = null)
    {
        var binding = new XElement("binding",
            new XAttribute("template", "ToastGeneric"),
            new XElement("text", title ?? string.Empty),
            new XElement("text", message ?? string.Empty));

        if (appLogoUri != null)
        {
            binding.Add(new XElement("image",
                new XAttribute("placement", "appLogoOverride"),
                new XAttribute("src", appLogoUri.AbsoluteUri)));
        }

        var toast = new XElement("toast", new XElement("visual", binding));
        return toast.ToString(SaveOptions.DisableFormatting);
    }

    public static string Build(
        ParsedNotification parsed,
        Uri? appLogoUri = null,
        Uri? inlineImageUri = null)
    {
        ArgumentNullException.ThrowIfNull(parsed);

        var toast = new XElement("toast");

        var launch = ToastActivationArguments.Encode(
            url: parsed.ClickUrl,
            confirmId: parsed.ConfirmId);
        if (!string.IsNullOrEmpty(launch))
        {
            toast.Add(new XAttribute("launch", launch));
        }

        var scenario = parsed.Priority switch
        {
            NotificationPriority.Alarm => "alarm",
            NotificationPriority.High => "urgent",
            NotificationPriority.Reminder => "reminder",
            _ => null,
        };
        if (scenario != null)
        {
            toast.Add(new XAttribute("scenario", scenario));
        }

        if (parsed.IsSticky)
        {
            toast.Add(new XAttribute("duration", "long"));
        }

        var binding = new XElement("binding", new XAttribute("template", "ToastGeneric"));
        binding.Add(new XElement("text", parsed.Title));

        if (!string.IsNullOrWhiteSpace(parsed.Subtitle))
        {
            binding.Add(new XElement("text", parsed.Subtitle));
        }

        binding.Add(new XElement("text", parsed.Message));

        if (appLogoUri != null)
        {
            binding.Add(new XElement("image",
                new XAttribute("placement", "appLogoOverride"),
                new XAttribute("src", appLogoUri.AbsoluteUri)));
        }

        if (inlineImageUri != null)
        {
            binding.Add(new XElement("image",
                new XAttribute("src", inlineImageUri.AbsoluteUri)));
        }

        toast.Add(new XElement("visual", binding));

        if (parsed.Actions.Count > 0)
        {
            var actionsElement = new XElement("actions");
            var cappedActions = parsed.Actions.Take(MaxToastActions).ToList();

            // Windows Toast XML requires <input> elements before <action> elements.
            var firstReply = cappedActions.FirstOrDefault(a => a.IsReply);
            if (firstReply != null)
            {
                actionsElement.Add(new XElement("input",
                    new XAttribute("id", ToastActivationArguments.ReplyTextInputId),
                    new XAttribute("type", "text"),
                    new XAttribute("placeHolderContent", firstReply.ReplyPlaceholder ?? "Type a reply..."),
                    new XAttribute("title", firstReply.Title)));
            }

            foreach (var action in cappedActions)
            {
                if (action.IsReply)
                {
                    actionsElement.Add(new XElement("action",
                        new XAttribute("content", action.Title),
                        new XAttribute("arguments", ToastActivationArguments.Encode(action: action.Action)),
                        new XAttribute("hint-inputId", ToastActivationArguments.ReplyTextInputId)));
                }
                else if (string.Equals(action.Action, "URI", StringComparison.OrdinalIgnoreCase) &&
                         !string.IsNullOrWhiteSpace(action.Uri))
                {
                    actionsElement.Add(new XElement("action",
                        new XAttribute("content", action.Title),
                        new XAttribute("arguments", ToastActivationArguments.Encode(url: action.Uri))));
                }
                else
                {
                    actionsElement.Add(new XElement("action",
                        new XAttribute("content", action.Title),
                        new XAttribute("arguments", ToastActivationArguments.Encode(action: action.Action))));
                }
            }

            toast.Add(actionsElement);
        }

        if (parsed.IsSilent)
        {
            toast.Add(new XElement("audio", new XAttribute("silent", "true")));
        }

        return toast.ToString(SaveOptions.DisableFormatting);
    }
}
