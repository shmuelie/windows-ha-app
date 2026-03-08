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
            .Where(s => s.SensorType == "binary_sensor");

        foreach (var sensor in sensors)
        {
            Assert.Null(sensor.UnitOfMeasurement);
        }
    }

    [Fact]
    public void PercentageSensors_HavePercentUnit()
    {
        var sensors = CreateAllSensors()
            .Where(s => s.UniqueId.Contains("usage") ||
                        s.UniqueId.Contains("used_percent") ||
                        s.UniqueId == "wifi_signal" ||
                        s.UniqueId == "audio_volume");

        foreach (var sensor in sensors)
        {
            Assert.Equal("%", sensor.UnitOfMeasurement);
        }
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
    public async Task AudioVolumeSensor_ReturnsIntIncludingNegative()
    {
        var sensor = new AudioVolumeSensor();
        var state = await sensor.GetStateAsync();

        // Returns int (0-100) or "unknown", or -1 on COM failure
        Assert.True(state is int or string,
            $"Expected int or 'unknown' string, got {state.GetType().Name}: {state}");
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
