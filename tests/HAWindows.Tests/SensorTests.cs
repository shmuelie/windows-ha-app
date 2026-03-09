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

        var value = state.ToString();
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

        var value = state.ToString();
        Assert.Contains(value, new[] { "charging", "discharging", "full", "not_present", "unknown" });
    }

    [Fact]
    public async Task CpuUsageSensor_ReturnsBoundedValue()
    {
        var sensor = new CpuUsageSensor();
        var state = await sensor.GetStateAsync();

        // PerformanceCounter may return "unknown" if unavailable
        Assert.True(state is int or string,
            $"Expected int or 'unknown' string, got {state.GetType().Name}: {state}");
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
}
