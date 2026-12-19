using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class WebSocketServiceTests
{
    [Theory]
    [InlineData("https://ha.example.com", "wss://ha.example.com/api/websocket")]
    [InlineData("http://192.168.1.10:8123/", "ws://192.168.1.10:8123/api/websocket")]
    [InlineData("https://example.com/hass/", "wss://example.com/hass/api/websocket")]
    [InlineData("wss://ha.example.com:8443?foo=bar#baz", "wss://ha.example.com:8443/api/websocket")]
    [InlineData("ws://localhost:8123", "ws://localhost:8123/api/websocket")]
    public void BuildWebSocketUri_ValidUrls_ProduceExpectedEndpoint(string input, string expected)
    {
        var uri = WebSocketService.BuildWebSocketUri(input);
        Assert.NotNull(uri);
        Assert.Equal(expected, uri!.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://ha.example.com")]
    [InlineData("javascript:alert(1)")]
    public void BuildWebSocketUri_InvalidUrls_ReturnNull(string? input)
    {
        Assert.Null(WebSocketService.BuildWebSocketUri(input));
    }

    [Fact]
    public async Task ConnectAsync_AuthenticatesSubscribesReceivesPushAndConfirms_ThenCleanlyHandlesClose()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        var port = GetFreePort();
        scope.Settings.Data.ServerUrl = $"http://127.0.0.1:{port}";
        scope.Settings.Data.RefreshToken = "rt-ws";
        scope.Settings.Data.WebhookId = "wh-ws-1";

        using var httpHandler = new MockHttpMessageHandler((_, _, _) => Task.FromResult(
            MockHttpMessageHandler.JsonResponse("""{"access_token":"ws-access-token","expires_in":1800,"token_type":"Bearer"}""")));
        using var tokenSvc = new TokenService(scope.Settings, httpHandler);
        using var wsService = new WebSocketService(scope.Settings, tokenSvc);

        var receivedMessages = new ConcurrentQueue<string>();
        var notificationTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverCloseCompleted = new TaskCompletionSource<WebSocketCloseStatus?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnectedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var notifHandler = new StubNotificationHandler(ev =>
        {
            if (ev.TryGetProperty("message", out var m))
                notificationTcs.TrySetResult(m.GetString() ?? "");
        });

        await wsService.SubscribeToNotificationsAsync(notifHandler);
        wsService.ConnectionStateChanged += connected =>
        {
            if (!connected && notificationTcs.Task.IsCompleted)
                disconnectedTcs.TrySetResult(true);
        };

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var wsCtx = await ctx.AcceptWebSocketAsync(null);
            using var socket = wsCtx.WebSocket;

            await SendTextAsync(socket, """{"type":"auth_required","ha_version":"2026.4.0"}""", cts.Token);

            var authMsg = await ReceiveTextAsync(socket, cts.Token);
            receivedMessages.Enqueue(authMsg);
            await SendTextAsync(socket, """{"type":"auth_ok"}""", cts.Token);

            var subMsg = await ReceiveTextAsync(socket, cts.Token);
            receivedMessages.Enqueue(subMsg);
            await SendTextAsync(socket, """{"id":1,"type":"result","success":true}""", cts.Token);

            // Push notification event
            await SendTextAsync(socket, """{"id":1,"type":"event","event":{"title":"Test","message":"Hello WS","hass_confirm_id":"cfm-42"}}""", cts.Token);

            // Wait for confirm message from client
            var confirmMsg = await ReceiveTextAsync(socket, cts.Token);
            receivedMessages.Enqueue(confirmMsg);
            confirmTcs.TrySetResult(confirmMsg);

            // Initiate clean server close and verify client responds with CloseOutputAsync
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server closing", cts.Token);
            serverCloseCompleted.TrySetResult(socket.CloseStatus);
        }, cts.Token);

        await wsService.ConnectAsync();

        var receivedBody = await notificationTcs.Task.WaitAsync(cts.Token);
        Assert.Equal("Hello WS", receivedBody);
        Assert.True(wsService.IsConnected);

        await wsService.ConfirmNotificationAsync("cfm-42");
        var confirmJson = await confirmTcs.Task.WaitAsync(cts.Token);
        Assert.Contains("cfm-42", confirmJson);
        Assert.Contains("wh-ws-1", confirmJson);

        var closeStatus = await serverCloseCompleted.Task.WaitAsync(cts.Token);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, closeStatus);

        await disconnectedTcs.Task.WaitAsync(cts.Token);
        await wsService.DisconnectAsync();
        Assert.False(wsService.IsConnected);

        await serverTask.WaitAsync(cts.Token);

        var allMsgs = receivedMessages.ToArray();
        Assert.Contains(allMsgs, m => m.Contains("ws-access-token"));
        Assert.Contains(allMsgs, m => m.Contains("mobile_app/push_notification_channel") && m.Contains("wh-ws-1"));
    }

    [Fact]
    public async Task ConnectAsync_AuthInvalid_RefreshesTokenAndCloses()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        var port = GetFreePort();
        scope.Settings.Data.ServerUrl = $"http://127.0.0.1:{port}";
        scope.Settings.Data.RefreshToken = "rt-ws";
        scope.Settings.Data.WebhookId = "wh-ws-2";

        int tokenRefreshCount = 0;
        var secondRefreshTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var httpHandler = new MockHttpMessageHandler((_, _, _) =>
        {
            var n = Interlocked.Increment(ref tokenRefreshCount);
            if (n >= 2) secondRefreshTcs.TrySetResult(true);
            return Task.FromResult(MockHttpMessageHandler.JsonResponse(
                $$"""{"access_token":"tok-{{n}}","expires_in":1800,"token_type":"Bearer"}"""));
        });
        using var tokenSvc = new TokenService(scope.Settings, httpHandler);
        using var wsService = new WebSocketService(scope.Settings, tokenSvc);

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var wsCtx = await ctx.AcceptWebSocketAsync(null);
            using var socket = wsCtx.WebSocket;
            await SendTextAsync(socket, """{"type":"auth_required"}""", cts.Token);
            _ = await ReceiveTextAsync(socket, cts.Token);
            await SendTextAsync(socket, """{"type":"auth_invalid","message":"Invalid access token"}""", cts.Token);
        }, cts.Token);

        await wsService.ConnectAsync();
        await secondRefreshTcs.Task.WaitAsync(cts.Token);
        await wsService.DisconnectAsync();
        await serverTask.WaitAsync(cts.Token);

        Assert.True(tokenRefreshCount >= 2);
        Assert.False(wsService.IsConnected);
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static Task SendTextAsync(WebSocket socket, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static async Task<string> ReceiveTextAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var sb = new StringBuilder();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (result.EndOfMessage)
                return sb.ToString();
        }
    }

    private sealed class StubNotificationHandler(Action<JsonElement> onShow) : INotificationHandler
    {
        public void ShowNotification(JsonElement eventData) => onShow(eventData);
    }
}
