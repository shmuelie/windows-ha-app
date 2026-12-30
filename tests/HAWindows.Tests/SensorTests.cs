using HAWindows.Sensors;
using Xunit;

namespace HAWindows.Tests;

public class SensorTests
{
    [Fact]
    public async Task StorageFreeSensor_ReturnsNumericValue()
    {
        var sensor = new StorageFreeSensor();
        var state = await sensor.GetStateAsync();

        // Returns double on success or "unknown" string on failure
        Assert.True(state is double, $"Expected double, got {state.GetType().Name}: {state}");
        Assert.True((double)state > 0, "Storage free should be > 0 GB");
    }

    [Fact]
    public async Task StorageUsedPercentSensor_ReturnsBoundedPercentage()
    {
        var sensor = new StorageUsedPercentSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int, $"Expected int, got {state.GetType().Name}: {state}");
        Assert.InRange((int)state, 0, 100);
    }

    [Fact]
    public async Task StorageFreeSensor_HasDriveAttributes()
    {
        var sensor = new StorageFreeSensor();
        var attrs = await sensor.GetAttributesAsync();

        Assert.NotNull(attrs);
        Assert.True(attrs.ContainsKey("drives"));
    }

    [Fact]
    public async Task MemoryUsageSensor_ReturnsBoundedPercentage()
    {
        var sensor = new MemoryUsageSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int, $"Expected int, got {state.GetType().Name}: {state}");
        Assert.InRange((int)state, 0, 100);
    }

    [Fact]
    public async Task MemoryAvailableSensor_ReturnsPositiveGb()
    {
        var sensor = new MemoryAvailableSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is double, $"Expected double, got {state.GetType().Name}: {state}");
        Assert.True((double)state > 0, "Available memory should be > 0 GB");
    }

    [Fact]
    public async Task MemoryUsageSensor_HasDetailedAttributes()
    {
        var sensor = new MemoryUsageSensor();
        var attrs = await sensor.GetAttributesAsync();

        Assert.NotNull(attrs);
        Assert.True(attrs.ContainsKey("total_gb"));
        Assert.True(attrs.ContainsKey("available_gb"));
        Assert.True(attrs.ContainsKey("used_gb"));
    }

    [Fact]
    public async Task NetworkTypeSensor_ReturnsKnownType()
    {
        var sensor = new NetworkTypeSensor();
        var state = await sensor.GetStateAsync();

        var value = state?.ToString();
        Assert.Contains(value, new[] { "wifi", "ethernet", "cellular", "disconnected" });
    }

    [Fact]
    public void AllSensors_HaveUniqueIds()
    {
        var sensors = new ISensor[]
        {
            new BatteryLevelSensor(),
            new BatteryStateSensor(),
            new NetworkTypeSensor(),
            new WifiSsidSensor(),
            new WifiSignalSensor(),
            new MemoryUsageSensor(),
            new MemoryAvailableSensor(),
            new CpuUsageSensor(),
            new StorageFreeSensor(),
            new StorageUsedPercentSensor(),
            new DisplayCountSensor(),
            new PrimaryDisplayResolutionSensor(),
            new BluetoothStateSensor(),
            new AudioOutputSensor(),
            new AudioVolumeSensor(),
            new ActiveWindowSensor(),
            new ScreenStateSensor(),
            new PowerSourceSensor(),
            new UptimeSensor(),
            new ProcessCountSensor(),
            new CurrentUserSensor(),
            new MicrophoneInUseSensor(),
            new CameraInUseSensor(),
            new SystemThemeSensor(),
        };

        var ids = sensors.Select(s => s.UniqueId).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void AllSensors_HaveValidType()
    {
        var sensors = new ISensor[]
        {
            new BatteryLevelSensor(),
            new BatteryStateSensor(),
            new NetworkTypeSensor(),
            new WifiSsidSensor(),
            new WifiSignalSensor(),
            new MemoryUsageSensor(),
            new MemoryAvailableSensor(),
            new CpuUsageSensor(),
            new StorageFreeSensor(),
            new StorageUsedPercentSensor(),
            new DisplayCountSensor(),
            new PrimaryDisplayResolutionSensor(),
            new BluetoothStateSensor(),
            new AudioOutputSensor(),
            new AudioVolumeSensor(),
            new ActiveWindowSensor(),
            new ScreenStateSensor(),
            new PowerSourceSensor(),
            new UptimeSensor(),
            new ProcessCountSensor(),
            new CurrentUserSensor(),
            new MicrophoneInUseSensor(),
            new CameraInUseSensor(),
            new SystemThemeSensor(),
        };

        foreach (var sensor in sensors)
        {
            Assert.Contains(sensor.SensorType, new[] { "sensor", "binary_sensor" });
            Assert.False(string.IsNullOrEmpty(sensor.UniqueId));
            Assert.False(string.IsNullOrEmpty(sensor.Name));
        }
    }

    [Fact]
    public async Task ISensor_GetRegistrationAsync_ProducesValidPayload()
    {
        ISensor sensor = new StorageFreeSensor();
        var reg = await sensor.GetRegistrationAsync();

        Assert.Equal("storage_free", reg.UniqueId);
        Assert.Equal("Storage Free", reg.Name);
        Assert.Equal("sensor", reg.Type);
        Assert.NotNull(reg.State);
        Assert.Equal("mdi:harddisk", reg.Icon);
        Assert.Equal("data_size", reg.DeviceClass);
        Assert.Equal("GB", reg.UnitOfMeasurement);
    }

    [Fact]
    public async Task ISensor_GetUpdateAsync_ProducesValidPayload()
    {
        ISensor sensor = new MemoryUsageSensor();
        var update = await sensor.GetUpdateAsync();

        Assert.Equal("memory_usage", update.UniqueId);
        Assert.Equal("sensor", update.Type);
        Assert.IsType<int>(update.State);
        Assert.Equal("mdi:memory", update.Icon);
    }

    [Fact]
    public async Task BatteryStateSensor_ReturnsKnownState()
    {
        var sensor = new BatteryStateSensor();
        var state = await sensor.GetStateAsync();

        var value = state?.ToString();
        Assert.Contains(value, new[] { "charging", "discharging", "full", "not_present", "unknown" });
    }

    [Fact]
    public async Task CpuUsageSensor_ReturnsBoundedValue()
    {
        using var sensor = new CpuUsageSensor();
        var state = await sensor.GetStateAsync();

        // PerformanceCounter may return null if unavailable
        Assert.True(state is int or null,
            $"Expected int or null, got {state?.GetType().Name}: {state}");
        if (state is int value)
        {
            Assert.InRange(value, 0, 100);
        }
    }

    [Fact]
    public async Task CpuUsageSensor_HasProcessorAttributes()
    {
        var sensor = new CpuUsageSensor();
        var attrs = await sensor.GetAttributesAsync();

        Assert.NotNull(attrs);
        Assert.True(attrs.ContainsKey("processor_count"));
        Assert.Equal(Environment.ProcessorCount, attrs["processor_count"]);
    }

    [Fact]
    public async Task DesktopSensors_ReturnValidStatesAndCategories()
    {
        var userActive = new UserActiveSensor(() => 300);
        Assert.IsType<bool>(await userActive.GetStateAsync());
        Assert.Equal(SensorCategories.PrivacyAndActivity, ((ISensor)userActive).Category);
        var userAttrs = await userActive.GetAttributesAsync();
        Assert.NotNull(userAttrs);
        Assert.Equal(300, userAttrs["idle_threshold_seconds"]);

        var focusAssist = new FocusAssistSensor();
        Assert.IsType<string>(await focusAssist.GetStateAsync());
        Assert.Equal("off", FocusAssistSensor.MapNotificationState(5));
        Assert.Equal("quiet_hours", FocusAssistSensor.MapNotificationState(6));
        Assert.Equal("fullscreen", FocusAssistSensor.MapNotificationState(3));
        Assert.Equal(SensorCategories.PrivacyAndActivity, ((ISensor)focusAssist).Category);

        var appVersion = new AppVersionSensor();
        var version = await appVersion.GetStateAsync();
        Assert.IsType<string>(version);
        Assert.False(string.IsNullOrWhiteSpace((string)version));
        Assert.Equal(SensorCategories.System, ((ISensor)appVersion).Category);

        var audioMuted = new AudioMutedSensor();
        Assert.IsType<bool>(await audioMuted.GetStateAsync());
        Assert.Equal(SensorCategories.DisplayAndAudio, ((ISensor)audioMuted).Category);

        var audioInput = new AudioInputSensor();
        Assert.IsType<string>(await audioInput.GetStateAsync());
        Assert.Equal(SensorCategories.DisplayAndAudio, ((ISensor)audioInput).Category);

        var btConnected = new ConnectedBluetoothDevicesSensor();
        Assert.IsType<int>(await btConnected.GetStateAsync());
        Assert.Equal(SensorCategories.Network, ((ISensor)btConnected).Category);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task PendingRebootSensor_EvaluatesRegistryIndicators(bool wu, bool cbs, bool expected)
    {
        var sensor = new PendingRebootSensor(() => new PendingRebootIndicators(wu, cbs));

        Assert.Equal(expected, await sensor.GetStateAsync());
        Assert.Equal(SensorCategories.System, ((ISensor)sensor).Category);

        var attrs = await sensor.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal(wu, attrs!["windows_update"]);
        Assert.Equal(cbs, attrs["component_based_servicing"]);
    }

    [Fact]
    public async Task PendingRebootSensor_LiveProbe_ReturnsBool()
    {
        var sensor = new PendingRebootSensor();
        Assert.IsType<bool>(await sensor.GetStateAsync());
    }

    [Fact]
    public async Task PowerPlanSensor_ResolvesFriendlyNameKnownGuidsAndFallback()
    {
        var customGuid = new Guid("11111111-2222-3333-4444-555555555555");
        var named = new PowerPlanSensor(() => new PowerPlanInfo(customGuid, "Custom Studio Plan"));
        Assert.Equal("Custom Studio Plan", await named.GetStateAsync());
        var attrs = await named.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal(customGuid.ToString("D"), attrs!["scheme_guid"]);
        Assert.Equal(SensorCategories.BatteryAndPower, ((ISensor)named).Category);

        var balancedGuid = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        Assert.Equal("Balanced", PowerPlanSensor.ResolveDisplayName(new PowerPlanInfo(balancedGuid, null)));
        Assert.Equal("High performance", PowerPlanSensor.ResolveDisplayName(new PowerPlanInfo(new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"), "")));
        Assert.Equal(customGuid.ToString("D"), PowerPlanSensor.ResolveDisplayName(new PowerPlanInfo(customGuid, null)));
        Assert.Equal("unknown", PowerPlanSensor.ResolveDisplayName(null));

        var live = new PowerPlanSensor();
        var liveState = await live.GetStateAsync();
        Assert.IsType<string>(liveState);
        Assert.False(string.IsNullOrWhiteSpace((string)liveState!));
    }

    [Theory]
    [InlineData(Windows.System.Power.EnergySaverStatus.On, true, "on")]
    [InlineData(Windows.System.Power.EnergySaverStatus.Off, false, "off")]
    [InlineData(Windows.System.Power.EnergySaverStatus.Disabled, false, "disabled")]
    public async Task EnergySaverSensor_MapsEnergySaverStatus(
        Windows.System.Power.EnergySaverStatus status,
        bool expectedState,
        string expectedLabel)
    {
        var sensor = new EnergySaverSensor(() => status);
        Assert.Equal(expectedState, await sensor.GetStateAsync());
        Assert.Equal(SensorCategories.BatteryAndPower, ((ISensor)sensor).Category);

        var attrs = await sensor.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal(expectedLabel, attrs!["status"]);
    }

    [Fact]
    public async Task MediaSessionSensor_MapsPlaybackAndAttributes()
    {
        var playing = new MediaSessionSensor(() => Task.FromResult<MediaSessionSnapshot?>(new MediaSessionSnapshot(
            PlaybackStatus: "playing",
            Title: "Song Title",
            Artist: "Artist Name",
            Album: "Album Name",
            SourceAppId: "Spotify.exe",
            PlaybackType: "music",
            SessionsCount: 2)));

        Assert.Equal("playing", await playing.GetStateAsync());
        Assert.Equal(SensorCategories.DisplayAndAudio, ((ISensor)playing).Category);
        var attrs = await playing.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal("Song Title", attrs!["title"]);
        Assert.Equal("Artist Name", attrs["artist"]);
        Assert.Equal("Album Name", attrs["album"]);
        Assert.Equal("Spotify.exe", attrs["source_app_id"]);
        Assert.Equal("music", attrs["playback_type"]);
        Assert.Equal(2, attrs["sessions_count"]);

        var idle = new MediaSessionSensor(() => Task.FromResult<MediaSessionSnapshot?>(null));
        Assert.Equal("idle", await idle.GetStateAsync());
        var idleAttrs = await idle.GetAttributesAsync();
        Assert.NotNull(idleAttrs);
        Assert.Equal(0, idleAttrs!["sessions_count"]);

        Assert.Equal("playing", MediaSessionSensor.MapPlaybackStatus(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing));
        Assert.Equal("paused", MediaSessionSensor.MapPlaybackStatus(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused));
        Assert.Equal("stopped", MediaSessionSensor.MapPlaybackStatus(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped));
        Assert.Equal("idle", MediaSessionSensor.MapPlaybackStatus(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed));
        Assert.Equal("video", MediaSessionSensor.MapPlaybackType(Windows.Media.MediaPlaybackType.Video));
        Assert.Null(MediaSessionSensor.MapPlaybackType(Windows.Media.MediaPlaybackType.Unknown));
        Assert.Equal("none", MediaSessionSensor.MapRepeatMode(Windows.Media.MediaPlaybackAutoRepeatMode.None));
        Assert.Equal("track", MediaSessionSensor.MapRepeatMode(Windows.Media.MediaPlaybackAutoRepeatMode.Track));
        Assert.Equal("list", MediaSessionSensor.MapRepeatMode(Windows.Media.MediaPlaybackAutoRepeatMode.List));
        Assert.Null(MediaSessionSensor.MapRepeatMode(null));

        var enriched = new MediaSessionSensor(() => Task.FromResult<MediaSessionSnapshot?>(new MediaSessionSnapshot(
            PlaybackStatus: "playing",
            Title: "Track 1",
            SourceAppId: "Spotify.exe",
            SessionsCount: 2,
            IsShuffleActive: true,
            RepeatMode: "list",
            PlaybackRate: 1.25,
            PositionSeconds: 42.34,
            DurationSeconds: 210.89,
            AvailableSessions: ["Spotify.exe", "MSEdge"],
            SupportedControls: new Dictionary<string, bool> { ["play"] = true, ["seek"] = true })));
        Assert.Equal("playing", await enriched.GetStateAsync());
        var enrichedAttrs = await enriched.GetAttributesAsync();
        Assert.NotNull(enrichedAttrs);
        Assert.Equal(true, enrichedAttrs!["shuffle"]);
        Assert.Equal("list", enrichedAttrs["repeat_mode"]);
        Assert.Equal(1.25, enrichedAttrs["playback_rate"]);
        Assert.Equal(42.3, enrichedAttrs["position_seconds"]);
        Assert.Equal(210.9, enrichedAttrs["duration_seconds"]);
        var sessions = Assert.IsType<List<string>>(enrichedAttrs["available_sessions"]);
        Assert.Equal(["Spotify.exe", "MSEdge"], sessions);
        var controls = Assert.IsType<Dictionary<string, bool>>(enrichedAttrs["supported_controls"]);
        Assert.True(controls["seek"]);

        // Ensure enriched attributes serialize under Native AOT AppJsonContext
        var serialized = System.Text.Json.JsonSerializer.Serialize(enrichedAttrs, AppJsonContext.Default.DictionaryStringObject);
        Assert.Contains("available_sessions", serialized);
        Assert.Contains("supported_controls", serialized);

        var live = new MediaSessionSensor();
        var liveState = await live.GetStateAsync();
        Assert.IsType<string>(liveState);
    }

    [Fact]
    public async Task HumanPresenceAndAmbientLightSensors_HandleReadingsAndMissingHardware()
    {
        var present = new HumanPresenceDeviceSensor(
            () => true,
            () => new HumanPresenceSnapshot(true, "present", "engaged", 650, "not_present"));

        Assert.True(present.IsAvailableOnDevice());
        Assert.Equal(true, await present.GetStateAsync());
        Assert.Equal(SensorCategories.PrivacyAndActivity, ((ISensor)present).Category);
        var attrs = await present.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal("present", attrs!["presence"]);
        Assert.Equal("engaged", attrs["engagement"]);
        Assert.Equal((uint)650, attrs["distance_mm"]);

        var absentHardware = new HumanPresenceDeviceSensor(() => false, () => null);
        Assert.False(absentHardware.IsAvailableOnDevice());
        Assert.Null(await absentHardware.GetStateAsync());
        Assert.Null(await absentHardware.GetAttributesAsync());

        Assert.Equal("present", HumanPresenceDeviceSensor.MapPresence(Windows.Devices.Sensors.HumanPresence.Present));
        Assert.Equal("not_present", HumanPresenceDeviceSensor.MapPresence(Windows.Devices.Sensors.HumanPresence.NotPresent));
        Assert.Equal("engaged", HumanPresenceDeviceSensor.MapEngagement(Windows.Devices.Sensors.HumanEngagement.Engaged));
        Assert.Equal("unengaged", HumanPresenceDeviceSensor.MapEngagement(Windows.Devices.Sensors.HumanEngagement.Unengaged));

        var lux = new AmbientLightSensor(() => true, () => 245.67f);
        Assert.True(lux.IsAvailableOnDevice());
        Assert.Equal(245.7, await lux.GetStateAsync());
        Assert.Equal("illuminance", lux.DeviceClass);
        Assert.Equal("lx", lux.UnitOfMeasurement);
        Assert.Equal(SensorCategories.DisplayAndAudio, ((ISensor)lux).Category);

        var noLux = new AmbientLightSensor(() => false, () => null);
        Assert.False(noLux.IsAvailableOnDevice());
        Assert.Null(await noLux.GetStateAsync());

        var nanLux = new AmbientLightSensor(() => true, () => float.NaN);
        Assert.Null(await nanLux.GetStateAsync());

        var perms = HAWindows.Services.PermissionStatusService.GetSensorPermissions();
        Assert.Contains(perms, p => p.Key == "human_presence" && p.SettingsUri == "ms-settings:privacy-humanpresence");
    }

    [Fact]
    public async Task DisplayBrightnessNightLightAndHdrSensors_WorkAndParseCommands()
    {
        var brightness = new DisplayBrightnessSensor(() => 75);
        Assert.True(brightness.IsAvailableOnDevice());
        Assert.Equal(75, await brightness.GetStateAsync());
        Assert.Equal("%", brightness.UnitOfMeasurement);
        Assert.Equal(SensorCategories.DisplayAndAudio, ((ISensor)brightness).Category);

        var clamped = new DisplayBrightnessSensor(() => 150);
        Assert.Equal(100, await clamped.GetStateAsync());

        var unavailable = new DisplayBrightnessSensor(() => null);
        Assert.False(unavailable.IsAvailableOnDevice());
        Assert.Null(await unavailable.GetStateAsync());

        // Real Windows 11 CloudStore blob (OFF vs ON)
        byte[] nightLightOff =
        [
            0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06,
            0xE9, 0x97, 0x87, 0xB8, 0x06, 0x2A, 0x2B, 0x0E, 0x05,
            0x43, 0x42, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        byte[] nightLightOn =
        [
            0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06,
            0xE9, 0x97, 0x87, 0xB8, 0x06, 0x2A, 0x2B, 0x0E, 0x05,
            0x43, 0x42, 0x01, 0x00, 0x10, 0x00, 0x00, 0x00,
        ];
        Assert.Equal(false, await new NightLightSensor(() => nightLightOff).GetStateAsync());
        Assert.Equal(true, await new NightLightSensor(() => nightLightOn).GetStateAsync());
        Assert.Equal(false, await new NightLightSensor(() => null).GetStateAsync());

        var hdrOn = new DisplayHdrSensor(() => new DisplayHdrInfo(true, true, 1));
        Assert.Equal(true, await hdrOn.GetStateAsync());
        var hdrAttrs = await hdrOn.GetAttributesAsync();
        Assert.NotNull(hdrAttrs);
        Assert.Equal(true, hdrAttrs!["hdr_supported"]);
        Assert.Equal(1, hdrAttrs["hdr_enabled_count"]);

        using var doc = System.Text.Json.JsonDocument.Parse("""{"message":"command_brightness","data":{"command":"80"}}""");
        var parsed = HAWindows.Services.NotificationPayloadParser.Parse(doc.RootElement);
        Assert.True(parsed.IsRemoteCommand);
        Assert.Equal(80, parsed.BrightnessLevel);

        using var docClamp = System.Text.Json.JsonDocument.Parse("""{"message":"command_screen_brightness_level","data":{"brightness":140}}""");
        var parsedClamp = HAWindows.Services.NotificationPayloadParser.Parse(docClamp.RootElement);
        Assert.Equal(100, parsedClamp.BrightnessLevel);
    }
}
