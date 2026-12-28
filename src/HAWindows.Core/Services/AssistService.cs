using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using HAWindows.Models;

namespace HAWindows.Services;

public sealed record AssistPipelineInfo(string Id, string Name, string Language, bool IsPreferred);

public sealed record AssistTurnResult(
    bool Success,
    string? RecognizedText,
    string? ResponseSpeech,
    string? ConversationId,
    string? TtsAudioUrl,
    string? ErrorMessage);

public interface IAssistService
{
    Task<IReadOnlyList<AssistPipelineInfo>> ListPipelinesAsync(CancellationToken ct = default);
    Task<AssistTurnResult> SendTextAsync(
        string text,
        string? pipelineId = null,
        string? conversationId = null,
        bool requestTts = false,
        CancellationToken ct = default);
    Task<AssistTurnResult> RunVoicePipelineAsync(
        ChannelReader<byte[]> pcmChunks,
        string? pipelineId = null,
        string? conversationId = null,
        Action<string>? onStatus = null,
        CancellationToken ct = default);
}

/// <summary>
/// Home Assistant Assist client supporting text and voice pipelines via assist_pipeline/run WebSocket
/// with automatic fallback to conversation_process webhook for text requests.
/// </summary>
public sealed class AssistService : IAssistService
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly WebhookService _webhook;
    private readonly AppLogger _logger;

    public AssistService(
        SettingsService settings,
        TokenService tokenService,
        WebhookService webhook,
        AppLogger? logger = null)
    {
        _settings = settings;
        _tokenService = tokenService;
        _webhook = webhook;
        _logger = logger ?? AppLogger.Shared;
    }

    public async Task<IReadOnlyList<AssistPipelineInfo>> ListPipelinesAsync(CancellationToken ct = default)
    {
        try
        {
            using var ws = await ConnectAuthenticatedWebSocketAsync(ct);
            if (ws == null) return [];

            var req = new AssistPipelineListRequest { Id = 1 };
            await SendJsonAsync(ws, JsonSerializer.Serialize(req, AppJsonContext.Default.AssistPipelineListRequest), ct);

            var respJson = await ReceiveTextMessageAsync(ws, ct);
            if (string.IsNullOrEmpty(respJson)) return [];

            return ParsePipelineListResponse(respJson);
        }
        catch (Exception ex)
        {
            _logger.Warning("Assist", $"Failed to list Assist pipelines: {ex.Message}");
            return [];
        }
    }

    public async Task<AssistTurnResult> SendTextAsync(
        string text,
        string? pipelineId = null,
        string? conversationId = null,
        bool requestTts = false,
        CancellationToken ct = default)
    {
        var trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return new AssistTurnResult(false, null, null, conversationId, null, "Enter a message to send.");

        // Primary path: assist_pipeline/run over authenticated WebSocket
        try
        {
            using var ws = await ConnectAuthenticatedWebSocketAsync(ct);
            if (ws != null)
            {
                var req = new AssistPipelineRunTextRequest
                {
                    Id = 1,
                    StartStage = "intent",
                    EndStage = requestTts ? "tts" : "intent",
                    Input = new AssistPipelineRunTextInput { Text = trimmed },
                    Pipeline = string.IsNullOrWhiteSpace(pipelineId) ? null : pipelineId,
                    ConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId,
                };
                await SendJsonAsync(ws, JsonSerializer.Serialize(req, AppJsonContext.Default.AssistPipelineRunTextRequest), ct);

                var wsResult = await ReadPipelineEventsAsync(ws, trimmed, conversationId, onStatus: null, onSttHandlerReady: null, ct);
                if (wsResult != null)
                    return wsResult;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("Assist", $"WebSocket assist_pipeline/run fell back to webhook: {ex.Message}");
        }

        // Fallback path: conversation_process webhook
        try
        {
            var raw = await _webhook.SendAsync("conversation_process", new ConversationProcessData
            {
                Text = trimmed,
                ConversationId = conversationId,
            });
            if (string.IsNullOrEmpty(raw))
                return new AssistTurnResult(false, trimmed, null, conversationId, null, "No response from Home Assistant.");

            return ParseConversationProcessWebhookResponse(raw, trimmed, conversationId);
        }
        catch (Exception ex)
        {
            _logger.Error("Assist", "Assist text request failed", ex);
            return new AssistTurnResult(false, trimmed, null, conversationId, null, ex.Message);
        }
    }

    public async Task<AssistTurnResult> RunVoicePipelineAsync(
        ChannelReader<byte[]> pcmChunks,
        string? pipelineId = null,
        string? conversationId = null,
        Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        try
        {
            onStatus?.Invoke("Connecting to Assist...");
            using var ws = await ConnectAuthenticatedWebSocketAsync(ct);
            if (ws == null)
                return new AssistTurnResult(false, null, null, conversationId, null, "Could not connect to Home Assistant WebSocket.");

            var req = new AssistPipelineRunVoiceRequest
            {
                Id = 1,
                StartStage = "stt",
                EndStage = "tts",
                Input = new AssistPipelineRunVoiceInput { SampleRate = IMicrophoneRecorder.DefaultSampleRate },
                Pipeline = string.IsNullOrWhiteSpace(pipelineId) ? null : pipelineId,
                ConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId,
            };
            await SendJsonAsync(ws, JsonSerializer.Serialize(req, AppJsonContext.Default.AssistPipelineRunVoiceRequest), ct);

            Task? streamTask = null;
            using var sendLock = new SemaphoreSlim(1, 1);

            var result = await ReadPipelineEventsAsync(
                ws,
                initialText: null,
                conversationId: conversationId,
                onStatus: onStatus,
                onSttHandlerReady: handlerId =>
                {
                    onStatus?.Invoke("Listening...");
                    streamTask = StreamAudioAsync(ws, handlerId, pcmChunks, sendLock, ct);
                },
                ct: ct);

            if (streamTask != null)
            {
                try { await streamTask; } catch { }
            }

            return result ?? new AssistTurnResult(false, null, null, conversationId, null, "Voice pipeline ended without a response.");
        }
        catch (OperationCanceledException)
        {
            return new AssistTurnResult(false, null, null, conversationId, null, "Voice input cancelled.");
        }
        catch (Exception ex)
        {
            _logger.Error("Assist", "Assist voice pipeline failed", ex);
            return new AssistTurnResult(false, null, null, conversationId, null, ex.Message);
        }
    }

    private static async Task StreamAudioAsync(
        ClientWebSocket ws,
        byte handlerId,
        ChannelReader<byte[]> pcmChunks,
        SemaphoreSlim sendLock,
        CancellationToken ct)
    {
        try
        {
            await foreach (var pcm in pcmChunks.ReadAllAsync(ct))
            {
                if (ws.State != WebSocketState.Open) break;
                var frame = new byte[pcm.Length + 1];
                frame[0] = handlerId;
                Buffer.BlockCopy(pcm, 0, frame, 1, pcm.Length);

                await sendLock.WaitAsync(ct);
                try
                {
                    if (ws.State == WebSocketState.Open)
                        await ws.SendAsync(frame, WebSocketMessageType.Binary, true, ct);
                }
                finally { sendLock.Release(); }
            }

            // Signal end of audio stream with single-byte [handlerId] binary frame
            if (ws.State == WebSocketState.Open)
            {
                await sendLock.WaitAsync(CancellationToken.None);
                try
                {
                    if (ws.State == WebSocketState.Open)
                        await ws.SendAsync(new[] { handlerId }, WebSocketMessageType.Binary, true, CancellationToken.None);
                }
                finally { sendLock.Release(); }
            }
        }
        catch { }
    }

    private async Task<AssistTurnResult?> ReadPipelineEventsAsync(
        ClientWebSocket ws,
        string? initialText,
        string? conversationId,
        Action<string>? onStatus,
        Action<byte>? onSttHandlerReady,
        CancellationToken ct)
    {
        string? recognized = initialText;
        string? speech = null;
        string? nextConversationId = conversationId;
        string? ttsUrl = null;
        string? errorMsg = null;

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var msg = await ReceiveTextMessageAsync(ws, ct);
            if (string.IsNullOrEmpty(msg)) break;

            using var doc = JsonDocument.Parse(msg);
            var root = doc.RootElement;
            var msgType = root.TryGetProperty("type", out var tProp) ? tProp.GetString() : null;

            if (msgType == "result")
            {
                if (root.TryGetProperty("success", out var sProp) && sProp.ValueKind == JsonValueKind.False)
                {
                    errorMsg = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var em)
                        ? em.GetString()
                        : "Assist pipeline rejected request.";
                    return new AssistTurnResult(false, recognized, null, nextConversationId, null, errorMsg);
                }
                continue;
            }

            if (msgType != "event" || !root.TryGetProperty("event", out var ev))
                continue;

            var evType = ev.TryGetProperty("type", out var et) ? et.GetString() : null;
            var data = ev.TryGetProperty("data", out var d) ? d : default;

            switch (evType)
            {
                case "run-start":
                    if (onSttHandlerReady != null &&
                        data.ValueKind == JsonValueKind.Object &&
                        data.TryGetProperty("runner_data", out var rd) &&
                        rd.TryGetProperty("stt_binary_handler_id", out var hProp) &&
                        hProp.TryGetInt32(out var handlerInt))
                    {
                        onSttHandlerReady((byte)handlerInt);
                    }
                    break;

                case "stt-end":
                    onStatus?.Invoke("Thinking...");
                    if (data.ValueKind == JsonValueKind.Object &&
                        data.TryGetProperty("stt_output", out var sttOut) &&
                        sttOut.TryGetProperty("text", out var sttText))
                    {
                        recognized = sttText.GetString();
                    }
                    break;

                case "intent-end":
                    if (data.ValueKind == JsonValueKind.Object &&
                        data.TryGetProperty("intent_output", out var intentOut))
                    {
                        ExtractIntentOutput(intentOut, ref speech, ref nextConversationId);
                    }
                    break;

                case "tts-end":
                    if (data.ValueKind == JsonValueKind.Object &&
                        data.TryGetProperty("tts_output", out var ttsOut) &&
                        ttsOut.TryGetProperty("url", out var urlProp))
                    {
                        ttsUrl = ResolveAbsoluteHaUrl(urlProp.GetString());
                    }
                    break;

                case "error":
                    errorMsg = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("message", out var errM)
                        ? errM.GetString()
                        : "Assist error";
                    return new AssistTurnResult(false, recognized, speech, nextConversationId, ttsUrl, errorMsg);

                case "run-end":
                    return new AssistTurnResult(
                        errorMsg == null,
                        recognized,
                        speech ?? "Done.",
                        nextConversationId,
                        ttsUrl,
                        errorMsg);
            }
        }

        if (speech != null || errorMsg != null)
            return new AssistTurnResult(errorMsg == null, recognized, speech, nextConversationId, ttsUrl, errorMsg);

        return null;
    }

    internal static IReadOnlyList<AssistPipelineInfo> ParsePipelineListResponse(string json)
    {
        var results = new List<AssistPipelineInfo>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var result))
                return results;

            var preferredId = result.TryGetProperty("preferred_pipeline", out var prefProp)
                ? prefProp.GetString()
                : null;

            if (result.TryGetProperty("pipelines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in arr.EnumerateArray())
                {
                    var id = p.TryGetProperty("id", out var idP) ? idP.GetString() ?? "" : "";
                    var name = p.TryGetProperty("name", out var nP) ? nP.GetString() ?? id : id;
                    var lang = p.TryGetProperty("language", out var lP) ? lP.GetString() ?? "" : "";
                    if (!string.IsNullOrEmpty(id))
                        results.Add(new AssistPipelineInfo(id, name, lang, string.Equals(id, preferredId, StringComparison.Ordinal)));
                }
            }
        }
        catch { }
        return results;
    }

    internal static AssistTurnResult ParseConversationProcessWebhookResponse(
        string json,
        string recognizedText,
        string? previousConversationId)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? speech = null;
            string? convId = previousConversationId;
            ExtractIntentOutput(doc.RootElement, ref speech, ref convId);
            return new AssistTurnResult(true, recognizedText, speech ?? "Done.", convId, null, null);
        }
        catch (Exception ex)
        {
            return new AssistTurnResult(false, recognizedText, null, previousConversationId, null, ex.Message);
        }
    }

    private static void ExtractIntentOutput(JsonElement intentOut, ref string? speech, ref string? conversationId)
    {
        if (intentOut.TryGetProperty("conversation_id", out var cidProp) && cidProp.ValueKind == JsonValueKind.String)
            conversationId = cidProp.GetString();

        if (intentOut.TryGetProperty("response", out var resp) &&
            resp.TryGetProperty("speech", out var speechObj) &&
            speechObj.TryGetProperty("plain", out var plain) &&
            plain.TryGetProperty("speech", out var speechText))
        {
            speech = speechText.GetString();
        }
    }

    private string? ResolveAbsoluteHaUrl(string? maybeRelative)
    {
        if (string.IsNullOrWhiteSpace(maybeRelative)) return null;
        if (Uri.TryCreate(maybeRelative, UriKind.Absolute, out var abs)) return abs.ToString();
        var baseUrl = ServerUrlResolver.ResolveBaseUrl(_settings.Data)?.TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl)) return null;
        return $"{baseUrl}{(maybeRelative.StartsWith('/') ? maybeRelative : "/" + maybeRelative)}";
    }

    private async Task<ClientWebSocket?> ConnectAuthenticatedWebSocketAsync(CancellationToken ct)
    {
        var baseUrl = ServerUrlResolver.ResolveBaseUrl(_settings.Data);
        var wsUri = WebSocketService.BuildWebSocketUri(baseUrl);
        if (wsUri == null) return null;

        var token = await _tokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token)) return null;

        var ws = new ClientWebSocket();
        ClientCertificateService.ConfigureWebSocket(ws, _settings);
        await ws.ConnectAsync(wsUri, ct);

        var authRequired = await ReceiveTextMessageAsync(ws, ct);
        if (string.IsNullOrEmpty(authRequired))
        {
            ws.Dispose();
            return null;
        }

        var authMsg = JsonSerializer.Serialize(
            new WebSocketAuthMessage { AccessToken = token },
            AppJsonContext.Default.WebSocketAuthMessage);
        await SendJsonAsync(ws, authMsg, ct);

        var authResult = await ReceiveTextMessageAsync(ws, ct);
        if (string.IsNullOrEmpty(authResult) || !authResult.Contains("auth_ok", StringComparison.Ordinal))
        {
            ws.Dispose();
            return null;
        }

        return ws;
    }

    private static Task SendJsonAsync(ClientWebSocket ws, string json, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct);

    private static async Task<string?> ReceiveTextMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var res = await ws.ReceiveAsync(buffer, ct);
            if (res.MessageType == WebSocketMessageType.Close) return null;
            sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
            if (res.EndOfMessage)
                return sb.ToString();
        }
        return null;
    }
}
