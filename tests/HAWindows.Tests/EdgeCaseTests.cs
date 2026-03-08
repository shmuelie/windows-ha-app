using System.Text.Json;
using HAWindows.Models;
using Xunit;

namespace HAWindows.Tests;

/// <summary>
/// Tests for edge cases, boundary values, and error recovery in models and settings.
/// </summary>
public class EdgeCaseTests
{
    // --- AppSettings sensor map completeness ---

    [Fact]
    public void EnabledSensors_ContainsAllKnownSensorIds()
    {
        var settings = new AppSettings();
        var allSensors = new HAWindows.Sensors.ISensor[]
        {
            new HAWindows.Sensors.BatteryLevelSensor(),
            new HAWindows.Sensors.BatteryStateSensor(),
            new HAWindows.Sensors.NetworkTypeSensor(),
            new HAWindows.Sensors.WifiSsidSensor(),
            new HAWindows.Sensors.WifiSignalSensor(),
            new HAWindows.Sensors.MemoryUsageSensor(),
            new HAWindows.Sensors.MemoryAvailableSensor(),
            new HAWindows.Sensors.CpuUsageSensor(),
            new HAWindows.Sensors.StorageFreeSensor(),
            new HAWindows.Sensors.StorageUsedPercentSensor(),
            new HAWindows.Sensors.DisplayCountSensor(),
            new HAWindows.Sensors.PrimaryDisplayResolutionSensor(),
            new HAWindows.Sensors.BluetoothStateSensor(),
            new HAWindows.Sensors.AudioOutputSensor(),
            new HAWindows.Sensors.AudioVolumeSensor(),
        };

        var sensorIds = allSensors.Select(s => s.UniqueId).ToHashSet();
        var settingsIds = settings.EnabledSensors.Keys.ToHashSet();

        var missing = sensorIds.Except(settingsIds).ToList();
        var extra = settingsIds.Except(sensorIds).ToList();

        Assert.True(missing.Count == 0,
            $"Sensors missing from AppSettings.EnabledSensors: {string.Join(", ", missing)}");
        Assert.True(extra.Count == 0,
            $"Extra keys in AppSettings.EnabledSensors with no matching sensor: {string.Join(", ", extra)}");
    }

    // --- TokenResponse edge cases ---

    [Fact]
    public void TokenResponse_ZeroExpiresIn_Deserializes()
    {
        var json = """{"access_token":"t","expires_in":0,"token_type":"Bearer"}""";
        var result = JsonSerializer.Deserialize<TokenResponse>(json);

        Assert.NotNull(result);
        Assert.Equal(0, result.ExpiresIn);
    }

    [Fact]
    public void TokenResponse_EmptyAccessToken_Deserializes()
    {
        var json = """{"access_token":"","expires_in":1800,"token_type":"Bearer"}""";
        var result = JsonSerializer.Deserialize<TokenResponse>(json);

        Assert.NotNull(result);
        Assert.Equal("", result.AccessToken);
    }

    // --- RegistrationResponse edge cases ---

    [Fact]
    public void RegistrationResponse_EmptyWebhookId_Deserializes()
    {
        var json = """{"webhook_id":""}""";
        var result = JsonSerializer.Deserialize<RegistrationResponse>(json);

        Assert.NotNull(result);
        Assert.Equal("", result.WebhookId);
    }

    // --- SensorRegistration edge cases ---

    [Fact]
    public void SensorRegistration_BooleanState_Serializes()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "bt",
            Name = "Bluetooth",
            Type = "binary_sensor",
            State = true,
        };

        var json = JsonSerializer.Serialize(reg);
        var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("state").GetBoolean());
    }

    [Fact]
    public void SensorRegistration_StringState_Serializes()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "net",
            Name = "Network",
            Type = "sensor",
            State = "wifi",
        };

        var json = JsonSerializer.Serialize(reg);
        var doc = JsonDocument.Parse(json);

        Assert.Equal("wifi", doc.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public void SensorRegistration_DisabledFlag_Serializes()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "test",
            Name = "Test",
            Type = "sensor",
            State = 0,
            Disabled = true,
        };

        var json = JsonSerializer.Serialize(reg);
        var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("disabled").GetBoolean());
    }

    // --- LocationUpdateData edge cases ---

    [Fact]
    public void LocationUpdateData_AllOptionalFields_Serializes()
    {
        var data = new LocationUpdateData
        {
            Gps = [51.5, -0.1],
            GpsAccuracy = 10,
            Battery = 85,
            Speed = 5,
            Altitude = 30,
            Course = 180,
            VerticalAccuracy = 3,
        };

        var json = JsonSerializer.Serialize(data);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(85, root.GetProperty("battery").GetInt32());
        Assert.Equal(5, root.GetProperty("speed").GetInt32());
        Assert.Equal(30, root.GetProperty("altitude").GetInt32());
        Assert.Equal(180, root.GetProperty("course").GetInt32());
        Assert.Equal(3, root.GetProperty("vertical_accuracy").GetInt32());
    }

    [Fact]
    public void LocationUpdateData_NegativeCoordinates_Serializes()
    {
        var data = new LocationUpdateData
        {
            Gps = [-33.8688, 151.2093],
            GpsAccuracy = 5,
        };

        var json = JsonSerializer.Serialize(data);
        var doc = JsonDocument.Parse(json);

        Assert.Equal(-33.8688, doc.RootElement.GetProperty("gps")[0].GetDouble(), 0.0001);
        Assert.Equal(151.2093, doc.RootElement.GetProperty("gps")[1].GetDouble(), 0.0001);
    }

    // --- UpdateRegistrationData edge cases ---

    [Fact]
    public void UpdateRegistrationData_AllNull_SerializesEmpty()
    {
        var data = new UpdateRegistrationData();

        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var json = JsonSerializer.Serialize(data, options);

        Assert.Equal("{}", json);
    }

    [Fact]
    public void UpdateRegistrationData_PartialUpdate_OnlyIncludesSetFields()
    {
        var data = new UpdateRegistrationData
        {
            AppVersion = "2.0.0",
            DeviceName = "NewName",
        };

        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var json = JsonSerializer.Serialize(data, options);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("2.0.0", root.GetProperty("app_version").GetString());
        Assert.Equal("NewName", root.GetProperty("device_name").GetString());
        Assert.False(root.TryGetProperty("manufacturer", out _));
        Assert.False(root.TryGetProperty("model", out _));
    }

    // --- WebhookRequest edge cases ---

    [Fact]
    public void WebhookRequest_NullData_Serializes()
    {
        var request = new WebhookRequest { Type = "get_config", Data = null };

        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var json = JsonSerializer.Serialize(request, options);
        var doc = JsonDocument.Parse(json);

        Assert.Equal("get_config", doc.RootElement.GetProperty("type").GetString());
        Assert.False(doc.RootElement.TryGetProperty("data", out _));
    }

    // --- CallServiceData ---

    [Fact]
    public void CallServiceData_NullServiceData_Serializes()
    {
        var data = new CallServiceData
        {
            Domain = "script",
            Service = "my_script",
        };

        var json = JsonSerializer.Serialize(data);
        var doc = JsonDocument.Parse(json);

        Assert.Equal("script", doc.RootElement.GetProperty("domain").GetString());
        Assert.Equal("my_script", doc.RootElement.GetProperty("service").GetString());
    }

    // --- ConversationProcessData ---

    [Fact]
    public void ConversationProcessData_Serializes()
    {
        var data = new ConversationProcessData
        {
            Text = "Turn on the lights",
            Language = "en",
            ConversationId = "abc",
        };

        var json = JsonSerializer.Serialize(data);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("Turn on the lights", root.GetProperty("text").GetString());
        Assert.Equal("en", root.GetProperty("language").GetString());
        Assert.Equal("abc", root.GetProperty("conversation_id").GetString());
    }

    // --- SettingsService ---

    [Fact]
    public void IsAuthenticated_FalseWithOnlyServerUrl()
    {
        var service = new HAWindows.Services.SettingsService();
        service.Data.ServerUrl = "http://localhost:8123";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsAuthenticated_FalseWithOnlyRefreshToken()
    {
        var service = new HAWindows.Services.SettingsService();
        service.Data.RefreshToken = "token";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_FalseWhenNotAuthenticated_EvenWithWebhookId()
    {
        var service = new HAWindows.Services.SettingsService();
        service.Data.WebhookId = "wh123";
        Assert.False(service.IsRegistered);
    }

    [Fact]
    public void EnabledSensors_AllDefaultToTrue()
    {
        var settings = new AppSettings();
        Assert.All(settings.EnabledSensors.Values, v => Assert.True(v));
    }

    // --- Model edge cases ---

    [Fact]
    public void SensorUpdate_StringState_Serializes()
    {
        var update = new SensorUpdate
        {
            UniqueId = "cpu_usage",
            Type = "sensor",
            State = "unknown",
        };

        var json = JsonSerializer.Serialize(update);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("unknown", doc.RootElement.GetProperty("state").GetString());
    }

    [Fact]
    public void SensorRegistration_WithAttributes_Serializes()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "cpu_usage",
            Name = "CPU Usage",
            Type = "sensor",
            State = 50,
            Attributes = new Dictionary<string, object> { ["processor_count"] = 8 },
        };

        var json = JsonSerializer.Serialize(reg);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(8, doc.RootElement.GetProperty("attributes").GetProperty("processor_count").GetInt32());
    }

    [Fact]
    public void SensorRegistration_DoubleState_Serializes()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "storage_free",
            Name = "Storage Free",
            Type = "sensor",
            State = 123.4,
        };

        var json = JsonSerializer.Serialize(reg);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(123.4, doc.RootElement.GetProperty("state").GetDouble(), 4);
    }

    [Fact]
    public void FireEventData_NullEventData_OmittedWithWhenWritingNull()
    {
        var data = new FireEventData { EventType = "test_event" };

        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var json = JsonSerializer.Serialize(data, options);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("test_event", doc.RootElement.GetProperty("event_type").GetString());
        Assert.False(doc.RootElement.TryGetProperty("event_data", out _));
    }

    // --- Webhook URL edge cases ---

    [Fact]
    public void WebhookUrls_EmptyWebhookId_ReturnsEmpty()
    {
        var settings = new AppSettings
        {
            WebhookId = "",
            ServerUrl = "http://localhost:8123",
        };

        var urls = GetWebhookUrls(settings);
        Assert.Empty(urls);
    }

    [Fact]
    public void WebhookUrls_SpecialCharsInWebhookId_Preserved()
    {
        var settings = new AppSettings
        {
            WebhookId = "abc-def_123",
            ServerUrl = "http://ha.local:8123",
        };

        var urls = GetWebhookUrls(settings);
        Assert.Single(urls);
        Assert.Contains("abc-def_123", urls[0]);
    }

    private static List<string> GetWebhookUrls(AppSettings settings)
    {
        var urls = new List<string>();
        var webhookId = settings.WebhookId;

        if (!string.IsNullOrEmpty(webhookId))
        {
            if (!string.IsNullOrEmpty(settings.CloudhookUrl))
                urls.Add(settings.CloudhookUrl);
            if (!string.IsNullOrEmpty(settings.RemoteUiUrl))
                urls.Add($"{settings.RemoteUiUrl.TrimEnd('/')}/api/webhook/{webhookId}");
            if (!string.IsNullOrEmpty(settings.ServerUrl))
                urls.Add($"{settings.ServerUrl.TrimEnd('/')}/api/webhook/{webhookId}");
        }

        return urls;
    }
}
