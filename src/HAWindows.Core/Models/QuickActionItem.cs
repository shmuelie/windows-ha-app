using System.Text.Json.Serialization;

namespace HAWindows.Models;

/// <summary>
/// A user-pinned Home Assistant entity quick control surfaced in System Tray, Jump List, and Windows 11 Widgets.
/// </summary>
public sealed class QuickActionItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("entityId")]
    public string EntityId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("service")]
    public string? Service { get; set; }

    [JsonPropertyName("pinToTray")]
    public bool PinToTray { get; set; } = true;

    [JsonPropertyName("pinToJumpList")]
    public bool PinToJumpList { get; set; } = true;

    [JsonPropertyName("pinToWidget")]
    public bool PinToWidget { get; set; } = true;

    [JsonIgnore]
    public string Domain => ExtractDomain(EntityId);

    [JsonIgnore]
    public string EffectiveService => !string.IsNullOrWhiteSpace(Service)
        ? Service.Trim()
        : InferDefaultService(EntityId);

    [JsonIgnore]
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : EntityId;

    public QuickActionItem Clone() => new()
    {
        Id = Id,
        EntityId = EntityId,
        Name = Name,
        Service = Service,
        PinToTray = PinToTray,
        PinToJumpList = PinToJumpList,
        PinToWidget = PinToWidget,
    };

    public static string ExtractDomain(string? entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            return "homeassistant";
        var dot = entityId.IndexOf('.');
        return dot > 0 ? entityId[..dot].Trim().ToLowerInvariant() : "homeassistant";
    }

    public static string InferDefaultService(string? entityId) => ExtractDomain(entityId) switch
    {
        "scene" => "turn_on",
        "script" => "turn_on",
        "button" or "input_button" => "press",
        "automation" => "trigger",
        "lock" => "lock",
        "cover" => "toggle",
        "fan" or "light" or "switch" or "input_boolean" or "media_player" or "climate" or "humidifier" => "toggle",
        _ => "toggle",
    };

    public static string InferServiceDomain(string? entityId, string? explicitService = null)
    {
        var domain = ExtractDomain(entityId);
        var svc = !string.IsNullOrWhiteSpace(explicitService) ? explicitService.Trim() : InferDefaultService(entityId);
        if (svc == "toggle" && domain is not ("light" or "switch" or "fan" or "cover" or "input_boolean" or "automation" or "script" or "media_player" or "climate" or "humidifier"))
            return "homeassistant";
        return domain;
    }

    public static string FormatFriendlyNameFromEntityId(string entityId)
    {
        var dot = entityId.IndexOf('.');
        var obj = dot >= 0 && dot + 1 < entityId.Length ? entityId[(dot + 1)..] : entityId;
        var words = obj.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }
}
