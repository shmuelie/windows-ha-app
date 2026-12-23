using System.Text.Json.Serialization;

namespace HAWindows.Models;

public sealed class SensorRegistration
{
    [JsonPropertyName("unique_id")]
    public string UniqueId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "sensor";

    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public object? State { get; set; } = "";

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("device_class")]
    public string? DeviceClass { get; set; }

    [JsonPropertyName("unit_of_measurement")]
    public string? UnitOfMeasurement { get; set; }

    [JsonPropertyName("state_class")]
    public string? StateClass { get; set; }

    [JsonPropertyName("entity_category")]
    public string? EntityCategory { get; set; }

    [JsonPropertyName("attributes")]
    public Dictionary<string, object>? Attributes { get; set; }

    [JsonPropertyName("disabled")]
    public bool? Disabled { get; set; }
}

public sealed class SensorUpdate
{
    [JsonPropertyName("unique_id")]
    public string UniqueId { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "sensor";

    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public object? State { get; set; } = "";

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("attributes")]
    public Dictionary<string, object>? Attributes { get; set; }
}

public sealed class SensorUpdateResult
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("is_disabled")]
    public bool? IsDisabled { get; set; }

    [JsonPropertyName("error")]
    public SensorUpdateError? Error { get; set; }
}

public sealed class SensorUpdateError
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";
}
