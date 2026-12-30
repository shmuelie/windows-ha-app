using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using HAWindows.Models;
using HAWindows.Sensors;
using HAWindows.ViewModels;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Media.Control;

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
            var parsed = NotificationPayloadParser.Parse(eventData);

            // Handle clear commands even if push notifications are muted
            if (parsed.IsClearCommand)
            {
                if (!string.IsNullOrEmpty(parsed.Tag) && !string.IsNullOrEmpty(parsed.Group))
                    await ClearNotificationAsync(parsed.Tag, parsed.Group);
                else if (!string.IsNullOrEmpty(parsed.Tag))
                    await ClearNotificationAsync(parsed.Tag);
                else if (!string.IsNullOrEmpty(parsed.Group))
                    await ClearNotificationGroupAsync(parsed.Group);
                else
                    await ClearAllNotificationsAsync();
                return;
            }

            // Handle remote commands (command_* and request_location_update)
            if (parsed.IsRemoteCommand)
            {
                var allowed = RemoteCommandPolicy.IsAllowed(
                    App.Current.Settings.Data,
                    parsed.Message,
                    parsed.CommandArg,
                    out var blockReason);
                await App.Current.NotificationHistory.RecordAsync(new NotificationHistoryEntry
                {
                    Kind = "command",
                    Title = parsed.Message,
                    Message = parsed.CommandArg ?? parsed.MediaCommand ?? parsed.VolumeLevel?.ToString() ?? parsed.BrightnessLevel?.ToString() ?? "",
                    Tag = parsed.Tag,
                    Group = parsed.Group,
                    Priority = parsed.Priority.ToString().ToLowerInvariant(),
                    WasBlocked = !allowed,
                });

                if (allowed)
                {
                    HandleCommand(parsed);
                }
                else
                {
                    App.Current.Logger.Warning("Notifications", $"Blocked remote command '{parsed.Message}' ({blockReason ?? "not allowed"}).");
                }
                return;
            }

            if (!_isSupported || !App.Current.Settings.Data.NotificationsEnabled)
                return;

            await App.Current.NotificationHistory.RecordAsync(new NotificationHistoryEntry
            {
                Kind = "notification",
                Title = parsed.Title,
                Subtitle = parsed.Subtitle,
                Message = parsed.Message,
                Tag = parsed.Tag,
                Group = parsed.Group,
                Priority = parsed.Priority.ToString().ToLowerInvariant(),
            });

            var builder = new AppNotificationBuilder()
                .AddText(parsed.Title);

            if (!string.IsNullOrWhiteSpace(parsed.Subtitle))
                builder.AddText(parsed.Subtitle);

            builder.AddText(parsed.Message);
            TryApplyAppLogo(builder);

            // Priority / Scenario
            switch (parsed.Priority)
            {
                case NotificationPriority.Alarm:
                    builder.SetScenario(AppNotificationScenario.Alarm);
                    break;
                case NotificationPriority.High:
                    builder.SetScenario(AppNotificationScenario.Urgent);
                    break;
                case NotificationPriority.Reminder:
                    builder.SetScenario(AppNotificationScenario.Reminder);
                    break;
            }

            if (parsed.IsSilent)
                builder.MuteAudio();

            if (parsed.IsSticky)
                builder.SetDuration(AppNotificationDuration.Long);

            // Actions (including inline REPLY text box and URI buttons)
            bool addedReplyBox = false;
            foreach (var action in parsed.Actions)
            {
                if (action.IsReply)
                {
                    if (!addedReplyBox)
                    {
                        builder.AddTextBox("reply_text", action.ReplyPlaceholder ?? "Type a reply...", action.Title);
                        addedReplyBox = true;
                    }
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .SetInputId("reply_text")
                        .AddArgument("action", action.Action));
                }
                else if (string.Equals(action.Action, "URI", StringComparison.OrdinalIgnoreCase) &&
                         !string.IsNullOrWhiteSpace(action.Uri))
                {
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .AddArgument("url", action.Uri));
                }
                else
                {
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .AddArgument("action", action.Action));
                }
            }

            // Image
            if (!string.IsNullOrEmpty(parsed.ImageUrl))
            {
                var resolvedImageUri = await ResolveNotificationImageUriAsync(parsed.ImageUrl);
                if (resolvedImageUri != null)
                {
                    try { builder.SetInlineImage(resolvedImageUri); }
                    catch { }
                }
            }

            if (!string.IsNullOrEmpty(parsed.Group))
                builder.SetGroup(parsed.Group);

            if (!string.IsNullOrEmpty(parsed.Tag))
                builder.SetTag(parsed.Tag);

            if (!string.IsNullOrEmpty(parsed.ClickUrl))
                builder.AddArgument("url", parsed.ClickUrl);

            if (!string.IsNullOrEmpty(parsed.ConfirmId))
                builder.AddArgument("confirm_id", parsed.ConfirmId);

            var notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
            if (!parsed.IsSilent)
            {
                App.Current.NotificationHistory.IncrementUnread();
            }

            if (!string.IsNullOrEmpty(parsed.ConfirmId))
            {
                _ = ConfirmNotificationAsync(parsed.ConfirmId);
            }
        }
        catch (Exception ex)
        {
            App.Current.Logger.Error("Notifications", "Failed to show notification", ex);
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
        App.Current.NotificationHistory.MarkAllRead();

        // Handle click-to-navigate URL
        if (args.Arguments.TryGetValue("url", out var url) && !string.IsNullOrEmpty(url))
        {
            NavigateNotificationUrl(url);
        }

        // Handle action buttons (including inline REPLY text)
        if (args.Arguments.TryGetValue("action", out var action) && !string.IsNullOrEmpty(action))
        {
            string? replyText = null;
            if (args.UserInput != null && args.UserInput.TryGetValue("reply_text", out var input))
                replyText = input;

            _ = HandleNotificationActionAsync(action, replyText);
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
                if (!App.Current.KioskState.SuppressExternalNavigation)
                    _ = Windows.System.Launcher.LaunchUriAsync(targetUri);
            }
        });
    }

    private async Task HandleNotificationActionAsync(string action, string? replyText = null)
    {
        try
        {
            var eventData = new Dictionary<string, object> { ["action"] = action };
            if (replyText != null)
            {
                eventData["reply_text"] = replyText;
            }

            var webhook = App.Current.Webhook;
            await webhook.SendAsync("fire_event", new FireEventData
            {
                EventType = "mobile_app_notification_action",
                EventData = eventData
            });
        }
        catch { }
    }

    private void HandleCommand(ParsedNotification parsed)
    {
        try
        {
            switch (parsed.Message.ToLowerInvariant())
            {
                case "request_location_update":
                    _ = App.Current.Location.SendSingleLocationAsync();
                    break;

                case "command_webview":
                    if (!string.IsNullOrWhiteSpace(parsed.CommandArg))
                        NavigateNotificationUrl(parsed.CommandArg);
                    break;

                case "command_volume_level":
                    if (parsed.VolumeLevel is int pct)
                        AudioVolumeSensor.TrySetSystemVolume(pct);
                    break;

                case "command_audio_mute":
                    AudioVolumeSensor.TrySetSystemMute(RemoteCommandPolicy.ParseMuteAction(parsed.CommandArg));
                    break;

                case "command_brightness":
                case "command_screen_brightness_level":
                    if (parsed.BrightnessLevel is int brightness)
                        DisplayBrightnessSensor.TrySetBrightness(brightness);
                    break;

                case "command_media":
                    if (!string.IsNullOrWhiteSpace(parsed.MediaCommand))
                        _ = HandleMediaCommandAsync(parsed.MediaCommand);
                    break;

                case "command_screen_on":
                    SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
                    break;

                case "command_display_off":
                    _ = PostMessageW(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
                    break;

                case "command_sleep":
                    _ = SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
                    break;

                case "command_hibernate":
                    _ = SetSuspendState(hibernate: true, forceCritical: false, disableWakeEvent: false);
                    break;

                case "command_shutdown":
                    TriggerShutdownOrRestart(restart: false, parsed.CommandArg);
                    break;

                case "command_restart":
                    TriggerShutdownOrRestart(restart: true, parsed.CommandArg);
                    break;

                case "command_launch_app":
                    if (RemoteCommandPolicy.TryResolveAllowlistedApp(
                        App.Current.Settings.Data.AllowedRemoteLaunchApps,
                        parsed.CommandArg,
                        out var exePath) &&
                        !string.IsNullOrWhiteSpace(exePath) &&
                        File.Exists(exePath))
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exePath)
                        {
                            UseShellExecute = false,
                        });
                    }
                    break;

                case "command_dynamic_lighting":
                    if (parsed.DynamicLighting != null)
                        _ = App.Current.DynamicLighting.ApplyCommandAsync(parsed.DynamicLighting);
                    break;

                case "command_play_media":
                    if (parsed.PlayMedia != null)
                        _ = App.Current.MediaPlayback.PlayMediaAsync(parsed.PlayMedia);
                    break;

                case "tts":
                    if (parsed.Tts != null)
                        _ = App.Current.MediaPlayback.SpeakTtsAsync(parsed.Tts);
                    break;

                case "command_keep_screen_on":
                    if (string.Equals(parsed.CommandArg, "off", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parsed.CommandArg, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        SetThreadExecutionState(ES_CONTINUOUS);
                    }
                    else
                    {
                        SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
                    }
                    break;

                case "command_update_sensors":
                    _ = App.Current.SensorManager.UpdateAllSensorsAsync(forceAll: true);
                    break;

                case "command_app_lock":
                    LockWorkStation();
                    break;

                default:
                    App.Current.Logger.Warning("Notifications", $"Unknown notification command: {parsed.Message}");
                    break;
            }
        }
        catch (Exception ex)
        {
            App.Current.Logger.Error("Notifications", $"Failed to handle command {parsed.Message}", ex);
        }
    }

    private static async Task HandleMediaCommandAsync(string mediaCommand)
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager?.GetCurrentSession();
            if (session == null) return;

            switch (mediaCommand.Trim().ToLowerInvariant())
            {
                case "play_pause":
                case "toggle":
                    await session.TryTogglePlayPauseAsync();
                    break;
                case "play":
                    await session.TryPlayAsync();
                    break;
                case "pause":
                    await session.TryPauseAsync();
                    break;
                case "stop":
                    await session.TryStopAsync();
                    break;
                case "next":
                    await session.TrySkipNextAsync();
                    break;
                case "previous":
                    await session.TrySkipPreviousAsync();
                    break;
            }
        }
        catch { }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetSuspendState(
        [MarshalAs(UnmanagedType.Bool)] bool hibernate,
        [MarshalAs(UnmanagedType.Bool)] bool forceCritical,
        [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    private static void TriggerShutdownOrRestart(bool restart, string? delayArg)
    {
        var delaySeconds = RemoteCommandPolicy.ParseShutdownDelaySeconds(delayArg);
        var mode = restart ? "/r" : "/s";
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe")
        {
            Arguments = $"{mode} /t {delaySeconds}",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    private static readonly nint HWND_BROADCAST = new(0xFFFF);
    private const uint WM_SYSCOMMAND = 0x0112;
    private static readonly nint SC_MONITORPOWER = new(0xF170);
    private static readonly nint MONITOR_OFF = new(2);
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
}
