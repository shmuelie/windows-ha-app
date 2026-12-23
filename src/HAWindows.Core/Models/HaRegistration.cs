using System.Text.Json.Serialization;

namespace HAWindows.Models;

public sealed class TokenResponse
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = "";

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("token_type")]
    public string TokenType { get; set; } = "Bearer";
}

public sealed class RegistrationRequest
{
    [JsonPropertyName("device_id")]
    public string DeviceId { get; set; } = "";

    [JsonPropertyName("app_id")]
    public string AppId { get; set; } = "ha_windows";

    [JsonPropertyName("app_name")]
    public string AppName { get; set; } = "HA Windows";

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = Services.AssemblyAppInfoProvider.Default.Version;

    [JsonPropertyName("device_name")]
    public string DeviceName { get; set; } = "";

    [JsonPropertyName("manufacturer")]
    public string Manufacturer { get; set; } = "";

    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    [JsonPropertyName("os_name")]
    public string OsName { get; set; } = "Windows";

    [JsonPropertyName("os_version")]
    public string OsVersion { get; set; } = "";

    [JsonPropertyName("supports_encryption")]
    public bool SupportsEncryption { get; set; }

    [JsonPropertyName("app_data")]
    public Dictionary<string, object>? AppData { get; set; }
}

public sealed class RegistrationResponse
{
    [JsonPropertyName("cloudhook_url")]
    public string? CloudhookUrl { get; set; }

    [JsonPropertyName("remote_ui_url")]
    public string? RemoteUiUrl { get; set; }

    [JsonPropertyName("secret")]
    public string? Secret { get; set; }

    [JsonPropertyName("webhook_id")]
    public string WebhookId { get; set; } = "";
}
