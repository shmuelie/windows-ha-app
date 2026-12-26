using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using HAWindows.Models;
using HAWindows.ViewModels;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace HAWindows.Services;

/// <summary>
/// Handles displaying Windows toast notifications from Home Assistant push messages.
/// </summary>
public sealed partial class NotificationService : INotificationHandler, IAppNotificationService
{
    private static readonly HttpClient ImageClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const int MaxCachedImages = 20;
    private readonly SemaphoreSlim _deliveryLock = new(1, 1);
    private readonly bool _isSupported;
    private string? _pendingUrl;

    public NotificationService()
    {
        try
        {
            _isSupported = AppNotificationManager.IsSupported();
            if (_isSupported)
            {
                // Register for notification activation (must happen before GetActivatedEventArgs)
                AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
                AppNotificationManager.Default.Register();
            }
        }
        catch (Exception ex)
        {
            _isSupported = false;
            System.Diagnostics.Debug.WriteLine($"AppNotificationManager unavailable: {ex.Message}");
        }
    }

    private static void TryApplyAppLogo(AppNotificationBuilder builder)
    {
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
        if (File.Exists(logoPath))
        {
            try { builder.SetAppLogoOverride(new Uri(logoPath), AppNotificationImageCrop.Default); }
            catch { }
        }
    }

    public void FlushPendingNavigation()
    {
        var url = Interlocked.Exchange(ref _pendingUrl, null);
        if (!string.IsNullOrEmpty(url))
        {
            NavigateNotificationUrl(url);
        }
    }

    public void ShowNotification(JsonElement eventData)
    {
        _ = ShowNotificationAsync(eventData.Clone());
    }

    public async Task ShowNotificationAsync(JsonElement eventData)
    {
        await _deliveryLock.WaitAsync();
        try
        {
            await ShowNotificationCoreAsync(eventData);
        }
        finally
        {
            _deliveryLock.Release();
        }
    }

    private async Task ShowNotificationCoreAsync(JsonElement eventData)
    {
        try
        {
            var message = eventData.TryGetProperty("message", out var msgProp)
                ? msgProp.GetString() ?? ""
                : "";

            // Handle clear commands even if push notifications are muted
            if (message == "clear_notification")
            {
                string? clearTag = null;
                string? clearGroup = null;
                if (eventData.TryGetProperty("data", out var clearData))
                {
                    if (clearData.TryGetProperty("tag", out var tagProp))
                        clearTag = tagProp.GetString();
                    if (clearData.TryGetProperty("group", out var groupProp))
                        clearGroup = groupProp.GetString();
                }

                if (!string.IsNullOrEmpty(clearTag) && !string.IsNullOrEmpty(clearGroup))
                    await ClearNotificationAsync(clearTag, clearGroup);
                else if (!string.IsNullOrEmpty(clearTag))
                    await ClearNotificationAsync(clearTag);
                else if (!string.IsNullOrEmpty(clearGroup))
                    await ClearNotificationGroupAsync(clearGroup);
                else
                    await ClearAllNotificationsAsync();
                return;
            }

            // Handle notification commands (command_*)
            if (message.StartsWith("command_", StringComparison.OrdinalIgnoreCase))
            {
                HandleCommand(message, eventData);
                return;
            }

            if (!_isSupported || !App.Current.Settings.Data.NotificationsEnabled)
                return;

            var title = eventData.TryGetProperty("title", out var titleProp)
                ? titleProp.GetString()
                : "Home Assistant";

            var confirmId = eventData.TryGetProperty("hass_confirm_id", out var confirmProp)
                ? confirmProp.GetString()
                : null;

            var builder = new AppNotificationBuilder()
                .AddText(title ?? "Home Assistant")
                .AddText(message);
            TryApplyAppLogo(builder);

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

                        if (string.Equals(actionKey, "URI", StringComparison.OrdinalIgnoreCase) &&
                            action.TryGetProperty("uri", out var uriProp) &&
                            !string.IsNullOrWhiteSpace(uriProp.GetString()))
                        {
                            builder.AddButton(new AppNotificationButton(actionTitle)
                                .AddArgument("url", uriProp.GetString()!));
                        }
                        else
                        {
                            builder.AddButton(new AppNotificationButton(actionTitle)
                                .AddArgument("action", actionKey));
                        }
                    }
                }

                // Image (supports relative HA paths, authenticated HA URLs, and public HTTP/HTTPS URLs)
                if (data.TryGetProperty("image", out var imageProp))
                {
                    var imageUrl = imageProp.GetString();
                    if (!string.IsNullOrEmpty(imageUrl))
                    {
                        var resolvedImageUri = await ResolveNotificationImageUriAsync(imageUrl);
                        if (resolvedImageUri != null)
                        {
                            try { builder.SetInlineImage(resolvedImageUri); }
                            catch { }
                        }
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

    private static async Task<Uri?> ResolveNotificationImageUriAsync(string imageUrl)
    {
        try
        {
            var serverUrl = App.Current.Settings.Data.ServerUrl?.TrimEnd('/');
            bool isHaRelative = imageUrl.StartsWith('/');
            Uri? targetUri;

            if (isHaRelative)
            {
                if (string.IsNullOrEmpty(serverUrl) || !Uri.TryCreate($"{serverUrl}{imageUrl}", UriKind.Absolute, out targetUri))
                    return null;
            }
            else if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out targetUri))
            {
                return null;
            }

            if (targetUri.Scheme is not ("http" or "https"))
                return targetUri.Scheme is "file" or "ms-appx" or "ms-appdata" ? targetUri : null;

            bool isSameOriginAsHa = !string.IsNullOrEmpty(serverUrl) &&
                Uri.TryCreate(serverUrl, UriKind.Absolute, out var haUri) &&
                string.Equals(targetUri.Scheme, haUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(targetUri.Host, haUri.Host, StringComparison.OrdinalIgnoreCase) &&
                targetUri.Port == haUri.Port;

            if (!isHaRelative && !isSameOriginAsHa)
                return targetUri;

            // Download HA-hosted/authenticated image to a local temp file so Toast can display it
            using var req = new HttpRequestMessage(HttpMethod.Get, targetUri);
            var token = await App.Current.TokenService.GetAccessTokenAsync();
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var resp = await ImageClient.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;

            var ext = resp.Content.Headers.ContentType?.MediaType switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                _ => Path.GetExtension(targetUri.AbsolutePath) is { Length: > 0 } pathExt ? pathExt : ".jpg"
            };

            var cacheDir = Path.Combine(Path.GetTempPath(), "HAWindows", "notifications");
            Directory.CreateDirectory(cacheDir);
            PruneImageCache(cacheDir);
            var filePath = Path.Combine(cacheDir, $"{Guid.NewGuid():N}{ext}");
            try
            {
                await using var fs = File.Create(filePath);
                await resp.Content.CopyToAsync(fs);
            }
            catch
            {
                try { File.Delete(filePath); } catch { }
                return null;
            }
            return new Uri(filePath);
        }
        catch
        {
            return null;
        }
    }

    private static void PruneImageCache(string cacheDir)
    {
        try
        {
            var files = new DirectoryInfo(cacheDir)
                .GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            var cutoff = DateTime.UtcNow.AddHours(-24);
            for (int i = 0; i < files.Count; i++)
            {
                if (i >= MaxCachedImages - 1 || files[i].LastWriteTimeUtc < cutoff)
                {
                    try { files[i].Delete(); } catch { }
                }
            }
        }
        catch { }
    }

    public void ShowSimpleNotification(string title, string message)
    {
        if (!_isSupported) return;
        try
        {
            var builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message);
            TryApplyAppLogo(builder);

            AppNotificationManager.Default.Show(builder.BuildNotification());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to show simple notification: {ex.Message}");
        }
    }

    public void ClearNotification(string tag, string? group = null)
    {
        _ = ClearNotificationAsync(tag, group);
    }

    public async Task ClearNotificationAsync(string tag, string? group = null)
    {
        if (!_isSupported) return;
        try
        {
            if (!string.IsNullOrEmpty(group))
                await AppNotificationManager.Default.RemoveByTagAndGroupAsync(tag, group);
            else
                await AppNotificationManager.Default.RemoveByTagAsync(tag);
        }
        catch { }
    }

    public async Task ClearNotificationGroupAsync(string group)
    {
        if (!_isSupported) return;
        try
        {
            await AppNotificationManager.Default.RemoveByGroupAsync(group);
        }
        catch { }
    }

    public void ClearAllNotifications()
    {
        _ = ClearAllNotificationsAsync();
    }

    public async Task ClearAllNotificationsAsync()
    {
        if (!_isSupported) return;
        try
        {
            await AppNotificationManager.Default.RemoveAllAsync();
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
        HandleActivatedArgs(args);
    }

    public void HandleActivatedArgs(AppNotificationActivatedEventArgs args)
    {
        // Handle click-to-navigate URL
        if (args.Arguments.TryGetValue("url", out var url) && !string.IsNullOrEmpty(url))
        {
            NavigateNotificationUrl(url);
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

    private void NavigateNotificationUrl(string url)
    {
        if (App.Current.MainWindow is not MainWindow mainWindow)
        {
            _pendingUrl = url;
            return;
        }

        mainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            mainWindow.BringToFront();
            if (url.StartsWith('/'))
            {
                mainWindow.NavigateToDashboardPath(url);
            }
            else if (Uri.TryCreate(url, UriKind.Absolute, out var targetUri) &&
                     targetUri.Scheme is "http" or "https")
            {
                _ = Windows.System.Launcher.LaunchUriAsync(targetUri);
            }
        });
    }

    private async Task HandleNotificationActionAsync(string action)
    {
        try
        {
            var webhook = App.Current.Webhook;
            await webhook.SendAsync("fire_event", new FireEventData
            {
                EventType = "mobile_app_notification_action",
                EventData = new Dictionary<string, object> { ["action"] = action }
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
                case "command_screen_on":
                    SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
                    break;

                case "command_update_sensors":
                    _ = App.Current.SensorManager.UpdateAllSensorsAsync(forceAll: true);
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

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
}
