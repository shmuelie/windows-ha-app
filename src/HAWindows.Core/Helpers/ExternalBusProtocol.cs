using System.Text.Json;

namespace HAWindows.Helpers;

public abstract record ExternalBusIncomingMessage;

public sealed record ExternalBusGetAuthMessage(string Callback, bool Force) : ExternalBusIncomingMessage;

public sealed record ExternalBusRevokeAuthMessage(string Callback) : ExternalBusIncomingMessage;

public sealed record ExternalBusConfigGetMessage(long Id) : ExternalBusIncomingMessage;

public sealed record ExternalBusConfigScreenShowMessage : ExternalBusIncomingMessage;

public sealed record ExternalBusConnectionStatusMessage(string Event) : ExternalBusIncomingMessage
{
    public bool IsConnected => string.Equals(Event, "connected", StringComparison.OrdinalIgnoreCase);
    public bool IsDisconnected => string.Equals(Event, "disconnected", StringComparison.OrdinalIgnoreCase);
}

public sealed record ExternalBusFrontendLoadedMessage : ExternalBusIncomingMessage;

public sealed record ExternalBusThemeUpdateMessage : ExternalBusIncomingMessage;

public sealed record ExternalBusReloadAndClearCacheMessage : ExternalBusIncomingMessage;

public sealed record ExternalBusKioskModeSetMessage(bool Enabled) : ExternalBusIncomingMessage;

public sealed record ExternalBusKioskModeToggleMessage : ExternalBusIncomingMessage;

public sealed record ExternalBusAssistShowMessage(string? PipelineId, bool StartListening) : ExternalBusIncomingMessage;

public sealed record ExternalBusEntityAddToGetActionsMessage(long Id, string EntityId) : ExternalBusIncomingMessage;

public sealed record ExternalBusEntityAddToMessage(long Id, string EntityId, string AppPayload) : ExternalBusIncomingMessage;

public sealed record ExternalBusCommandResultMessage(
    long Id,
    bool Success,
    string? ErrorCode,
    string? ErrorMessage) : ExternalBusIncomingMessage;

public sealed record ExternalBusUnknownMessage(string? MessageType) : ExternalBusIncomingMessage;

/// <summary>
/// Parses and serializes Home Assistant External Auth and External Bus messages
/// across both V2 (window.externalAppV2) and legacy V1 (window.externalApp) bridges.
/// </summary>
public static class ExternalBusProtocol
{
    public const string ExpectedGetAuthCallback = "externalAuthSetToken";
    public const string ExpectedRevokeAuthCallback = "externalAuthRevokeToken";

    public static bool TryParse(string? rawJson, out ExternalBusIncomingMessage? message)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(rawJson))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (!root.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
                return false;

            var type = typeProp.GetString();
            switch (type)
            {
                case "getExternalAuth":
                case "externalAuth":
                {
                    var payload = root.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object
                        ? p
                        : root;
                    var callback = payload.TryGetProperty("callback", out var cbProp) && cbProp.ValueKind == JsonValueKind.String
                        ? cbProp.GetString()
                        : ExpectedGetAuthCallback;
                    if (!string.Equals(callback, ExpectedGetAuthCallback, StringComparison.Ordinal))
                        return false;

                    var force = payload.TryGetProperty("force", out var forceProp) && forceProp.ValueKind == JsonValueKind.True;
                    message = new ExternalBusGetAuthMessage(ExpectedGetAuthCallback, force);
                    return true;
                }

                case "revokeExternalAuth":
                {
                    var payload = root.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object
                        ? p
                        : root;
                    var callback = payload.TryGetProperty("callback", out var cbProp) && cbProp.ValueKind == JsonValueKind.String
                        ? cbProp.GetString()
                        : ExpectedRevokeAuthCallback;
                    if (!string.Equals(callback, ExpectedRevokeAuthCallback, StringComparison.Ordinal))
                        return false;

                    message = new ExternalBusRevokeAuthMessage(ExpectedRevokeAuthCallback);
                    return true;
                }

                case "externalBus":
                {
                    if (!root.TryGetProperty("payload", out var payload))
                        return false;

                    if (payload.ValueKind == JsonValueKind.String)
                    {
                        var inner = payload.GetString();
                        if (string.IsNullOrWhiteSpace(inner))
                            return false;
                        using var innerDoc = JsonDocument.Parse(inner);
                        return TryParseExternalBusPayload(innerDoc.RootElement, out message);
                    }

                    return TryParseExternalBusPayload(payload, out message);
                }

                default:
                    return TryParseExternalBusPayload(root, out message);
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseExternalBusPayload(JsonElement element, out ExternalBusIncomingMessage? message)
    {
        message = null;
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        if (!element.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
            return false;

        var type = typeProp.GetString();
        switch (type)
        {
            case "config/get":
                if (!element.TryGetProperty("id", out var idProp) ||
                    idProp.ValueKind != JsonValueKind.Number ||
                    !idProp.TryGetInt64(out var msgId))
                {
                    return false;
                }

                message = new ExternalBusConfigGetMessage(msgId);
                return true;

            case "config_screen/show":
                message = new ExternalBusConfigScreenShowMessage();
                return true;

            case "connection-status":
                if (!element.TryGetProperty("payload", out var connPayload) ||
                    connPayload.ValueKind != JsonValueKind.Object ||
                    !connPayload.TryGetProperty("event", out var eventProp) ||
                    eventProp.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                var eventName = eventProp.GetString();
                if (string.IsNullOrWhiteSpace(eventName))
                    return false;

                message = new ExternalBusConnectionStatusMessage(eventName);
                return true;

            case "frontend/loaded":
                message = new ExternalBusFrontendLoadedMessage();
                return true;

            case "theme-update":
                message = new ExternalBusThemeUpdateMessage();
                return true;

            case "frontend/reload_and_clear_cache":
                message = new ExternalBusReloadAndClearCacheMessage();
                return true;

            case "kiosk_mode/set":
            {
                bool enabled = false;
                if (element.TryGetProperty("payload", out var kPayload) && kPayload.ValueKind == JsonValueKind.Object &&
                    kPayload.TryGetProperty("enabled", out var kEnabled))
                {
                    enabled = kEnabled.ValueKind == JsonValueKind.True;
                }
                else if (element.TryGetProperty("enabled", out var rootEnabled))
                {
                    enabled = rootEnabled.ValueKind == JsonValueKind.True;
                }

                message = new ExternalBusKioskModeSetMessage(enabled);
                return true;
            }

            case "kiosk_mode/toggle":
                message = new ExternalBusKioskModeToggleMessage();
                return true;

            case "assist/show":
            {
                string? pipelineId = null;
                bool startListening = false;
                if (element.TryGetProperty("payload", out var aPayload) && aPayload.ValueKind == JsonValueKind.Object)
                {
                    if (aPayload.TryGetProperty("pipeline_id", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                        pipelineId = pProp.GetString();
                    if (aPayload.TryGetProperty("start_listening", out var lProp))
                        startListening = lProp.ValueKind == JsonValueKind.True;
                }
                message = new ExternalBusAssistShowMessage(pipelineId, startListening);
                return true;
            }

            case "entity/add_to/get_actions":
            {
                if (!element.TryGetProperty("id", out var idP) || !idP.TryGetInt64(out var getActionsId))
                    return false;
                string entityId = "";
                if (element.TryGetProperty("payload", out var ep) && ep.ValueKind == JsonValueKind.Object &&
                    ep.TryGetProperty("entity_id", out var eidP) && eidP.ValueKind == JsonValueKind.String)
                {
                    entityId = eidP.GetString() ?? "";
                }
                message = new ExternalBusEntityAddToGetActionsMessage(getActionsId, entityId);
                return true;
            }

            case "entity/add_to":
            {
                long addToId = element.TryGetProperty("id", out var idP) && idP.TryGetInt64(out var idVal) ? idVal : 0;
                string entityId = "";
                string appPayload = "all";
                if (element.TryGetProperty("payload", out var ep) && ep.ValueKind == JsonValueKind.Object)
                {
                    if (ep.TryGetProperty("entity_id", out var eidP) && eidP.ValueKind == JsonValueKind.String)
                        entityId = eidP.GetString() ?? "";
                    if (ep.TryGetProperty("app_payload", out var apP) && apP.ValueKind == JsonValueKind.String)
                        appPayload = apP.GetString() ?? "all";
                }
                if (string.IsNullOrWhiteSpace(entityId))
                    return false;
                message = new ExternalBusEntityAddToMessage(addToId, entityId, appPayload);
                return true;
            }

            case "result":
                if (!element.TryGetProperty("id", out var resIdProp) ||
                    resIdProp.ValueKind != JsonValueKind.Number ||
                    !resIdProp.TryGetInt64(out var resId))
                {
                    return false;
                }

                var success = element.TryGetProperty("success", out var successProp) &&
                              successProp.ValueKind == JsonValueKind.True;
                string? errorCode = null;
                string? errorMessage = null;
                if (element.TryGetProperty("error", out var errorProp) && errorProp.ValueKind == JsonValueKind.Object)
                {
                    if (errorProp.TryGetProperty("code", out var codeProp) && codeProp.ValueKind == JsonValueKind.String)
                        errorCode = codeProp.GetString();
                    if (errorProp.TryGetProperty("message", out var errMsgProp) && errMsgProp.ValueKind == JsonValueKind.String)
                        errorMessage = errMsgProp.GetString();
                }

                message = new ExternalBusCommandResultMessage(resId, success, errorCode, errorMessage);
                return true;

            default:
                message = new ExternalBusUnknownMessage(type);
                return true;
        }
    }

    public static ExternalBusConfigResponse CreateConfigResponse(long id, string? appVersion) =>
        new()
        {
            Id = id,
            Result = new ExternalBusConfigResult
            {
                HasSettingsScreen = true,
                CanWriteTag = false,
                HasExoPlayer = false,
                HasSplashscreen = true,
                DownloadFileSupported = true,
                HasAssist = true,
                HasEntityAddTo = true,
                AppVersion = string.IsNullOrWhiteSpace(appVersion) ? null : appVersion,
            },
        };

    public static string SerializeConfigResponse(long id, string? appVersion) =>
        JsonSerializer.Serialize(CreateConfigResponse(id, appVersion), AppJsonContext.Default.ExternalBusConfigResponse);

    public static string SerializeEntityAddToGetActionsResponse(long id)
    {
        var resp = new ExternalBusEntityAddToGetActionsResponse
        {
            Id = id,
            Result = new ExternalBusEntityAddToGetActionsResult
            {
                Actions =
                [
                    new ExternalBusEntityAddToActionItem { AppPayload = "all", Name = "Windows Quick Controls (Tray, Jump List & Widget)", MdiIcon = "mdi:lightning-bolt" },
                    new ExternalBusEntityAddToActionItem { AppPayload = "tray", Name = "System Tray Menu", MdiIcon = "mdi:dock-bottom" },
                    new ExternalBusEntityAddToActionItem { AppPayload = "jumplist", Name = "Taskbar Jump List", MdiIcon = "mdi:format-list-bulleted" },
                    new ExternalBusEntityAddToActionItem { AppPayload = "widget", Name = "Windows 11 Widget", MdiIcon = "mdi:widgets-outline" },
                ],
            },
        };
        return JsonSerializer.Serialize(resp, AppJsonContext.Default.ExternalBusEntityAddToGetActionsResponse);
    }

    public static string SerializeSimpleResultResponse(long id, bool success = true) =>
        JsonSerializer.Serialize(
            new ExternalBusSimpleResultResponse { Id = id, Success = success },
            AppJsonContext.Default.ExternalBusSimpleResultResponse);

    public static string SerializeNavigateCommand(long id, string path, bool replace = false)
    {
        var normalized = path.StartsWith('/') ? path : "/" + path;
        var cmd = new ExternalBusNavigateCommandMessage
        {
            Id = id,
            Payload = new ExternalBusNavigatePayload
            {
                Path = normalized,
                Options = replace ? new ExternalBusNavigateOptions { Replace = true } : null,
            },
        };
        return JsonSerializer.Serialize(cmd, AppJsonContext.Default.ExternalBusNavigateCommandMessage);
    }

    public static string SerializeSimpleCommand(long id, string command)
    {
        var cmd = new ExternalBusSimpleCommandMessage
        {
            Id = id,
            Command = command,
        };
        return JsonSerializer.Serialize(cmd, AppJsonContext.Default.ExternalBusSimpleCommandMessage);
    }

    public static string BuildExternalBusDispatchScript(string serializedMessageJson) =>
        $"if (typeof window.externalBus === 'function') window.externalBus({serializedMessageJson});";

    public static string BuildAuthTokenCallbackScript(string? accessToken, int expiresIn)
    {
        var callbackJson = JsonSerializer.Serialize(ExpectedGetAuthCallback, AppJsonContext.Default.String);
        if (string.IsNullOrEmpty(accessToken))
        {
            return $"if (typeof window[{callbackJson}] === 'function') window[{callbackJson}](false);";
        }

        var payload = new ExternalAuthTokenPayload
        {
            AccessToken = accessToken,
            ExpiresIn = expiresIn,
        };
        var payloadJson = JsonSerializer.Serialize(payload, AppJsonContext.Default.ExternalAuthTokenPayload);
        return $"if (typeof window[{callbackJson}] === 'function') window[{callbackJson}](true, {payloadJson});";
    }

    public static string BuildRevokeAuthCallbackScript()
    {
        var callbackJson = JsonSerializer.Serialize(ExpectedRevokeAuthCallback, AppJsonContext.Default.String);
        return $"if (typeof window[{callbackJson}] === 'function') window[{callbackJson}](true);";
    }

    public static string BuildInjectionScript(string[] trustedOrigins)
    {
        var originsJson = JsonSerializer.Serialize(trustedOrigins, AppJsonContext.Default.StringArray);
        return $$"""
            (function() {
                if (window !== window.top) return;
                var allowedOrigins = {{originsJson}};
                var currentOrigin = (window.location && window.location.origin || '').toLowerCase();
                var isAllowed = allowedOrigins.some(function(o) { return o.toLowerCase() === currentOrigin; });
                if (!isAllowed) return;

                function parseOptions(options) {
                    if (!options) return {};
                    if (typeof options === 'string') {
                        try { return JSON.parse(options); } catch (e) { return {}; }
                    }
                    return options;
                }

                window.externalAppV2 = {
                    postMessage: function(msg) {
                        window.chrome.webview.postMessage(typeof msg === 'string' ? msg : JSON.stringify(msg));
                    }
                };

                window.externalApp = {
                    getExternalAuth: function(options) {
                        var parsed = parseOptions(options);
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'getExternalAuth',
                            payload: {
                                callback: parsed.callback || 'externalAuthSetToken',
                                force: !!parsed.force
                            }
                        }));
                    },
                    revokeExternalAuth: function(options) {
                        var parsed = parseOptions(options);
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'revokeExternalAuth',
                            payload: {
                                callback: parsed.callback || 'externalAuthRevokeToken'
                            }
                        }));
                    },
                    externalBus: function(msg) {
                        var payload = typeof msg === 'string' ? parseOptions(msg) : msg;
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'externalBus',
                            payload: payload
                        }));
                    }
                };

                window.addEventListener('keydown', function(e) {
                    if (e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key === ',') {
                        e.preventDefault();
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'externalBus',
                            payload: { type: 'config_screen/show' }
                        }));
                    } else if (!e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey && e.key === 'F11') {
                        e.preventDefault();
                        window.chrome.webview.postMessage(JSON.stringify({
                            type: 'externalBus',
                            payload: { type: 'kiosk_mode/toggle' }
                        }));
                    }
                }, true);
            })();
            """;
    }

    public const string DetectThemeDarkModeScript = """
        (function() {
            try {
                var ha = document.querySelector('home-assistant');
                if (ha && ha.hass && ha.hass.themes && typeof ha.hass.themes.darkMode === 'boolean') {
                    return ha.hass.themes.darkMode;
                }
                var style = window.getComputedStyle(document.documentElement);
                var scheme = (style.colorScheme || '').toLowerCase();
                if (scheme === 'dark') return true;
                if (scheme === 'light') return false;
                var bg = style.getPropertyValue('--primary-background-color') || style.backgroundColor || '';
                var match = bg.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)/);
                if (match) {
                    var r = parseInt(match[1], 10), g = parseInt(match[2], 10), b = parseInt(match[3], 10);
                    return (0.299 * r + 0.587 * g + 0.114 * b) < 128;
                }
                var hex = bg.trim();
                if (/^#([0-9a-f]{3}|[0-9a-f]{6})$/i.test(hex)) {
                    var h = hex.slice(1);
                    if (h.length === 3) h = h[0]+h[0]+h[1]+h[1]+h[2]+h[2];
                    var hr = parseInt(h.slice(0, 2), 16), hg = parseInt(h.slice(2, 4), 16), hb = parseInt(h.slice(4, 6), 16);
                    return (0.299 * hr + 0.587 * hg + 0.114 * hb) < 128;
                }
            } catch (e) {}
            return null;
        })();
        """;
}
