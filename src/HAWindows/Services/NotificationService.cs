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

            // Handle notification commands (command_*)
            if (message.StartsWith("command_", StringComparison.OrdinalIgnoreCase))
            {
                HandleCommand(message, eventData);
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
                if (data.TryGetProperty("tag", out var tagProp2))
                {
                    var tag = tagProp2.GetString();
                    if (!string.IsNullOrEmpty(tag))
                    {
                        builder.SetTag(tag);
                    }
                }

                // Click URL — stored as argument for OnNotificationInvoked
                if (data.TryGetProperty("url", out var urlProp))
                {
                    var url = urlProp.GetString();
                    if (!string.IsNullOrEmpty(url))
                    {
                        builder.AddArgument("url", url);
                    }
                }
                else if (data.TryGetProperty("clickAction", out var clickProp))
                {
                    var click = clickProp.GetString();
                    if (!string.IsNullOrEmpty(click))
                    {
                        builder.AddArgument("url", click);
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
        // Handle click-to-navigate URL
        if (args.Arguments.TryGetValue("url", out var url) && !string.IsNullOrEmpty(url))
        {
            App.Current.MainWindow?.DispatcherQueue.TryEnqueue(() =>
            {
                if (App.Current.MainWindow is MainWindow mw)
                {
                    mw.BringToFront();
                    // Open external URLs in browser, HA paths in dashboard
                    if (url.StartsWith("http://") || url.StartsWith("https://"))
                    {
                        _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
                    }
                }
            });
        }

        // Handle action buttons
        if (args.Arguments.TryGetValue("action", out var action) && !string.IsNullOrEmpty(action))
        {
            _ = HandleNotificationActionAsync(action);
        }

        // If no action or URL, just bring window to front
        if (!args.Arguments.ContainsKey("action") && !args.Arguments.ContainsKey("url"))
        {
            App.Current.MainWindow?.DispatcherQueue.TryEnqueue(() =>
            {
                App.Current.MainWindow?.BringToFront();
            });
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

    private void HandleCommand(string command, JsonElement eventData)
    {
        try
        {
            var data = eventData.TryGetProperty("data", out var d) ? d : default;

            switch (command.ToLowerInvariant())
            {
                case "command_volume_level":
                    if (data.ValueKind != JsonValueKind.Undefined &&
                        data.TryGetProperty("media_stream", out _) == false)
                    {
                        // Volume level as 0-100 from the command
                    }
                    break;

                case "command_screen_on":
                    // Wake the display
                    SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
                    break;

                case "command_update_sensors":
                    _ = App.Current.SensorManager.UpdateAllSensorsAsync();
                    break;

                case "command_app_lock":
                    // Lock the workstation
                    LockWorkStation();
                    break;

                default:
                    System.Diagnostics.Debug.WriteLine($"Unknown notification command: {command}");
                    break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to handle command {command}: {ex.Message}");
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
}
