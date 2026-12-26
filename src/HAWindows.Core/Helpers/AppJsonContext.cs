using System.Text.Json;
using System.Text.Json.Serialization;
using HAWindows.Models;
using HAWindows.Services;

namespace HAWindows;

/// <summary>
/// JSON source generator context for NativeAOT compatibility.
/// Provides compile-time serialization metadata for all types used with System.Text.Json.
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(ServerProfile))]
[JsonSerializable(typeof(List<ServerProfile>))]
[JsonSerializable(typeof(QuickActionItem))]
[JsonSerializable(typeof(List<QuickActionItem>))]
[JsonSerializable(typeof(NotificationHistoryEntry))]
[JsonSerializable(typeof(List<NotificationHistoryEntry>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(RegistrationRequest))]
[JsonSerializable(typeof(RegistrationResponse))]
[JsonSerializable(typeof(WebhookRequest))]
[JsonSerializable(typeof(LocationUpdateData))]
[JsonSerializable(typeof(CallServiceData))]
[JsonSerializable(typeof(FireEventData))]
[JsonSerializable(typeof(UpdateRegistrationData))]
[JsonSerializable(typeof(ConversationProcessData))]
[JsonSerializable(typeof(SensorRegistration))]
[JsonSerializable(typeof(SensorUpdate))]
[JsonSerializable(typeof(SensorUpdate[]))]
[JsonSerializable(typeof(SensorUpdateResult))]
[JsonSerializable(typeof(SensorUpdateError))]
[JsonSerializable(typeof(Dictionary<string, SensorUpdateResult>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(List<Dictionary<string, object>>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(WebSocketAuthMessage))]
[JsonSerializable(typeof(WebSocketSubscribeMessage))]
[JsonSerializable(typeof(WebSocketConfirmMessage))]
[JsonSerializable(typeof(AssistPipelineListRequest))]
[JsonSerializable(typeof(AssistPipelineRunTextRequest))]
[JsonSerializable(typeof(AssistPipelineRunTextInput))]
[JsonSerializable(typeof(AssistPipelineRunVoiceRequest))]
[JsonSerializable(typeof(AssistPipelineRunVoiceInput))]
[JsonSerializable(typeof(ExternalAuthTokenPayload))]
[JsonSerializable(typeof(ExternalBusConfigResponse))]
[JsonSerializable(typeof(ExternalBusConfigResult))]
[JsonSerializable(typeof(ExternalBusSimpleResultResponse))]
[JsonSerializable(typeof(ExternalBusEntityAddToGetActionsResponse))]
[JsonSerializable(typeof(ExternalBusEntityAddToGetActionsResult))]
[JsonSerializable(typeof(ExternalBusEntityAddToActionItem))]
[JsonSerializable(typeof(List<ExternalBusEntityAddToActionItem>))]
[JsonSerializable(typeof(ExternalBusSimpleCommandMessage))]
[JsonSerializable(typeof(ExternalBusNavigateCommandMessage))]
[JsonSerializable(typeof(ExternalBusNavigatePayload))]
[JsonSerializable(typeof(ExternalBusNavigateOptions))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(float))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
public partial class AppJsonContext : JsonSerializerContext;

/// <summary>
/// Same as AppJsonContext but with WriteIndented for settings file.
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(ServerProfile))]
[JsonSerializable(typeof(List<ServerProfile>))]
[JsonSerializable(typeof(QuickActionItem))]
[JsonSerializable(typeof(List<QuickActionItem>))]
[JsonSerializable(typeof(List<string>))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
public partial class SettingsJsonContext : JsonSerializerContext;

// Strongly-typed DTOs to replace anonymous types in WebSocketService
public sealed class WebSocketAuthMessage
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "auth";

    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = "";
}

public sealed class WebSocketSubscribeMessage
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "mobile_app/push_notification_channel";

    [JsonPropertyName("webhook_id")]
    public string WebhookId { get; set; } = "";

    [JsonPropertyName("support_confirm")]
    public bool SupportConfirm { get; set; } = true;
}

public sealed class WebSocketConfirmMessage
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "mobile_app/push_notification_confirm";

    [JsonPropertyName("webhook_id")]
    public string WebhookId { get; set; } = "";

    [JsonPropertyName("confirm_id")]
    public string ConfirmId { get; set; } = "";
}

public sealed class ExternalAuthTokenPayload
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = "";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

public sealed class ExternalBusConfigResponse
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "result";

    [JsonPropertyName("success")]
    public bool Success { get; set; } = true;

    [JsonPropertyName("result")]
    public ExternalBusConfigResult Result { get; set; } = new();
}

public sealed class ExternalBusConfigResult
{
    [JsonPropertyName("hasSettingsScreen")]
    public bool HasSettingsScreen { get; set; } = true;

    [JsonPropertyName("canWriteTag")]
    public bool CanWriteTag { get; set; }

    [JsonPropertyName("hasExoPlayer")]
    public bool HasExoPlayer { get; set; }

    [JsonPropertyName("hasSplashscreen")]
    public bool HasSplashscreen { get; set; } = true;

    [JsonPropertyName("downloadFileSupported")]
    public bool DownloadFileSupported { get; set; } = true;

    [JsonPropertyName("hasAssist")]
    public bool HasAssist { get; set; } = true;

    [JsonPropertyName("hasEntityAddTo")]
    public bool HasEntityAddTo { get; set; } = true;

    [JsonPropertyName("appVersion")]
    public string? AppVersion { get; set; }
}

public sealed class ExternalBusSimpleResultResponse
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "result";

    [JsonPropertyName("success")]
    public bool Success { get; set; } = true;
}

public sealed class ExternalBusEntityAddToGetActionsResponse
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "result";

    [JsonPropertyName("success")]
    public bool Success { get; set; } = true;

    [JsonPropertyName("result")]
    public ExternalBusEntityAddToGetActionsResult Result { get; set; } = new();
}

public sealed class ExternalBusEntityAddToGetActionsResult
{
    [JsonPropertyName("actions")]
    public List<ExternalBusEntityAddToActionItem> Actions { get; set; } = new();
}

public sealed class ExternalBusEntityAddToActionItem
{
    [JsonPropertyName("app_payload")]
    public string AppPayload { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("mdi_icon")]
    public string MdiIcon { get; set; } = "mdi:lightning-bolt";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;
}

public sealed class ExternalBusSimpleCommandMessage
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "command";

    [JsonPropertyName("command")]
    public string Command { get; set; } = "";
}

public sealed class ExternalBusNavigateCommandMessage
{
    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "command";

    [JsonPropertyName("command")]
    public string Command { get; set; } = "navigate";

    [JsonPropertyName("payload")]
    public ExternalBusNavigatePayload Payload { get; set; } = new();
}

public sealed class ExternalBusNavigatePayload
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = "/";

    [JsonPropertyName("options")]
    public ExternalBusNavigateOptions? Options { get; set; }
}

public sealed class ExternalBusNavigateOptions
{
    [JsonPropertyName("replace")]
    public bool Replace { get; set; }
}

public sealed class AssistPipelineListRequest
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "assist_pipeline/pipeline/list";
}

public sealed class AssistPipelineRunTextRequest
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "assist_pipeline/run";

    [JsonPropertyName("start_stage")]
    public string StartStage { get; set; } = "intent";

    [JsonPropertyName("end_stage")]
    public string EndStage { get; set; } = "intent";

    [JsonPropertyName("input")]
    public AssistPipelineRunTextInput Input { get; set; } = new();

    [JsonPropertyName("pipeline")]
    public string? Pipeline { get; set; }

    [JsonPropertyName("conversation_id")]
    public string? ConversationId { get; set; }
}

public sealed class AssistPipelineRunTextInput
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";
}

public sealed class AssistPipelineRunVoiceRequest
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "assist_pipeline/run";

    [JsonPropertyName("start_stage")]
    public string StartStage { get; set; } = "stt";

    [JsonPropertyName("end_stage")]
    public string EndStage { get; set; } = "tts";

    [JsonPropertyName("input")]
    public AssistPipelineRunVoiceInput Input { get; set; } = new();

    [JsonPropertyName("pipeline")]
    public string? Pipeline { get; set; }

    [JsonPropertyName("conversation_id")]
    public string? ConversationId { get; set; }
}

public sealed class AssistPipelineRunVoiceInput
{
    [JsonPropertyName("sample_rate")]
    public int SampleRate { get; set; } = 16000;
}
