using System.Text.Json;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace HAWindows.Services;

/// <summary>
/// Handles displaying Windows toast notifications from Home Assistant push messages.
/// </summary>
public sealed class NotificationService
{
    public NotificationService()
    {
        // Register for notification activation
        AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
        AppNotificationManager.Default.Register();
    }

    public void ShowNotification(JsonElement eventData)
    {
        try
        {
            var message = eventData.TryGetProperty("message", out var msgProp)
                ? msgProp.GetString() ?? ""
                : "";

            // Handle clear commands
            if (message == "clear_notification")
            {
                if (eventData.TryGetProperty("data", out var clearData) &&
                    clearData.TryGetProperty("tag", out var tagProp))
                {
                    ClearNotification(tagProp.GetString() ?? "");
                }
                else
                {
                    ClearAllNotifications();
                }
                return;
            }

            var title = eventData.TryGetProperty("title", out var titleProp)
                ? titleProp.GetString()
                : "Home Assistant";

            var confirmId = eventData.TryGetProperty("hass_confirm_id", out var confirmProp)
                ? confirmProp.GetString()
                : null;

            var builder = new AppNotificationBuilder()
                .AddText(title ?? "Home Assistant")
                .AddText(message);

            // Handle actionable notifications
            if (eventData.TryGetProperty("data", out var data))
            {
                // Actions
                if (data.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
                {
                    foreach (var action in actions.EnumerateArray())
                    {
                        var actionTitle = action.TryGetProperty("title", out var at)
                            ? at.GetString() ?? "Action"
                            : "Action";
                        var actionKey = action.TryGetProperty("action", out var ak)
                            ? ak.GetString() ?? ""
                            : "";

                        builder.AddButton(new AppNotificationButton(actionTitle)
                            .AddArgument("action", actionKey));
                    }
                }

                // Image
                if (data.TryGetProperty("image", out var imageProp))
                {
                    var imageUrl = imageProp.GetString();
                    if (!string.IsNullOrEmpty(imageUrl))
                    {
                        try
                        {
                            builder.SetInlineImage(new Uri(imageUrl));
                        }
                        catch { }
                    }
                }

                // Group
                if (data.TryGetProperty("group", out var groupProp))
                {
                    var group = groupProp.GetString();
                    if (!string.IsNullOrEmpty(group))
                    {
                        builder.SetGroup(group);
                    }
                }
                // Tag (for replacing/clearing individual notifications)
                if (data.TryGetProperty("tag", out var tagProp))
                {
                    var tag = tagProp.GetString();
                    if (!string.IsNullOrEmpty(tag))
                    {
                        builder.SetTag(tag);
                    }
                }
            }

            // Add confirm_id argument if present
            if (!string.IsNullOrEmpty(confirmId))
            {
                builder.AddArgument("confirm_id", confirmId);
            }

            var notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);

            // Auto-confirm if needed
            if (!string.IsNullOrEmpty(confirmId))
            {
                _ = ConfirmNotificationAsync(confirmId);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to show notification: {ex.Message}");
        }
    }

    public void ShowSimpleNotification(string title, string message)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message);

            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to show simple notification: {ex.Message}");
        }
    }

    public void ClearNotification(string tag)
    {
        try
        {
            AppNotificationManager.Default.RemoveByTagAsync(tag).AsTask().ConfigureAwait(false);
        }
        catch { }
    }

    public void ClearAllNotifications()
    {
        try
        {
            AppNotificationManager.Default.RemoveAllAsync().AsTask().ConfigureAwait(false);
        }
        catch { }
    }

    private async Task ConfirmNotificationAsync(string confirmId)
    {
        try
        {
            var webSocket = App.Current.WebSocket;
            await webSocket.ConfirmNotificationAsync(confirmId);
        }
        catch { }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        // Handle notification actions
        if (args.Arguments.TryGetValue("action", out var action))
        {
            System.Diagnostics.Debug.WriteLine($"Notification action: {action}");
            // Fire event back to HA
            _ = HandleNotificationActionAsync(action);
        }
    }

    private async Task HandleNotificationActionAsync(string action)
    {
        try
        {
            var webhook = App.Current.Webhook;
            await webhook.SendAsync("fire_event", new
            {
                event_type = "mobile_app_notification_action",
                event_data = new { action }
            });
        }
        catch { }
    }
}
