using Windows.Devices.Power;
using Windows.System.Power;

namespace HAWindows.Sensors;

public sealed class BatteryLevelSensor : ISensor
{
    public string UniqueId => "battery_level";
    public string Name => "Battery Level";
    public string SensorType => "sensor";
    public string? Icon => "mdi:battery";
    public string? DeviceClass => "battery";
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice()
    {
        try
        {
            return Battery.AggregateBattery.GetReport().Status != BatteryStatus.NotPresent;
        }
        catch
        {
            return false;
        }
    }

    public Task<object?> GetStateAsync()
    {
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            if (report.RemainingCapacityInMilliwattHours.HasValue &&
                report.FullChargeCapacityInMilliwattHours.HasValue &&
                report.FullChargeCapacityInMilliwattHours.Value > 0)
            {
                var level = (int)(report.RemainingCapacityInMilliwattHours.Value * 100.0 /
                                  report.FullChargeCapacityInMilliwattHours.Value);
                return Task.FromResult<object?>(Math.Clamp(level, 0, 100));
            }
        }
        catch { }
        return Task.FromResult<object?>(null);
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class BatteryStateSensor : ISensor
{
    public string UniqueId => "battery_state";
    public string Name => "Battery State";
    public string SensorType => "sensor";
    public string? Icon => "mdi:battery-charging";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice()
    {
        try
        {
            return Battery.AggregateBattery.GetReport().Status != BatteryStatus.NotPresent;
        }
        catch
        {
            return false;
        }
    }

    public Task<object?> GetStateAsync()
    {
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            var state = report.Status switch
            {
                BatteryStatus.Charging => "charging",
                BatteryStatus.Discharging => "discharging",
                BatteryStatus.Idle => "full",
                BatteryStatus.NotPresent => "not_present",
                _ => "unknown"
            };
            return Task.FromResult<object?>(state);
        }
        catch
        {
            return Task.FromResult<object?>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var report = Battery.AggregateBattery.GetReport();
            var attrs = new Dictionary<string, object>();

            if (report.ChargeRateInMilliwatts.HasValue)
                attrs["charge_rate_mw"] = report.ChargeRateInMilliwatts.Value;
            if (report.DesignCapacityInMilliwattHours.HasValue)
                attrs["design_capacity_mwh"] = report.DesignCapacityInMilliwattHours.Value;
            if (report.FullChargeCapacityInMilliwattHours.HasValue)
                attrs["full_charge_capacity_mwh"] = report.FullChargeCapacityInMilliwattHours.Value;

            var powerStatus = PowerManager.EnergySaverStatus;
            attrs["power_save_mode"] = powerStatus == EnergySaverStatus.On;

            return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }
}
