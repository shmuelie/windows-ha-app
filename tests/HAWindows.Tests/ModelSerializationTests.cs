using System.Text.Json;
using HAWindows.Models;
using HAWindows.Sensors;
using Xunit;

namespace HAWindows.Tests;

public class ModelSerializationTests
{
    [Fact]
    public void TokenResponse_Deserializes_SnakeCase()
    {
        var json = """
        {
            "access_token": "test-token-123",
            "expires_in": 1800,
            "refresh_token": "refresh-456",
            "token_type": "Bearer"
        }
        """;

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);

        Assert.NotNull(result);
        Assert.Equal("test-token-123", result.AccessToken);
        Assert.Equal(1800, result.ExpiresIn);
        Assert.Equal("refresh-456", result.RefreshToken);
        Assert.Equal("Bearer", result.TokenType);
    }

    [Fact]
    public void TokenResponse_Deserializes_WithoutRefreshToken()
    {
        var json = """
        {
            "access_token": "abc",
            "expires_in": 1800,
            "token_type": "Bearer"
        }
        """;

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);

        Assert.NotNull(result);
        Assert.Equal("abc", result.AccessToken);
        Assert.Null(result.RefreshToken);
    }

    [Fact]
    public void RegistrationRequest_Serializes_SnakeCase()
    {
        var request = new RegistrationRequest
        {
            DeviceId = "dev123",
            AppId = "ha_windows",
            AppName = "HA Windows",
            AppVersion = "1.0.0",
            DeviceName = "TestPC",
            Manufacturer = "TestMfg",
            Model = "TestModel",
            OsName = "Windows",
            OsVersion = "10.0.22621",
            SupportsEncryption = false,
        };

        var json = JsonSerializer.Serialize(request, AppJsonContext.Default.RegistrationRequest);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("dev123", root.GetProperty("device_id").GetString());
        Assert.Equal("ha_windows", root.GetProperty("app_id").GetString());
        Assert.Equal("HA Windows", root.GetProperty("app_name").GetString());
        Assert.Equal("TestPC", root.GetProperty("device_name").GetString());
        Assert.Equal("Windows", root.GetProperty("os_name").GetString());
        Assert.False(root.GetProperty("supports_encryption").GetBoolean());
    }

    [Fact]
    public void RegistrationResponse_Deserializes_AllFields()
    {
        var json = """
        {
            "cloudhook_url": "https://hooks.nabu.casa/abc",
            "remote_ui_url": "https://abc.ui.nabu.casa",
            "secret": "mysecret",
            "webhook_id": "webhook123"
        }
        """;

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistrationResponse);

        Assert.NotNull(result);
        Assert.Equal("https://hooks.nabu.casa/abc", result.CloudhookUrl);
        Assert.Equal("https://abc.ui.nabu.casa", result.RemoteUiUrl);
        Assert.Equal("mysecret", result.Secret);
        Assert.Equal("webhook123", result.WebhookId);
    }

    [Fact]
    public void RegistrationResponse_Deserializes_MinimalFields()
    {
        var json = """{ "webhook_id": "wh1" }""";

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistrationResponse);

        Assert.NotNull(result);
        Assert.Equal("wh1", result.WebhookId);
        Assert.Null(result.CloudhookUrl);
        Assert.Null(result.RemoteUiUrl);
        Assert.Null(result.Secret);
    }

    [Fact]
    public void SensorRegistration_Serializes_CorrectFormat()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "battery_level",
            Name = "Battery Level",
            Type = "sensor",
            State = 85,
            Icon = "mdi:battery",
            DeviceClass = "battery",
            UnitOfMeasurement = "%",
            StateClass = "measurement",
            EntityCategory = "diagnostic",
        };

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("battery_level", root.GetProperty("unique_id").GetString());
        Assert.Equal("Battery Level", root.GetProperty("name").GetString());
        Assert.Equal("sensor", root.GetProperty("type").GetString());
        Assert.Equal(85, root.GetProperty("state").GetInt32());
        Assert.Equal("mdi:battery", root.GetProperty("icon").GetString());
        Assert.Equal("battery", root.GetProperty("device_class").GetString());
        Assert.Equal("%", root.GetProperty("unit_of_measurement").GetString());
        Assert.Equal("measurement", root.GetProperty("state_class").GetString());
        Assert.Equal("diagnostic", root.GetProperty("entity_category").GetString());
    }

    [Fact]
    public void SensorRegistration_OmitsNullFields()
    {
        var reg = new SensorRegistration
        {
            UniqueId = "test",
            Name = "Test",
            Type = "sensor",
            State = "on",
        };

        var json = JsonSerializer.Serialize(reg, AppJsonContext.Default.SensorRegistration);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.False(root.TryGetProperty("icon", out _));
        Assert.False(root.TryGetProperty("device_class", out _));
        Assert.False(root.TryGetProperty("unit_of_measurement", out _));
        Assert.False(root.TryGetProperty("state_class", out _));
        Assert.False(root.TryGetProperty("entity_category", out _));
        Assert.False(root.TryGetProperty("attributes", out _));
        Assert.False(root.TryGetProperty("disabled", out _));
    }

    [Fact]
    public void SensorUpdate_Serializes_Correctly()
    {
        var update = new SensorUpdate
        {
            UniqueId = "cpu_usage",
            Type = "sensor",
            State = 42,
            Icon = "mdi:cpu-64-bit",
            Attributes = new Dictionary<string, object>
            {
                ["processor_count"] = 8,
            },
        };

        var json = JsonSerializer.Serialize(update, AppJsonContext.Default.SensorUpdate);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("cpu_usage", root.GetProperty("unique_id").GetString());
        Assert.Equal(42, root.GetProperty("state").GetInt32());
        Assert.Equal(8, root.GetProperty("attributes").GetProperty("processor_count").GetInt32());
    }

    [Fact]
    public void SensorUpdateResult_Deserializes_Success()
    {
        var json = """{ "success": true }""";
        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.SensorUpdateResult);

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Null(result.IsDisabled);
        Assert.Null(result.Error);
    }

    [Fact]
    public void SensorUpdateResult_Deserializes_Disabled()
    {
        var json = """{ "success": true, "is_disabled": true }""";
        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.SensorUpdateResult);

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.True(result.IsDisabled);
    }

    [Fact]
    public void SensorUpdateResult_Deserializes_Error()
    {
        var json = """
        {
            "success": false,
            "error": {
                "code": "not_registered",
                "message": "Entity is not registered"
            }
        }
        """;

        var result = JsonSerializer.Deserialize(json, AppJsonContext.Default.SensorUpdateResult);

        Assert.NotNull(result);
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Equal("not_registered", result.Error.Code);
        Assert.Equal("Entity is not registered", result.Error.Message);
    }

    [Fact]
    public void WebhookRequest_Serializes_WithData()
    {
        var request = new WebhookRequest
        {
            Type = "update_location",
            Data = new LocationUpdateData
            {
                Gps = [51.5074, -0.1278],
                GpsAccuracy = 10,
                Battery = 85,
            },
        };

        var json = JsonSerializer.Serialize(request, AppJsonContext.Default.WebhookRequest);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("update_location", root.GetProperty("type").GetString());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("data").ValueKind);
    }

    [Fact]
    public void LocationUpdateData_Serializes_OptionalFieldsOmitted()
    {
        var data = new LocationUpdateData
        {
            Gps = [40.7128, -74.0060],
            GpsAccuracy = 50,
        };

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.LocationUpdateData);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(40.7128, root.GetProperty("gps")[0].GetDouble(), 0.0001);
        Assert.Equal(-74.0060, root.GetProperty("gps")[1].GetDouble(), 0.0001);
        Assert.Equal(50, root.GetProperty("gps_accuracy").GetInt32());
        Assert.False(root.TryGetProperty("speed", out _));
        Assert.False(root.TryGetProperty("altitude", out _));
    }

    [Fact]
    public void CallServiceData_Serializes_CorrectFormat()
    {
        var data = new CallServiceData
        {
            Domain = "light",
            Service = "turn_on",
            ServiceData = new Dictionary<string, object>
            {
                ["entity_id"] = "light.kitchen",
            },
        };

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.CallServiceData);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("light", root.GetProperty("domain").GetString());
        Assert.Equal("turn_on", root.GetProperty("service").GetString());
        Assert.Equal("light.kitchen",
            root.GetProperty("service_data").GetProperty("entity_id").GetString());
    }

    [Fact]
    public void BatchSensorUpdateResults_Deserialize_AsDictionary()
    {
        var json = """
        {
            "battery_level": { "success": true },
            "battery_state": { "success": true, "is_disabled": true },
            "cpu_usage": { "success": false, "error": { "code": "not_registered", "message": "Not found" } }
        }
        """;

        var results = JsonSerializer.Deserialize(json, AppJsonContext.Default.DictionaryStringSensorUpdateResult);

        Assert.NotNull(results);
        Assert.Equal(3, results.Count);
        Assert.True(results["battery_level"].Success);
        Assert.True(results["battery_state"].IsDisabled);
        Assert.False(results["cpu_usage"].Success);
        Assert.Equal("not_registered", results["cpu_usage"].Error!.Code);
    }

    [Fact]
    public void FireEventData_Serializes_CorrectFormat()
    {
        var data = new FireEventData
        {
            EventType = "my_custom_event",
            EventData = new Dictionary<string, object>
            {
                ["something"] = 50,
            },
        };

        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.FireEventData);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("my_custom_event", root.GetProperty("event_type").GetString());
        Assert.Equal(50, root.GetProperty("event_data").GetProperty("something").GetInt32());
    }

    [Fact]
    public void RegistrationRequest_Serializes_AllFields()
    {
        var request = new RegistrationRequest
        {
            DeviceId = "dev123",
            AppId = "ha_windows",
            AppName = "HA Windows",
            AppVersion = "1.0.0",
            DeviceName = "TestPC",
            Manufacturer = "TestMfg",
            Model = "TestModel",
            OsName = "Windows",
            OsVersion = "10.0.22621",
            SupportsEncryption = false,
            AppData = new Dictionary<string, object>
            {
                ["push_websocket_channel"] = true,
            },
        };

        var json = JsonSerializer.Serialize(request, AppJsonContext.Default.RegistrationRequest);
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("1.0.0", root.GetProperty("app_version").GetString());
        Assert.Equal("TestModel", root.GetProperty("model").GetString());
        Assert.Equal("10.0.22621", root.GetProperty("os_version").GetString());
        Assert.Equal("TestMfg", root.GetProperty("manufacturer").GetString());
        Assert.True(root.GetProperty("app_data").GetProperty("push_websocket_channel").GetBoolean());
    }

    [Fact]
    public async Task AppJsonContext_Serializes_All24Sensors_RegisterAndBatchUpdate()
    {
        ISensor[] allSensors =
        [
            new BatteryLevelSensor(), new BatteryStateSensor(),
            new NetworkTypeSensor(), new WifiSsidSensor(), new WifiSignalSensor(),
            new MemoryUsageSensor(), new MemoryAvailableSensor(),
            new CpuUsageSensor(),
            new StorageFreeSensor(), new StorageUsedPercentSensor(),
            new DisplayCountSensor(), new PrimaryDisplayResolutionSensor(),
            new BluetoothStateSensor(),
            new AudioOutputSensor(), new AudioVolumeSensor(),
            new ActiveWindowSensor(), new ScreenStateSensor(),
            new PowerSourceSensor(), new UptimeSensor(),
            new ProcessCountSensor(), new CurrentUserSensor(),
            new MicrophoneInUseSensor(), new CameraInUseSensor(),
            new SystemThemeSensor(),
        ];

        var updates = new List<SensorUpdate>();
        foreach (var sensor in allSensors)
        {
            var reg = await sensor.GetRegistrationAsync();
            var regPayload = new WebhookRequest { Type = "register_sensor", Data = reg };
            var regJson = JsonSerializer.Serialize(regPayload, AppJsonContext.Default.WebhookRequest);
            Assert.Contains(sensor.UniqueId, regJson);

            updates.Add(await sensor.GetUpdateAsync());
        }

        var batchPayload = new WebhookRequest { Type = "update_sensor_states", Data = updates.ToArray() };
        var batchJson = JsonSerializer.Serialize(batchPayload, AppJsonContext.Default.WebhookRequest);
        using var doc = JsonDocument.Parse(batchJson);
        Assert.Equal("update_sensor_states", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(24, doc.RootElement.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public void AppJsonContext_Serializes_NotificationActionFireEvent()
    {
        var payload = new WebhookRequest
        {
            Type = "fire_event",
            Data = new FireEventData
            {
                EventType = "mobile_app_notification_action",
                EventData = new Dictionary<string, object> { ["action"] = "ACK_ALARM" },
            },
        };

        var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.WebhookRequest);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("fire_event", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("mobile_app_notification_action", doc.RootElement.GetProperty("data").GetProperty("event_type").GetString());
        Assert.Equal("ACK_ALARM", doc.RootElement.GetProperty("data").GetProperty("event_data").GetProperty("action").GetString());
    }

    [Fact]
    public void AppJsonContext_Serializes_NullNumericSensorStateExplicitly()
    {
        var update = new SensorUpdate { UniqueId = "wifi_signal", Type = "sensor", State = null };
        var json = JsonSerializer.Serialize(update, AppJsonContext.Default.SensorUpdate);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("state", out var stateProp));
        Assert.Equal(JsonValueKind.Null, stateProp.ValueKind);
    }
}
