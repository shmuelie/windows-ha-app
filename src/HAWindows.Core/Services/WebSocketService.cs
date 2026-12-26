using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace HAWindows.Services;

/// <summary>
/// Manages WebSocket connection to Home Assistant for real-time push notifications.
/// </summary>
public sealed partial class WebSocketService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private long _connectionGeneration;
    private volatile bool _intentionalDisconnect;
    private int _messageId;
    private bool _authenticated;
    private INotificationHandler? _notificationService;
    private bool _notificationSubscribed;
    private Uri? _activeWsUri;
    private bool _networkMonitorSubscribed;

    public event Action<JsonElement>? NotificationReceived;
    public event Action<bool>? ConnectionStateChanged;

    public bool IsConnected => _ws?.State == WebSocketState.Open && _authenticated;
    public string? LastError { get; private set; }
    public DateTimeOffset? LastConnectedUtc { get; private set; }

    public WebSocketService(SettingsService settings, TokenService tokenService, AppLogger? logger = null)
    {
        _settings = settings;
        _tokenService = tokenService;
        _logger = logger ?? AppLogger.Shared;
    }

    internal static Uri? BuildWebSocketUri(string? serverUrl)
    {
        if (!Uri.TryCreate(serverUrl?.Trim(), UriKind.Absolute, out var uri))
            return null;

        var scheme = uri.Scheme.ToLowerInvariant() switch
        {
            "https" => "wss",
            "http" => "ws",
            "wss" => "wss",
            "ws" => "ws",
            _ => null
        };
        if (scheme == null) return null;

        var basePath = uri.AbsolutePath.TrimEnd('/');
        var builder = new UriBuilder(uri)
        {
            Scheme = scheme,
            Path = $"{basePath}/api/websocket",
            Query = "",
            Fragment = ""
        };
        return builder.Uri;
    }

    public Task ConnectAsync() => ConnectInternalAsync(expectedGeneration: null);

    private async Task ConnectInternalAsync(long? expectedGeneration)
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            if (expectedGeneration.HasValue &&
                (_intentionalDisconnect || Interlocked.Read(ref _connectionGeneration) != expectedGeneration.Value))
            {
                return;
            }

            var resolvedBaseUrl = ServerUrlResolver.ResolveBaseUrl(_settings.Data);
            var wsUri = BuildWebSocketUri(resolvedBaseUrl);
            if (wsUri == null) return;

            EnsureNetworkMonitorSubscribed();
            await DisconnectUnlockedAsync(intentional: false);

            _intentionalDisconnect = false;
            _activeWsUri = wsUri;
            var generation = Interlocked.Increment(ref _connectionGeneration);
            var cts = new CancellationTokenSource();
            var ws = new ClientWebSocket();
            ClientCertificateService.ConfigureWebSocket(ws, _settings);
            _cts = cts;
            _ws = ws;

            try
            {
                await ws.ConnectAsync(wsUri, cts.Token);
                _logger.Info("WebSocket", $"Connected to {wsUri.GetLeftPart(UriPartial.Authority)}/api/websocket");
                _ = ReceiveLoopAsync(ws, cts.Token, generation);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                _logger.Warning("WebSocket", $"Connect failed: {ex.Message}");
                ConnectionStateChanged?.Invoke(false);
                if (!_intentionalDisconnect && !cts.IsCancellationRequested &&
                    Interlocked.Read(ref _connectionGeneration) == generation)
                {
                    _ = ReconnectAfterDelayAsync(generation, cts.Token);
                }
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct, long generation)
    {
        var buffer = new byte[8192];
        var messageBuffer = new StringBuilder();

        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (ws.State == WebSocketState.CloseReceived)
                    {
                        try
                        {
                            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                        }
                        catch { }
                    }
                    break;
                }

                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                messageBuffer.Append(text);

                if (result.EndOfMessage)
                {
                    var fullMessage = messageBuffer.ToString();
                    messageBuffer.Clear();
                    var keepOpen = await HandleMessageAsync(fullMessage);
                    if (!keepOpen) break;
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

            if (!_intentionalDisconnect && !ct.IsCancellationRequested &&
                Interlocked.Read(ref _connectionGeneration) == generation)
            {
                _ = ReconnectAfterDelayAsync(generation, ct);
            }
        }
    }

    private async Task<bool> HandleMessageAsync(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return true;

        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return true;
            var type = typeProp.GetString();

            switch (type)
            {
                case "auth_required":
                    await AuthenticateAsync();
                    break;

                case "auth_ok":
                    _authenticated = true;
                    LastConnectedUtc = DateTimeOffset.UtcNow;
                    LastError = null;
                    _logger.Info("WebSocket", "WebSocket authenticated.");
                    ConnectionStateChanged?.Invoke(true);
                    await ResubscribeNotificationsAsync();
                    break;

                case "auth_invalid":
                    _authenticated = false;
                    LastError = "Authentication rejected by Home Assistant";
                    _logger.Warning("WebSocket", "WebSocket auth_invalid; refreshing access token.");
                    ConnectionStateChanged?.Invoke(false);
                    // HA closes the socket after auth_invalid; refresh token and let reconnect open a fresh socket
                    await _tokenService.RefreshAccessTokenAsync(forceRefresh: true);
                    return false;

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

        return true;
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

    public async Task SubscribeToNotificationsAsync(INotificationHandler notificationService)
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
        var ws = _ws;
        var cts = _cts;
        if (ws?.State != WebSocketState.Open || cts == null || cts.IsCancellationRequested) return;

        var bytes = Encoding.UTF8.GetBytes(message);
        await _sendLock.WaitAsync(cts.Token);
        try
        {
            if (ws.State != WebSocketState.Open || cts.IsCancellationRequested) return;
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cts.Token);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReconnectAfterDelayAsync(long generation, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_intentionalDisconnect || ct.IsCancellationRequested ||
            Interlocked.Read(ref _connectionGeneration) != generation)
        {
            return;
        }

        await ConnectInternalAsync(expectedGeneration: generation);
    }

    public async Task DisconnectAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            await DisconnectUnlockedAsync(intentional: true);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task DisconnectUnlockedAsync(bool intentional)
    {
        if (intentional)
            _intentionalDisconnect = true;
        Interlocked.Increment(ref _connectionGeneration);

        var cts = Interlocked.Exchange(ref _cts, null);
        var ws = Interlocked.Exchange(ref _ws, null);
        _authenticated = false;

        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
        }

        if (ws != null)
        {
            if (ws.State == WebSocketState.Open)
            {
                try
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", closeCts.Token);
                }
                catch { }
            }
            ws.Dispose();
        }

        cts?.Dispose();
    }

    private void EnsureNetworkMonitorSubscribed()
    {
        if (_networkMonitorSubscribed) return;
        try
        {
            Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
            _networkMonitorSubscribed = true;
        }
        catch { }
    }

    private void OnNetworkStatusChanged(object? sender)
    {
        if (_intentionalDisconnect || !_settings.IsAuthenticated) return;
        var expectedUri = BuildWebSocketUri(ServerUrlResolver.ResolveBaseUrl(_settings.Data));
        if (expectedUri != null && !Uri.Equals(expectedUri, _activeWsUri))
        {
            _logger.Info("WebSocket", $"Network changed; switching WebSocket endpoint to {expectedUri.GetLeftPart(UriPartial.Authority)}/api/websocket");
            _ = ConnectAsync();
        }
    }

    public void Dispose()
    {
        if (_networkMonitorSubscribed)
        {
            try { Windows.Networking.Connectivity.NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged; } catch { }
            _networkMonitorSubscribed = false;
        }
        _intentionalDisconnect = true;
        Interlocked.Increment(ref _connectionGeneration);
        Interlocked.Exchange(ref _cts, null)?.Cancel();
        Interlocked.Exchange(ref _ws, null)?.Dispose();
        _sendLock.Dispose();
        _lifecycleLock.Dispose();
    }
}
