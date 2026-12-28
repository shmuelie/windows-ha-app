using System.Text.Json;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

/// <summary>
/// Tests for edge cases, boundary values, and error recovery in models and settings.
/// </summary>
public class EdgeCaseTests
{
    private static SettingsService CreateTempSettings() =>
        new(Path.Combine(Path.GetTempPath(), $"HAWindows.Edge.{Guid.NewGuid():N}.json"));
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
            new HAWindows.Sensors.DisplayBrightnessSensor(),
            new HAWindows.Sensors.NightLightSensor(),
            new HAWindows.Sensors.DisplayHdrSensor(),
            new HAWindows.Sensors.DynamicLightingSensor(),
            new HAWindows.Sensors.BluetoothStateSensor(),
            new HAWindows.Sensors.ConnectedBluetoothDevicesSensor(),
            new HAWindows.Sensors.AudioOutputSensor(),
            new HAWindows.Sensors.AudioInputSensor(),
            new HAWindows.Sensors.AudioVolumeSensor(),
            new HAWindows.Sensors.AudioMutedSensor(),
            new HAWindows.Sensors.MediaSessionSensor(),
            new HAWindows.Sensors.ActiveWindowSensor(),
            new HAWindows.Sensors.ScreenStateSensor(),
            new HAWindows.Sensors.UserActiveSensor(),
            new HAWindows.Sensors.HumanPresenceDeviceSensor(),
            new HAWindows.Sensors.AmbientLightSensor(),
            new HAWindows.Sensors.FocusAssistSensor(),
            new HAWindows.Sensors.PowerSourceSensor(),
            new HAWindows.Sensors.PowerPlanSensor(),
            new HAWindows.Sensors.EnergySaverSensor(),
            new HAWindows.Sensors.PendingRebootSensor(),
            new HAWindows.Sensors.UptimeSensor(),
            new HAWindows.Sensors.ProcessCountSensor(),
            new HAWindows.Sensors.CurrentUserSensor(),
            new HAWindows.Sensors.AppVersionSensor(),
            new HAWindows.Sensors.MicrophoneInUseSensor(),
            new HAWindows.Sensors.CameraInUseSensor(),
            new HAWindows.Sensors.SystemThemeSensor(),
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
        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);

        Assert.NotNull(result);
        Assert.Equal(0, result.ExpiresIn);
    }

    [Fact]
    public void TokenResponse_EmptyAccessToken_Deserializes()
    {
        var json = """{"access_token":"","expires_in":1800,"token_type":"Bearer"}""";
        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);

        Assert.NotNull(result);
        Assert.Equal("", result.AccessToken);
    }

    // --- RegistrationResponse edge cases ---

    [Fact]
    public void RegistrationResponse_EmptyWebhookId_Deserializes()
    {
        var json = """{"webhook_id":""}""";
        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistrationResponse);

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

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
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

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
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

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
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

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.LocationUpdateData);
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

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.LocationUpdateData);
        var doc = JsonDocument.Parse(json);

        Assert.Equal(-33.8688, doc.RootElement.GetProperty("gps")[0].GetDouble(), 0.0001);
        Assert.Equal(151.2093, doc.RootElement.GetProperty("gps")[1].GetDouble(), 0.0001);
    }

    // --- UpdateRegistrationData edge cases ---

    [Fact]
    public void UpdateRegistrationData_AllNull_SerializesEmpty()
    {
        var data = new UpdateRegistrationData();

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.UpdateRegistrationData);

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

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.UpdateRegistrationData);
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

        var json = JsonSerializer.Serialize(request, AppJsonContext.Default.WebhookRequest);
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

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.CallServiceData);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("script", doc.RootElement.GetProperty("domain").GetString());
        Assert.Equal("my_script", doc.RootElement.GetProperty("service").GetString());
        Assert.False(doc.RootElement.TryGetProperty("service_data", out _));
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

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.ConversationProcessData);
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
        var service = CreateTempSettings();
        service.Data.ServerUrl = "http://localhost:8123";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsAuthenticated_FalseWithOnlyRefreshToken()
    {
        var service = CreateTempSettings();
        service.Data.RefreshToken = "token";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_FalseWhenNotAuthenticated_EvenWithWebhookId()
    {
        var service = CreateTempSettings();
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

        var json = JsonSerializer.Serialize(update, AppJsonContext.Default.SensorUpdate);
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

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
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

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(123.4, doc.RootElement.GetProperty("state").GetDouble(), 4);
    }

    [Fact]
    public void FireEventData_NullEventData_OmittedWithWhenWritingNull()
    {
        var data = new FireEventData { EventType = "test_event" };

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.FireEventData);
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

    // --- Empty string boundary tests ---

    [Fact]
    public void IsAuthenticated_FalseWithEmptyServerUrl()
    {
        var service = CreateTempSettings();
        service.Data.ServerUrl = "";
        service.Data.RefreshToken = "token";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsAuthenticated_FalseWithEmptyRefreshToken()
    {
        var service = CreateTempSettings();
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "";
        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_FalseWithEmptyWebhookId()
    {
        var service = CreateTempSettings();
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "token";
        service.Data.WebhookId = "";
        Assert.False(service.IsRegistered);
    }

    // --- SensorUpdate null field omission ---

    [Fact]
    public void SensorUpdate_OmitsNullFields()
    {
        var update = new SensorUpdate
        {
            UniqueId = "test",
            Type = "sensor",
            State = 42,
        };

        var json = JsonSerializer.Serialize(update, AppJsonContext.Default.SensorUpdate);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("test", doc.RootElement.GetProperty("unique_id").GetString());
        Assert.False(doc.RootElement.TryGetProperty("icon", out _));
        Assert.False(doc.RootElement.TryGetProperty("attributes", out _));
    }

    // --- AppSettings camelCase round-trip ---

    [Fact]
    public void AppSettings_CamelCaseRoundTrip_PreservesAllFields()
    {
        var original = new AppSettings
        {
            ServerUrl = "http://ha.local:8123",
            AccessToken = "at",
            RefreshToken = "rt",
            WebhookId = "wh1",
            WebhookSecret = "sec",
            CloudhookUrl = "https://hooks.nabu.casa/x",
            RemoteUiUrl = "https://remote.nabu.casa",
            DeviceId = "abcd1234abcd1234abcd1234abcd1234",
            DeviceName = "TestPC",
            MinimizeToTray = false,
            StartMinimized = true,
            LocationTrackingEnabled = true,
            SensorUpdateIntervalSeconds = 120,
            NotificationsEnabled = false,
            HomeWifiSsid = "MyWiFi",
        };

        var json = JsonSerializer.Serialize(original, SettingsJsonContext.Default.AppSettings);
        var restored = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);

        Assert.NotNull(restored);
        Assert.Equal(original.ServerUrl, restored!.ServerUrl);
        Assert.Equal(original.AccessToken, restored.AccessToken);
        Assert.Equal(original.RefreshToken, restored.RefreshToken);
        Assert.Equal(original.WebhookId, restored.WebhookId);
        Assert.Equal(original.WebhookSecret, restored.WebhookSecret);
        Assert.Equal(original.CloudhookUrl, restored.CloudhookUrl);
        Assert.Equal(original.RemoteUiUrl, restored.RemoteUiUrl);
        Assert.Equal(original.DeviceId, restored.DeviceId);
        Assert.Equal(original.DeviceName, restored.DeviceName);
        Assert.Equal(original.MinimizeToTray, restored.MinimizeToTray);
        Assert.Equal(original.StartMinimized, restored.StartMinimized);
        Assert.Equal(original.LocationTrackingEnabled, restored.LocationTrackingEnabled);
        Assert.Equal(original.SensorUpdateIntervalSeconds, restored.SensorUpdateIntervalSeconds);
        Assert.Equal(original.NotificationsEnabled, restored.NotificationsEnabled);
        Assert.Equal(original.HomeWifiSsid, restored.HomeWifiSsid);
    }

    // --- RegistrationRequest defaults ---

    [Fact]
    public void RegistrationRequest_DefaultValues_SerializeCorrectly()
    {
        var request = new RegistrationRequest();
        var json = JsonSerializer.Serialize(request, AppJsonContext.Default.RegistrationRequest);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("ha_windows", root.GetProperty("app_id").GetString());
        Assert.Equal("HA Windows", root.GetProperty("app_name").GetString());
        Assert.Equal(request.AppVersion, root.GetProperty("app_version").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", request.AppVersion);
        Assert.Equal("Windows", root.GetProperty("os_name").GetString());
        Assert.False(root.GetProperty("supports_encryption").GetBoolean());
    }

    // --- ConversationProcessData null optionals ---

    [Fact]
    public void ConversationProcessData_NullOptionals_Omitted()
    {
        var data = new ConversationProcessData { Text = "hello" };

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.ConversationProcessData);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("hello", doc.RootElement.GetProperty("text").GetString());
        Assert.False(doc.RootElement.TryGetProperty("language", out _));
        Assert.False(doc.RootElement.TryGetProperty("conversation_id", out _));
    }

    // --- AppSettings EnabledSensors round-trip ---

    [Fact]
    public void AppSettings_EnabledSensors_SurvivesCamelCaseRoundTrip()
    {
        var original = new AppSettings();
        original.EnabledSensors["battery_level"] = false;

        var json = JsonSerializer.Serialize(original, SettingsJsonContext.Default.AppSettings);
        var restored = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);

        Assert.NotNull(restored);
        Assert.Equal(original.EnabledSensors.Count, restored!.EnabledSensors.Count);
        Assert.False(restored.EnabledSensors["battery_level"]);
        Assert.True(restored.EnabledSensors["cpu_usage"]);
        foreach (var key in original.EnabledSensors.Keys)
            Assert.True(restored.EnabledSensors.ContainsKey(key), $"Key '{key}' lost in round-trip");
    }

    // --- Forward compatibility ---

    [Fact]
    public void SensorUpdateResult_UnknownJsonProperties_AreIgnored()
    {
        var json = """{ "success": true, "is_disabled": false, "some_future_field": 42 }""";

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.SensorUpdateResult);

        Assert.NotNull(result);
        Assert.True(result!.Success);
        Assert.False(result.IsDisabled);
    }

    [Fact]
    public void RegistrationResponse_UnknownJsonProperties_AreIgnored()
    {
        var json = """{ "webhook_id": "wh1", "new_ha_feature": "value" }""";

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistrationResponse);

        Assert.NotNull(result);
        Assert.Equal("wh1", result!.WebhookId);
    }

    private static List<string> GetWebhookUrls(AppSettings settings)
    {
        var svc = CreateTempSettings();
        svc.Data.WebhookId = settings.WebhookId;
        svc.Data.CloudhookUrl = settings.CloudhookUrl;
        svc.Data.RemoteUiUrl = settings.RemoteUiUrl;
        svc.Data.ServerUrl = settings.ServerUrl;
        svc.Data.HomeWifiSsid = settings.HomeWifiSsid;
        using var tokenSvc = new TokenService(svc);
        using var api = new HaApiService(svc, tokenSvc);
        return new WebhookService(svc, api).GetWebhookUrls();
    }
}
