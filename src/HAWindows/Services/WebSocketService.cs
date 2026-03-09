using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HAWindows.Services;

/// <summary>
/// Manages WebSocket connection to Home Assistant for real-time push notifications.
/// </summary>
public sealed class WebSocketService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private int _messageId;
    private bool _authenticated;
    private Task? _receiveTask;
    private NotificationService? _notificationService;
    private bool _notificationSubscribed;

    public event Action<JsonElement>? NotificationReceived;
    public event Action<bool>? ConnectionStateChanged;

    public bool IsConnected => _ws?.State == WebSocketState.Open && _authenticated;

    public WebSocketService(SettingsService settings, TokenService tokenService)
    {
        _settings = settings;
        _tokenService = tokenService;
    }

    public async Task ConnectAsync()
    {
        if (string.IsNullOrEmpty(_settings.Data.ServerUrl)) return;

        // Disconnect any existing connection first
        await DisconnectAsync();

        _cts = new CancellationTokenSource();
        _ws = new ClientWebSocket();

        var wsUrl = _settings.Data.ServerUrl
            .Replace("https://", "wss://")
            .Replace("http://", "ws://");

        try
        {
            await _ws.ConnectAsync(new Uri($"{wsUrl}/api/websocket"), _cts.Token);
            _receiveTask = ReceiveLoopAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebSocket connect failed: {ex.Message}");
            ConnectionStateChanged?.Invoke(false);
        }
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[8192];
        var messageBuffer = new StringBuilder();

        try
        {
            while (_ws?.State == WebSocketState.Open && _cts?.IsCancellationRequested == false)
            {
                var result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token);
                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                messageBuffer.Append(text);

                if (result.EndOfMessage)
                {
                    var fullMessage = messageBuffer.ToString();
                    messageBuffer.Clear();
                    await HandleMessageAsync(fullMessage);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebSocket error: {ex.Message}");
        }
        finally
        {
            _authenticated = false;
            ConnectionStateChanged?.Invoke(false);
            // Auto-reconnect after delay
            _ = ReconnectAsync();
        }
    }

    private async Task HandleMessageAsync(string message)
    {
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();

            switch (type)
            {
                case "auth_required":
                    await AuthenticateAsync();
                    break;

                case "auth_ok":
                    _authenticated = true;
                    ConnectionStateChanged?.Invoke(true);
                    // Re-subscribe to notifications after (re)connect
                    await ResubscribeNotificationsAsync();
                    break;

                case "auth_invalid":
                    _authenticated = false;
                    ConnectionStateChanged?.Invoke(false);
                    // Refresh the token and retry authentication
                    await _tokenService.RefreshAccessTokenAsync();
                    await AuthenticateAsync();
                    break;

                case "event":
                    if (root.TryGetProperty("event", out var eventData))
                    {
                        // Clone so it survives JsonDocument disposal
                        NotificationReceived?.Invoke(eventData.Clone());
                    }
                    break;

                case "result":
                    break;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"WebSocket message handling error: {ex.Message}");
        }
    }

    private async Task AuthenticateAsync()
    {
        var token = await _tokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token)) return;

        var authMsg = JsonSerializer.Serialize(
            new WebSocketAuthMessage { AccessToken = token },
            AppJsonContext.Default.WebSocketAuthMessage);

        await SendRawAsync(authMsg);
    }

    private async Task ResubscribeNotificationsAsync()
    {
        if (string.IsNullOrEmpty(_settings.Data.WebhookId)) return;

        var id = Interlocked.Increment(ref _messageId);
        var subscribeMsg = JsonSerializer.Serialize(
            new WebSocketSubscribeMessage
            {
                Id = id,
                WebhookId = _settings.Data.WebhookId!,
            },
            AppJsonContext.Default.WebSocketSubscribeMessage);

        await SendRawAsync(subscribeMsg);
    }

    public async Task SubscribeToNotificationsAsync(NotificationService notificationService)
    {
        _notificationService = notificationService;

        if (!_notificationSubscribed)
        {
            NotificationReceived += (eventData) =>
            {
                _notificationService?.ShowNotification(eventData);
            };
            _notificationSubscribed = true;
        }

        if (IsConnected)
        {
            await ResubscribeNotificationsAsync();
        }
    }

    public async Task ConfirmNotificationAsync(string confirmId)
    {
        if (!IsConnected || string.IsNullOrEmpty(_settings.Data.WebhookId)) return;

        var id = Interlocked.Increment(ref _messageId);
        var confirmMsg = JsonSerializer.Serialize(
            new WebSocketConfirmMessage
            {
                Id = id,
                WebhookId = _settings.Data.WebhookId!,
                ConfirmId = confirmId,
            },
            AppJsonContext.Default.WebSocketConfirmMessage);

        await SendRawAsync(confirmMsg);
    }

    private async Task SendRawAsync(string message)
    {
        if (_ws?.State != WebSocketState.Open) return;

        var bytes = Encoding.UTF8.GetBytes(message);
        await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true,
            _cts?.Token ?? CancellationToken.None);
    }

    private async Task ReconnectAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (_cts?.IsCancellationRequested != false) return;

        try
        {
            _ws?.Dispose();
            _ws = null;
            _cts?.Dispose();
            _cts = null;
            await ConnectAsync();
        }
        catch { }

        // If ConnectAsync failed (ReceiveLoopAsync not started), schedule another retry.
        // Don't retry if ReceiveLoopAsync is running — it handles its own reconnect chain.
        if (_receiveTask == null || _receiveTask.IsCompleted)
        {
            if (_cts?.IsCancellationRequested == false)
            {
                _ = ReconnectAsync();
            }
        }
    }

    public async Task DisconnectAsync()
    {
        var cts = _cts;
        cts?.Cancel();
        if (_ws?.State == WebSocketState.Open)
        {
            try
            {
                await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            }
            catch { }
        }
        _ws?.Dispose();
        _ws = null;
        cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _ws?.Dispose();
        _cts?.Dispose();
    }
}
