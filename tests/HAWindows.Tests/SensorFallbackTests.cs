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
    public async Task AllSensors_GetRegistrationAsync_ProducesNonNullState()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var reg = await sensor.GetRegistrationAsync();
            Assert.NotNull(reg.State);
            Assert.Equal(sensor.UniqueId, reg.UniqueId);
            Assert.Equal(sensor.Name, reg.Name);
            Assert.Equal(sensor.SensorType, reg.Type);
        }
    }

    [Fact]
    public async Task AllSensors_GetUpdateAsync_ProducesNonNullState()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var update = await sensor.GetUpdateAsync();
            Assert.NotNull(update.State);
            Assert.Equal(sensor.UniqueId, update.UniqueId);
            Assert.Equal(sensor.SensorType, update.Type);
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
    public void PercentageSensors_HavePercentUnit()
    {
        var sensors = CreateAllSensors()
            .Where(s => s.UnitOfMeasurement == "%")
            .ToList();

        // battery_level, memory_usage, storage_used_percent, cpu_usage, wifi_signal, audio_volume
        Assert.True(sensors.Count >= 5, $"Expected at least 5 sensors with %% unit, got {sensors.Count}");
    }

    // --- Individual sensor state type verification ---

    [Fact]
    public async Task BatteryLevelSensor_ReturnsIntOrUnknown()
    {
        var sensor = new BatteryLevelSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or string,
            $"Expected int or 'unknown' string, got {state.GetType().Name}: {state}");
    }

    [Fact]
    public async Task StorageFreeSensor_ReturnsDoubleOrUnknown()
    {
        var sensor = new StorageFreeSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is double or string,
            $"Expected double or 'unknown' string, got {state.GetType().Name}: {state}");
    }

    [Fact]
    public async Task MemoryUsageSensor_ReturnsIntOrUnknown()
    {
        var sensor = new MemoryUsageSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or string,
            $"Expected int or 'unknown' string, got {state.GetType().Name}: {state}");
    }

    [Fact]
    public async Task BluetoothSensor_ReturnsBool()
    {
        var sensor = new BluetoothStateSensor();
        var state = await sensor.GetStateAsync();

        Assert.IsType<bool>(state);
    }

    [Fact]
    public async Task AudioVolumeSensor_ReturnsIntOrUnknown()
    {
        var sensor = new AudioVolumeSensor();
        var state = await sensor.GetStateAsync();

        Assert.True(state is int or string,
            $"Expected int or 'unknown' string, got {state.GetType().Name}: {state}");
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
    public async Task AllSensors_GetRegistrationAsync_PropagatesAllProperties()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var reg = await sensor.GetRegistrationAsync();

            Assert.Equal(sensor.Icon, reg.Icon);
            Assert.Equal(sensor.DeviceClass, reg.DeviceClass);
            Assert.Equal(sensor.UnitOfMeasurement, reg.UnitOfMeasurement);
            Assert.Equal(sensor.StateClass, reg.StateClass);
            Assert.Equal(sensor.EntityCategory, reg.EntityCategory);
        }
    }

    [Fact]
    public async Task AllSensors_GetUpdateAsync_PropagatesIcon()
    {
        var sensors = CreateAllSensors();

        foreach (ISensor sensor in sensors)
        {
            var update = await sensor.GetUpdateAsync();
            Assert.Equal(sensor.Icon, update.Icon);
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
    ];
}
