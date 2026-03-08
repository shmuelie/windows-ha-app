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
                    break;

                case "auth_invalid":
                    _authenticated = false;
                    ConnectionStateChanged?.Invoke(false);
                    // Try refreshing the token
                    await _tokenService.RefreshAccessTokenAsync();
                    break;

                case "event":
                    if (root.TryGetProperty("event", out var eventData))
                    {
                        // Clone so it survives JsonDocument disposal
                        NotificationReceived?.Invoke(eventData.Clone());
                    }
                    break;

                case "result":
                    // Handle result responses if needed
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

        var authMsg = JsonSerializer.Serialize(new
        {
            type = "auth",
            access_token = token
        });

        await SendRawAsync(authMsg);
    }

    private bool _notificationSubscribed;

    public async Task SubscribeToNotificationsAsync(NotificationService notificationService)
    {
        if (!IsConnected || string.IsNullOrEmpty(_settings.Data.WebhookId)) return;

        if (!_notificationSubscribed)
        {
            NotificationReceived += (eventData) =>
            {
                notificationService.ShowNotification(eventData);
            };
            _notificationSubscribed = true;
        }

        var id = Interlocked.Increment(ref _messageId);
        var subscribeMsg = JsonSerializer.Serialize(new
        {
            id,
            type = "mobile_app/push_notification_channel",
            webhook_id = _settings.Data.WebhookId,
            support_confirm = true
        });

        await SendRawAsync(subscribeMsg);
    }

    public async Task ConfirmNotificationAsync(string confirmId)
    {
        if (!IsConnected || string.IsNullOrEmpty(_settings.Data.WebhookId)) return;

        var id = Interlocked.Increment(ref _messageId);
        var confirmMsg = JsonSerializer.Serialize(new
        {
            id,
            type = "mobile_app/push_notification_confirm",
            webhook_id = _settings.Data.WebhookId,
            confirm_id = confirmId
        });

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
        if (_cts?.IsCancellationRequested == false)
        {
            try
            {
                _ws?.Dispose();
                await ConnectAsync();
            }
            catch { }
        }
    }

    public async Task DisconnectAsync()
    {
        _cts?.Cancel();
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
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _ws?.Dispose();
        _cts?.Dispose();
    }
}
