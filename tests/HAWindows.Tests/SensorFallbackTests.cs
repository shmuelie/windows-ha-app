using HAWindows.Sensors;
using Xunit;

namespace HAWindows.Tests;

/// <summary>
/// Tests for sensor fallback behavior — verifying sensors return "unknown"
/// or safe defaults when hardware APIs fail or return unexpected data.
/// </summary>
public class SensorFallbackTests
{
    // --- ISensor contract compliance ---

    [Fact]
    public async Task AllSensors_GetStateAsync_NeverThrows()
    {
        var sensors = CreateAllSensors();

        foreach (var sensor in sensors)
        {
            var exception = await Record.ExceptionAsync(sensor.GetStateAsync);
            Assert.Null(exception);
        }
    }

    [Fact]
    public async Task AllSensors_GetAttributesAsync_NeverThrows()
    {
        var sensors = CreateAllSensors();

        foreach (var sensor in sensors)
        {
            var exception = await Record.ExceptionAsync(sensor.GetAttributesAsync);
            Assert.Null(exception);
        }
    }

    [Fact]
    public async Task AllSensors_GetRegistrationAsync_ProducesValidState()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var reg = await sensor.GetRegistrationAsync();
            // Numeric measurement sensors may legitimately return null when hardware/value is unavailable
            if (sensor.StateClass == null)
                Assert.NotNull(reg.State);
            else
                Assert.True(reg.State is null or int or double, $"Unexpected numeric sensor state for {sensor.UniqueId}: {reg.State}");
        }
    }

    [Fact]
    public async Task AllSensors_GetUpdateAsync_ProducesValidState()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var update = await sensor.GetUpdateAsync();
            if (sensor.StateClass == null)
                Assert.NotNull(update.State);
            else
                Assert.True(update.State is null or int or double, $"Unexpected numeric sensor state for {sensor.UniqueId}: {update.State}");
        }
    }

    // --- Sensor icon format validation ---

    [Fact]
    public void AllSensors_Icons_UseMdiPrefix()
    {
        var sensors = CreateAllSensors();

        foreach (var sensor in sensors)
        {
            if (sensor.Icon != null)
            {
                Assert.StartsWith("mdi:", sensor.Icon,
                    StringComparison.Ordinal);
            }
        }
    }

    // --- Sensor property consistency ---

    [Fact]
    public void AllSensors_UniqueIds_UseSnakeCase()
    {
        var sensors = CreateAllSensors();

        foreach (var sensor in sensors)
        {
            Assert.Matches("^[a-z][a-z0-9_]*$", sensor.UniqueId);
        }
    }

    [Fact]
    public void BinarySensors_NoUnitOfMeasurement()
    {
        var sensors = CreateAllSensors()
            .Where(s => s.SensorType == "binary_sensor")
            .ToList();

        Assert.NotEmpty(sensors);
        foreach (var sensor in sensors)
        {
            Assert.Null(sensor.UnitOfMeasurement);
        }
    }

    [Fact]
    public void PercentageSensors_SpecificSensorsHavePercentUnit()
    {
        var expectedPercentIds = new HashSet<string>
        {
            "battery_level", "memory_usage", "storage_used_percent",
            "cpu_usage", "wifi_signal", "audio_volume",
        };

        var sensors = CreateAllSensors();
        var actualPercentIds = sensors
            .Where(s => s.UnitOfMeasurement == "%")
            .Select(s => s.UniqueId)
            .ToHashSet();

        Assert.Equal(expectedPercentIds.Order(), actualPercentIds.Order());
    }

    // --- Individual sensor state type verification ---

    [Fact]
    public async Task BatteryLevelSensor_ReturnsIntOrNull()
    {
        var sensor = new BatteryLevelSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or null,
            $"Expected int or null, got {state?.GetType().Name}: {state}");
    }

    [Fact]
    public async Task StorageFreeSensor_ReturnsDoubleOrNull()
    {
        var sensor = new StorageFreeSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is double or null,
            $"Expected double or null, got {state?.GetType().Name}: {state}");
    }

    [Fact]
    public async Task MemoryUsageSensor_ReturnsIntOrNull()
    {
        var sensor = new MemoryUsageSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or null,
            $"Expected int or null, got {state?.GetType().Name}: {state}");
    }

    [Fact]
    public async Task BluetoothSensor_ReturnsBool()
    {
        var sensor = new BluetoothStateSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<bool>(state);
    }

    [Fact]
    public async Task AudioVolumeSensor_ReturnsIntOrNull()
    {
        var sensor = new AudioVolumeSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or null,
            $"Expected int or null, got {state?.GetType().Name}: {state}");
        if (state is int v)
            Assert.InRange(v, 0, 100);
    }

    [Fact]
    public async Task WifiSsidSensor_ReturnsStringState()
    {
        var sensor = new WifiSsidSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<string>(state);
    }

    [Fact]
    public async Task PrimaryDisplayResolutionSensor_ReturnsString()
    {
        var sensor = new PrimaryDisplayResolutionSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<string>(state);
        var value = (string)state;
        // Should be "WxH" format or "unknown"
        Assert.True(value == "unknown" || value.Contains('x'),
            $"Expected 'WxH' format or 'unknown', got '{value}'");
    }

    [Fact]
    public void AllSensors_EntityCategory_IsDiagnostic()
    {
        var sensors = CreateAllSensors();

        foreach (var sensor in sensors)
        {
            Assert.Equal("diagnostic", sensor.EntityCategory);
        }
    }

    [Fact]
    public async Task ISensor_GetRegistrationAsync_IncludesAttributes()
    {
        ISensor sensor = new MemoryUsageSensor();
        var reg = await sensor.GetRegistrationAsync();

        Assert.NotNull(reg.Attributes);
        Assert.True(reg.Attributes!.ContainsKey("total_gb"));
        Assert.True(reg.Attributes.ContainsKey("available_gb"));
    }

    [Fact]
    public async Task ISensor_GetUpdateAsync_IncludesAttributes()
    {
        ISensor sensor = new MemoryUsageSensor();
        var update = await sensor.GetUpdateAsync();

        Assert.NotNull(update.Attributes);
        Assert.True(update.Attributes!.ContainsKey("total_gb"));
    }

    [Fact]
    public async Task DisplayCountSensor_ReturnsPositiveInt()
    {
        var sensor = new DisplayCountSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int, $"Expected int, got {state.GetType().Name}: {state}");
        Assert.True((int)state >= 1, "Display count should be >= 1");
    }

    [Fact]
    public async Task AudioOutputSensor_ReturnsString()
    {
        var sensor = new AudioOutputSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<string>(state);
    }

    // --- New sensor state-type tests ---

    [Fact]
    public async Task ActiveWindowSensor_ReturnsStringState()
    {
        var sensor = new ActiveWindowSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<string>(state);
    }

    [Fact]
    public async Task ScreenStateSensor_ReturnsKnownState()
    {
        var sensor = new ScreenStateSensor();
        var state = await sensor.GetStateAsync();

        var value = state?.ToString();
        Assert.Contains(value, new[] { "locked", "on", "unknown" });
    }

    [Fact]
    public async Task PowerSourceSensor_ReturnsKnownState()
    {
        var sensor = new PowerSourceSensor();
        var state = await sensor.GetStateAsync();

        var value = state?.ToString();
        Assert.Contains(value, new[] { "ac", "battery", "unknown" });
    }

    [Fact]
    public async Task UptimeSensor_ReturnsPositiveDouble()
    {
        var sensor = new UptimeSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is double, $"Expected double, got {state.GetType().Name}: {state}");
        Assert.True((double)state >= 0, "Uptime should be >= 0 hours");
    }

    [Fact]
    public async Task ProcessCountSensor_ReturnsPositiveInt()
    {
        var sensor = new ProcessCountSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int, $"Expected int, got {state.GetType().Name}: {state}");
        Assert.True((int)state > 0, "Process count should be > 0");
    }

    [Fact]
    public async Task CurrentUserSensor_ReturnsNonEmptyString()
    {
        var sensor = new CurrentUserSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<string>(state);
        Assert.False(string.IsNullOrEmpty((string)state));
    }

    [Fact]
    public async Task CurrentUserSensor_HasDomainAndMachineAttributes()
    {
        var sensor = new CurrentUserSensor();
        var attrs = await sensor.GetAttributesAsync();

        Assert.NotNull(attrs);
        Assert.True(attrs!.ContainsKey("domain"));
        Assert.True(attrs.ContainsKey("machine_name"));
    }

    [Fact]
    public async Task UptimeSensor_HasLastBootAttribute()
    {
        var sensor = new UptimeSensor();
        var attrs = await sensor.GetAttributesAsync();

        if (attrs != null)
        {
            Assert.True(attrs.ContainsKey("last_boot"));
        }
    }

    [Fact]
    public async Task MicrophoneInUseSensor_ReturnsBool()
    {
        var sensor = new MicrophoneInUseSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<bool>(state);
    }

    [Fact]
    public async Task CameraInUseSensor_ReturnsBool()
    {
        var sensor = new CameraInUseSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<bool>(state);
    }

    [Fact]
    public async Task SystemThemeSensor_ReturnsKnownState()
    {
        var sensor = new SystemThemeSensor();
        var state = await sensor.GetStateAsync();

        var value = state?.ToString();
        Assert.Contains(value, new[] { "light", "dark", "unknown" });
    }

    [Fact]
    public async Task SystemThemeSensor_HasThemeAttributes()
    {
        var sensor = new SystemThemeSensor();
        var attrs = await sensor.GetAttributesAsync();

        if (attrs != null)
        {
            // Should have system_theme and app_theme
            Assert.True(attrs.ContainsKey("system_theme") || attrs.ContainsKey("app_theme"));
        }
    }

    private static ISensor[] CreateAllSensors() =>
    [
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
    ];
}
