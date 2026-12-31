using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using HAWindows.Helpers;
using HAWindows.Models;
using HAWindows.Sensors;
using HAWindows.ViewModels;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Data.Xml.Dom;
using Windows.Foundation.Collections;
using Windows.UI.Notifications;

namespace HAWindows.Services;

/// <summary>
/// Handles displaying Windows toast notifications from Home Assistant push messages.
/// Uses the inbox WinRT ToastNotificationManager on packaged MSIX installs so self-contained
/// deployments work on clean Windows 11 machines without the Windows App Runtime framework.
/// </summary>
public sealed partial class NotificationService : INotificationHandler, IAppNotificationService
{
    private static readonly HttpClient ImageClient = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const int MaxCachedImages = 20;
    private const int MaxTrackedToasts = 50;

    private readonly SemaphoreSlim _deliveryLock = new(1, 1);
    private readonly object _activeToastsLock = new();
    private readonly LinkedList<ToastNotification> _activeToasts = new();
    private readonly ToastNotifier? _winRtNotifier;
    private readonly bool _useAppNotificationFallback;
    private readonly bool _isSupported;
    private readonly string? _initFailureReason;
    private string? _pendingUrl;

    public NotificationService()
    {
        try
        {
            _winRtNotifier = ToastNotificationManager.CreateToastNotifier();
            _isSupported = true;
            var setting = _winRtNotifier.Setting;
            AppLogger.Shared.Info("Notifications", $"Initialized WinRT ToastNotificationManager (setting={setting}).");
            if (setting != NotificationSetting.Enabled)
            {
                AppLogger.Shared.Warning("Notifications", DescribeNotificationSetting(setting));
            }
            return;
        }
        catch (Exception winRtEx)
        {
            AppLogger.Shared.Warning(
                "Notifications",
                $"WinRT ToastNotificationManager unavailable ({winRtEx.Message}); attempting AppNotificationManager fallback.");
        }

        try
        {
            if (AppNotificationManager.IsSupported())
            {
                // Register for notification activation (must happen before GetActivatedEventArgs)
                AppNotificationManager.Default.NotificationInvoked += OnNotificationInvoked;
                AppNotificationManager.Default.Register();
                _useAppNotificationFallback = true;
                _isSupported = true;
                AppLogger.Shared.Info("Notifications", "Initialized AppNotificationManager fallback backend.");
            }
            else
            {
                _initFailureReason = "Windows notifications are unsupported on this system (both WinRT ToastNotificationManager and AppNotificationManager are unavailable).";
                AppLogger.Shared.Warning("Notifications", _initFailureReason);
            }
        }
        catch (Exception ex)
        {
            _isSupported = false;
            _initFailureReason = $"Failed to initialize Windows notifications: {ex.Message}";
            AppLogger.Shared.Error("Notifications", "AppNotificationManager fallback unavailable", ex);
        }
    }

    private static string DescribeNotificationSetting(NotificationSetting setting) => setting switch
    {
        NotificationSetting.DisabledForApplication =>
            "Notifications are disabled for HA Windows in Windows Settings (System → Notifications).",
        NotificationSetting.DisabledForUser =>
            "Notifications are disabled for your Windows account in Windows Settings (System → Notifications).",
        NotificationSetting.DisabledByGroupPolicy =>
            "Windows notifications are disabled by your organization's group policy.",
        NotificationSetting.DisabledByManifest =>
            "Windows notifications are disabled by the app package manifest.",
        _ => "Windows notifications are currently unavailable.",
    };

    private static Uri? ResolveAppLogoUri()
    {
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.png");
        return File.Exists(logoPath) ? new Uri(logoPath) : null;
    }

    private static void TryApplyAppLogo(AppNotificationBuilder builder)
    {
        var logoUri = ResolveAppLogoUri();
        if (logoUri != null)
        {
            try { builder.SetAppLogoOverride(logoUri, AppNotificationImageCrop.Default); }
            catch { }
        }
    }

    private void TrackToast(ToastNotification toast)
    {
        toast.Activated += OnWinRtToastActivated;
        toast.Dismissed += OnWinRtToastDismissed;
        toast.Failed += OnWinRtToastFailed;

        lock (_activeToastsLock)
        {
            _activeToasts.AddLast(toast);
            while (_activeToasts.Count > MaxTrackedToasts && _activeToasts.First is { } oldest)
            {
                DetachToastHandlers(oldest.Value);
                _activeToasts.RemoveFirst();
            }
        }
    }

    private void UntrackToast(ToastNotification toast)
    {
        DetachToastHandlers(toast);
        lock (_activeToastsLock)
        {
            _activeToasts.Remove(toast);
        }
    }

    private void DetachToastHandlers(ToastNotification toast)
    {
        toast.Activated -= OnWinRtToastActivated;
        toast.Dismissed -= OnWinRtToastDismissed;
        toast.Failed -= OnWinRtToastFailed;
    }

    private void OnWinRtToastActivated(ToastNotification sender, object args)
    {
        UntrackToast(sender);
        try
        {
            if (args is ToastActivatedEventArgs toastArgs)
            {
                HandleToastActivatedArgs(toastArgs.Arguments, ExtractUserInput(toastArgs.UserInput));
            }
            else
            {
                HandleActivatedPayload(ParsedToastActivation.Empty);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Error("Notifications", "Failed to handle Windows toast activation", ex);
        }
    }

    private void OnWinRtToastDismissed(ToastNotification sender, ToastDismissedEventArgs args)
    {
        UntrackToast(sender);
    }

    private void OnWinRtToastFailed(ToastNotification sender, ToastFailedEventArgs args)
    {
        UntrackToast(sender);
        AppLogger.Shared.Error(
            "Notifications",
            $"Windows toast notification failed to display (0x{args.ErrorCode.HResult:X8}).",
            args.ErrorCode);
    }

    public static IReadOnlyDictionary<string, string>? ExtractUserInput(ValueSet? inputSet)
    {
        if (inputSet == null || inputSet.Count == 0)
            return null;

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in inputSet)
        {
            if (kvp.Value != null)
            {
                result[kvp.Key] = kvp.Value.ToString() ?? string.Empty;
            }
        }
        return result.Count > 0 ? result : null;
    }

    private NotificationDeliveryResult TryShowWinRtToast(string xmlPayload, string? tag = null, string? group = null)
    {
        if (_winRtNotifier == null)
        {
            var reason = _initFailureReason ?? "WinRT ToastNotificationManager is not initialized.";
            return new NotificationDeliveryResult(false, reason);
        }

        var setting = _winRtNotifier.Setting;
        if (setting != NotificationSetting.Enabled)
        {
            var reason = DescribeNotificationSetting(setting);
            AppLogger.Shared.Warning("Notifications", reason);
            return new NotificationDeliveryResult(false, reason);
        }

        ToastNotification? toast = null;
        try
        {
            var doc = new XmlDocument();
            doc.LoadXml(xmlPayload);

            toast = new ToastNotification(doc);
            var normalizedTag = ToastNotificationXmlBuilder.NormalizeTagOrGroup(tag);
            if (normalizedTag != null)
                toast.Tag = normalizedTag;

            var normalizedGroup = ToastNotificationXmlBuilder.NormalizeTagOrGroup(group);
            if (normalizedGroup != null)
                toast.Group = normalizedGroup;

            TrackToast(toast);
            _winRtNotifier.Show(toast);
            return new NotificationDeliveryResult(true);
        }
        catch (Exception ex)
        {
            if (toast != null)
                UntrackToast(toast);

            AppLogger.Shared.Error("Notifications", "Failed to show WinRT toast notification", ex);
            return new NotificationDeliveryResult(false, ex.Message);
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

            if (!App.Current.Settings.Data.NotificationsEnabled)
            {
                AppLogger.Shared.Debug("Notifications", "Suppressed incoming push notification because push notifications are disabled in settings.");
                return;
            }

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

            Uri? resolvedImageUri = null;
            if (!string.IsNullOrEmpty(parsed.ImageUrl))
            {
                resolvedImageUri = await ResolveNotificationImageUriAsync(parsed.ImageUrl);
            }

            NotificationDeliveryResult delivery;
            if (_winRtNotifier != null)
            {
                var xml = ToastNotificationXmlBuilder.Build(parsed, ResolveAppLogoUri(), resolvedImageUri);
                delivery = TryShowWinRtToast(xml, parsed.Tag, parsed.Group);
            }
            else if (_useAppNotificationFallback)
            {
                delivery = TryShowAppNotificationFallback(parsed, resolvedImageUri);
            }
            else
            {
                delivery = new NotificationDeliveryResult(false, _initFailureReason ?? "Windows notifications are unavailable.");
            }

            if (delivery.Succeeded)
            {
                if (!parsed.IsSilent)
                {
                    App.Current.NotificationHistory.IncrementUnread();
                }

                if (!string.IsNullOrEmpty(parsed.ConfirmId))
                {
                    _ = ConfirmNotificationAsync(parsed.ConfirmId);
                }
            }
            else
            {
                AppLogger.Shared.Warning(
                    "Notifications",
                    $"Push notification '{parsed.Title}' was recorded in history but could not be displayed by Windows: {delivery.ErrorMessage}");
            }
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Error("Notifications", "Failed to show notification", ex);
        }
    }

    private static NotificationDeliveryResult TryShowAppNotificationFallback(ParsedNotification parsed, Uri? resolvedImageUri)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddText(parsed.Title);

            if (!string.IsNullOrWhiteSpace(parsed.Subtitle))
                builder.AddText(parsed.Subtitle);

            builder.AddText(parsed.Message);
            TryApplyAppLogo(builder);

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

            bool addedReplyBox = false;
            foreach (var action in parsed.Actions.Take(ToastNotificationXmlBuilder.MaxToastActions))
            {
                if (action.IsReply)
                {
                    if (!addedReplyBox)
                    {
                        builder.AddTextBox(ToastActivationArguments.ReplyTextInputId, action.ReplyPlaceholder ?? "Type a reply...", action.Title);
                        addedReplyBox = true;
                    }
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .SetInputId(ToastActivationArguments.ReplyTextInputId)
                        .AddArgument(ToastActivationArguments.ActionKey, action.Action));
                }
                else if (string.Equals(action.Action, "URI", StringComparison.OrdinalIgnoreCase) &&
                         !string.IsNullOrWhiteSpace(action.Uri))
                {
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .AddArgument(ToastActivationArguments.UrlKey, action.Uri));
                }
                else
                {
                    builder.AddButton(new AppNotificationButton(action.Title)
                        .AddArgument(ToastActivationArguments.ActionKey, action.Action));
                }
            }

            if (resolvedImageUri != null)
            {
                try { builder.SetInlineImage(resolvedImageUri); }
                catch { }
            }

            var normalizedGroup = ToastNotificationXmlBuilder.NormalizeTagOrGroup(parsed.Group);
            if (normalizedGroup != null)
                builder.SetGroup(normalizedGroup);

            var normalizedTag = ToastNotificationXmlBuilder.NormalizeTagOrGroup(parsed.Tag);
            if (normalizedTag != null)
                builder.SetTag(normalizedTag);

            if (!string.IsNullOrEmpty(parsed.ClickUrl))
                builder.AddArgument(ToastActivationArguments.UrlKey, parsed.ClickUrl);

            if (!string.IsNullOrEmpty(parsed.ConfirmId))
                builder.AddArgument(ToastActivationArguments.ConfirmIdKey, parsed.ConfirmId);

            AppNotificationManager.Default.Show(builder.BuildNotification());
            return new NotificationDeliveryResult(true);
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Error("Notifications", "Failed to show fallback AppNotification", ex);
            return new NotificationDeliveryResult(false, ex.Message);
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

    public NotificationDeliveryResult ShowSimpleNotification(string title, string message)
    {
        if (!_isSupported)
        {
            var reason = _initFailureReason ?? "Windows notifications are unavailable.";
            AppLogger.Shared.Warning("Notifications", $"Cannot show simple notification '{title}': {reason}");
            return new NotificationDeliveryResult(false, reason);
        }

        if (_winRtNotifier != null)
        {
            var xml = ToastNotificationXmlBuilder.BuildSimple(title, message, ResolveAppLogoUri());
            return TryShowWinRtToast(xml);
        }

        if (_useAppNotificationFallback)
        {
            try
            {
                var builder = new AppNotificationBuilder()
                    .AddText(title)
                    .AddText(message);
                TryApplyAppLogo(builder);

                AppNotificationManager.Default.Show(builder.BuildNotification());
                return new NotificationDeliveryResult(true);
            }
            catch (Exception ex)
            {
                AppLogger.Shared.Error("Notifications", $"Failed to show simple notification '{title}'", ex);
                return new NotificationDeliveryResult(false, ex.Message);
            }
        }

        return new NotificationDeliveryResult(false, _initFailureReason ?? "Windows notifications are unavailable.");
    }

    public void ClearNotification(string tag, string? group = null)
    {
        _ = ClearNotificationAsync(tag, group);
    }

    public async Task ClearNotificationAsync(string tag, string? group = null)
    {
        if (!_isSupported) return;
        var normalizedTag = ToastNotificationXmlBuilder.NormalizeTagOrGroup(tag);
        if (normalizedTag == null) return;
        var normalizedGroup = ToastNotificationXmlBuilder.NormalizeTagOrGroup(group);

        try
        {
            if (_winRtNotifier != null)
            {
                if (normalizedGroup != null)
                    ToastNotificationManager.History.Remove(normalizedTag, normalizedGroup);
                else
                    ToastNotificationManager.History.Remove(normalizedTag);
                return;
            }

            if (_useAppNotificationFallback)
            {
                if (normalizedGroup != null)
                    await AppNotificationManager.Default.RemoveByTagAndGroupAsync(normalizedTag, normalizedGroup);
                else
                    await AppNotificationManager.Default.RemoveByTagAsync(normalizedTag);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Warning("Notifications", $"Failed to clear notification tag '{normalizedTag}': {ex.Message}");
        }
    }

    public async Task ClearNotificationGroupAsync(string group)
    {
        if (!_isSupported) return;
        var normalizedGroup = ToastNotificationXmlBuilder.NormalizeTagOrGroup(group);
        if (normalizedGroup == null) return;

        try
        {
            if (_winRtNotifier != null)
            {
                ToastNotificationManager.History.RemoveGroup(normalizedGroup);
                return;
            }

            if (_useAppNotificationFallback)
            {
                await AppNotificationManager.Default.RemoveByGroupAsync(normalizedGroup);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Warning("Notifications", $"Failed to clear notification group '{normalizedGroup}': {ex.Message}");
        }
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
            if (_winRtNotifier != null)
            {
                ToastNotificationManager.History.Clear();
                return;
            }

            if (_useAppNotificationFallback)
            {
                await AppNotificationManager.Default.RemoveAllAsync();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Warning("Notifications", $"Failed to clear all notifications: {ex.Message}");
        }
    }

    private async Task ConfirmNotificationAsync(string confirmId)
    {
        try
        {
            var webSocket = App.Current.WebSocket;
            await webSocket.ConfirmNotificationAsync(confirmId);
        }
        catch (Exception ex)
        {
            AppLogger.Shared.Warning("Notifications", $"Failed to confirm push notification '{confirmId}': {ex.Message}");
        }
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        HandleActivatedArgs(args);
    }

    public void HandleActivatedArgs(AppNotificationActivatedEventArgs args)
    {
        var parsed = ToastActivationArguments.FromDictionary(args.Arguments, args.UserInput);
        HandleActivatedPayload(parsed);
    }

    public void HandleToastActivatedArgs(string? rawArguments, IReadOnlyDictionary<string, string>? userInput = null)
    {
        var parsed = ToastActivationArguments.Parse(rawArguments, userInput);
        HandleActivatedPayload(parsed);
    }

    private void HandleActivatedPayload(ParsedToastActivation parsed)
    {
        App.Current.NotificationHistory.MarkAllRead();

        // Handle click-to-navigate URL
        if (!string.IsNullOrEmpty(parsed.Url))
        {
            NavigateNotificationUrl(parsed.Url);
        }

        // Handle action buttons (including inline REPLY text)
        if (!string.IsNullOrEmpty(parsed.Action))
        {
            _ = HandleNotificationActionAsync(parsed.Action, parsed.ReplyText);
        }

        // If no action or URL, just bring window to front
        if (!parsed.HasActionOrUrl)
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
                    if (parsed.MediaCommandRequest != null)
                        _ = App.Current.MediaSessionController.ExecuteAsync(parsed.MediaCommandRequest);
                    else if (!string.IsNullOrWhiteSpace(parsed.MediaCommand))
                        _ = App.Current.MediaSessionController.ExecuteAsync(new MediaCommandRequest(parsed.MediaCommand));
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
