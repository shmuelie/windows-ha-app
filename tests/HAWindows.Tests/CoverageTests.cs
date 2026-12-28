using System.Text.Json;
using HAWindows.Models;
using HAWindows.Sensors;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

/// <summary>
/// Tests targeting remaining coverage gaps across all testable code.
/// </summary>
public class CoverageTests
{
    // === Sensor count and consistency ===

    [Fact]
    public void TotalSensorCount_MatchesDefaultEnabledSensors()
    {
        var sensors = CreateAllSensors();
        Assert.Equal(40, sensors.Length);
        Assert.Equal(AppSettings.CreateDefaultEnabledSensors().Count, sensors.Length);
    }

    [Fact]
    public void EnabledSensors_Count_Is40()
    {
        var settings = new AppSettings();
        Assert.Equal(40, settings.EnabledSensors.Count);
    }

    [Fact]
    public void AllSensors_DeviceClass_IsValidOrNull()
    {
        // Valid HA device classes for sensor and binary_sensor
        var validSensorClasses = new HashSet<string?>
        {
            null, "battery", "data_size", "duration", "connectivity", "occupancy", "update", "illuminance",
        };

        foreach (var sensor in CreateAllSensors())
        {
            Assert.Contains(sensor.DeviceClass, validSensorClasses);
        }
    }

    [Fact]
    public void AllSensors_StateClass_IsValidOrNull()
    {
        var validStateClasses = new HashSet<string?>
        {
            null, "measurement", "total_increasing",
        };

        foreach (var sensor in CreateAllSensors())
        {
            Assert.Contains(sensor.StateClass, validStateClasses);
        }
    }

    [Fact]
    public void AllSensors_SensorType_MatchesBoolReturnType()
    {
        // Binary sensors should return bool, regular sensors should not
        var binarySensors = CreateAllSensors()
            .Where(s => s.SensorType == "binary_sensor")
            .ToList();

        Assert.Equal(10, binarySensors.Count); // bluetooth, audio_muted, user_active, human_presence, night_light, display_hdr, energy_saver, pending_reboot, microphone, camera
        foreach (var sensor in binarySensors)
        {
            Assert.Null(sensor.UnitOfMeasurement);
            Assert.Null(sensor.StateClass);
        }
    }

    // === Model default values ===

    [Fact]
    public void WebhookRequest_DefaultType_IsEmpty()
    {
        var req = new WebhookRequest();
        Assert.Equal("", req.Type);
        Assert.Null(req.Data);
    }

    [Fact]
    public void TokenResponse_Defaults()
    {
        var resp = new TokenResponse();
        Assert.Equal("", resp.AccessToken);
        Assert.Equal(0, resp.ExpiresIn);
        Assert.Null(resp.RefreshToken);
        Assert.Equal("Bearer", resp.TokenType);
    }

    [Fact]
    public void SensorUpdateError_Defaults()
    {
        var err = new SensorUpdateError();
        Assert.Equal("", err.Code);
        Assert.Equal("", err.Message);
    }

    [Fact]
    public void SensorRegistration_Defaults()
    {
        var reg = new SensorRegistration();
        Assert.Equal("", reg.UniqueId);
        Assert.Equal("", reg.Name);
        Assert.Equal("sensor", reg.Type);
        Assert.Null(reg.Icon);
        Assert.Null(reg.DeviceClass);
        Assert.Null(reg.Disabled);
    }

    [Fact]
    public void SensorUpdate_Defaults()
    {
        var update = new SensorUpdate();
        Assert.Equal("", update.UniqueId);
        Assert.Equal("sensor", update.Type);
        Assert.Null(update.Icon);
        Assert.Null(update.Attributes);
    }

    // === AppSettings nullable defaults ===

    [Fact]
    public void AppSettings_NullableStringProps_DefaultNull()
    {
        var s = new AppSettings();
        Assert.Null(s.ServerUrl);
        Assert.Null(s.AccessToken);
        Assert.Null(s.RefreshToken);
        Assert.Null(s.WebhookId);
        Assert.Null(s.WebhookSecret);
        Assert.Null(s.CloudhookUrl);
        Assert.Null(s.RemoteUiUrl);
        Assert.Null(s.DeviceId);
        Assert.Null(s.DeviceName);
        Assert.Null(s.HomeWifiSsid);
    }

    // === Model serialization roundtrip completeness ===

    [Fact]
    public void RegistrationRequest_NullAppData_OmittedWithWhenWritingNull()
    {
        var req = new RegistrationRequest { DeviceId = "d1" };
        var json = JsonSerializer.Serialize(req, AppJsonContext.Default.RegistrationRequest);
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.TryGetProperty("app_data", out _));
    }

    [Fact]
    public void SensorUpdateError_FullRoundTrip()
    {
        var json = """{"code": "invalid_format", "message": "Unexpected value for type"}""";
        var err = JsonSerializer.Deserialize(json, AppJsonContext.Default.SensorUpdateError);

        Assert.NotNull(err);
        Assert.Equal("invalid_format", err!.Code);
        Assert.Equal("Unexpected value for type", err.Message);

        var reserialized = JsonSerializer.Serialize(err, AppJsonContext.Default.SensorUpdateError);
        Assert.Contains("invalid_format", reserialized);
        Assert.Contains("Unexpected value for type", reserialized);
    }

    [Fact]
    public void TokenResponse_FullRoundTrip()
    {
        var original = new TokenResponse
        {
            AccessToken = "abc",
            ExpiresIn = 1800,
            RefreshToken = "def",
            TokenType = "Bearer",
        };

        var json = JsonSerializer.Serialize(original, AppJsonContext.Default.TokenResponse);
        var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);

        Assert.NotNull(restored);
        Assert.Equal(original.AccessToken, restored!.AccessToken);
        Assert.Equal(original.ExpiresIn, restored.ExpiresIn);
        Assert.Equal(original.RefreshToken, restored.RefreshToken);
        Assert.Equal(original.TokenType, restored.TokenType);
    }

    [Fact]
    public void RegistrationResponse_FullRoundTrip()
    {
        var original = new RegistrationResponse
        {
            CloudhookUrl = "https://hooks.nabu.casa/abc",
            RemoteUiUrl = "https://remote.ui",
            Secret = "secret123",
            WebhookId = "wh1",
        };

        var json = JsonSerializer.Serialize(original, AppJsonContext.Default.RegistrationResponse);
        var restored = JsonSerializer.Deserialize(json, AppJsonContext.Default.RegistrationResponse);

        Assert.NotNull(restored);
        Assert.Equal(original.CloudhookUrl, restored!.CloudhookUrl);
        Assert.Equal(original.RemoteUiUrl, restored.RemoteUiUrl);
        Assert.Equal(original.Secret, restored.Secret);
        Assert.Equal(original.WebhookId, restored.WebhookId);
    }

    // === Webhook URL edge cases ===

    [Fact]
    public void WebhookUrls_RemoteUiTrailingSlash_Normalized()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh1",
            RemoteUiUrl = "https://remote.ui.nabu.casa/",
            ServerUrl = "http://ha.local:8123",
        };

        var urls = GetWebhookUrls(settings);
        Assert.Equal(2, urls.Count);
        Assert.Equal("https://remote.ui.nabu.casa/api/webhook/wh1", urls[0]);
        Assert.Equal("http://ha.local:8123/api/webhook/wh1", urls[1]);
    }

    [Fact]
    public void WebhookUrls_OnlyRemoteUi_ReturnsOneUrl()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh1",
            RemoteUiUrl = "https://remote.ui",
        };

        var urls = GetWebhookUrls(settings);
        Assert.Single(urls);
        Assert.Equal("https://remote.ui/api/webhook/wh1", urls[0]);
    }

    // === Sensor attribute coverage ===

    [Fact]
    public async Task BatteryStateSensor_HasPowerSaveModeAttribute()
    {
        var sensor = new BatteryStateSensor();
        var attrs = await sensor.GetAttributesAsync();

        if (attrs != null)
        {
            Assert.True(attrs.ContainsKey("power_save_mode"));
            Assert.IsType<bool>(attrs["power_save_mode"]);
        }
    }

    [Fact]
    public async Task NetworkTypeSensor_HasAttributes()
    {
        var sensor = new NetworkTypeSensor();
        var attrs = await sensor.GetAttributesAsync();

        if (attrs != null)
        {
            Assert.True(attrs.ContainsKey("network_name") || attrs.ContainsKey("connectivity_level"));
        }
    }

    [Fact]
    public async Task PrimaryDisplayResolutionSensor_HasAttributes()
    {
        var sensor = new PrimaryDisplayResolutionSensor();
        var attrs = await sensor.GetAttributesAsync();

        if (attrs != null)
        {
            Assert.True(attrs.ContainsKey("adapter_name") || attrs.ContainsKey("refresh_rate"));
        }
    }

    [Fact]
    public async Task ActiveWindowSensor_HasWindowTitleAttribute()
    {
        var sensor = new ActiveWindowSensor();
        var attrs = await sensor.GetAttributesAsync();

        // May be null if no window, but if present should have window_title
        if (attrs != null)
        {
            Assert.True(attrs.ContainsKey("window_title"));
        }
    }

    // === ISensor interface default method coverage ===

    [Fact]
    public async Task ISensor_GetRegistrationAsync_SetsCorrectType()
    {
        ISensor binarySensor = new BluetoothStateSensor();
        var reg = await binarySensor.GetRegistrationAsync();
        Assert.Equal("binary_sensor", reg.Type);

        ISensor regularSensor = new CpuUsageSensor();
        var reg2 = await regularSensor.GetRegistrationAsync();
        Assert.Equal("sensor", reg2.Type);
    }

    [Fact]
    public async Task ISensor_GetUpdateAsync_SetsCorrectType()
    {
        ISensor binarySensor = new BluetoothStateSensor();
        var update = await binarySensor.GetUpdateAsync();
        Assert.Equal("binary_sensor", update.Type);
    }

    // === SettingsService property interaction ===

    [Fact]
    public void IsAuthenticated_BecomesTrue_WhenBothFieldsSet()
    {
        var svc = new SettingsService(Path.Combine(Path.GetTempPath(), $"HAWindows.Cov.{Guid.NewGuid():N}.json"));
        Assert.False(svc.IsAuthenticated);

        svc.Data.ServerUrl = "http://ha.local";
        Assert.False(svc.IsAuthenticated);

        svc.Data.RefreshToken = "token";
        Assert.True(svc.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_BecomesTrue_WhenAllFieldsSet()
    {
        var svc = new SettingsService(Path.Combine(Path.GetTempPath(), $"HAWindows.Cov.{Guid.NewGuid():N}.json"));
        svc.Data.ServerUrl = "http://ha.local";
        svc.Data.RefreshToken = "token";
        Assert.False(svc.IsRegistered);

        svc.Data.WebhookId = "wh1";
        Assert.True(svc.IsRegistered);

        // Clearing any field breaks it
        svc.Data.RefreshToken = null;
        Assert.False(svc.IsRegistered);
    }

    // === Helpers ===

    private static ISensor[] CreateAllSensors() =>
    [
        new BatteryLevelSensor(), new BatteryStateSensor(),
        new NetworkTypeSensor(), new WifiSsidSensor(), new WifiSignalSensor(),
        new MemoryUsageSensor(), new MemoryAvailableSensor(),
        new CpuUsageSensor(),
        new StorageFreeSensor(), new StorageUsedPercentSensor(),
        new DisplayCountSensor(), new PrimaryDisplayResolutionSensor(), new DisplayBrightnessSensor(), new NightLightSensor(), new DisplayHdrSensor(), new DynamicLightingSensor(),
        new BluetoothStateSensor(), new ConnectedBluetoothDevicesSensor(),
        new AudioOutputSensor(), new AudioInputSensor(), new AudioVolumeSensor(), new AudioMutedSensor(), new MediaSessionSensor(),
        new ActiveWindowSensor(), new ScreenStateSensor(), new UserActiveSensor(), new HumanPresenceDeviceSensor(), new AmbientLightSensor(), new FocusAssistSensor(),
        new PowerSourceSensor(), new PowerPlanSensor(), new EnergySaverSensor(), new PendingRebootSensor(), new UptimeSensor(),
        new ProcessCountSensor(), new CurrentUserSensor(), new AppVersionSensor(),
        new MicrophoneInUseSensor(), new CameraInUseSensor(),
        new SystemThemeSensor(),
    ];

    private static List<string> GetWebhookUrls(AppSettings settings)
    {
        var svc = new SettingsService(Path.Combine(Path.GetTempPath(), $"HAWindows.Cov.{Guid.NewGuid():N}.json"));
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
