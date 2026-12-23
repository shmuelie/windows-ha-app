namespace HAWindows.Sensors;

public sealed class StorageFreeSensor : ISensor
{
    public string UniqueId => "storage_free";
    public string Name => "Storage Free";
    public string SensorType => "sensor";
    public string? Icon => "mdi:harddisk";
    public string? DeviceClass => "data_size";
    public string? UnitOfMeasurement => "GB";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            return Task.FromResult<object?>(Math.Round(drive.AvailableFreeSpace / 1073741824.0, 1));
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
                .Select(d => new Dictionary<string, object>
                {
                    ["name"] = d.Name,
                    ["total_gb"] = Math.Round(d.TotalSize / 1073741824.0, 1),
                    ["free_gb"] = Math.Round(d.AvailableFreeSpace / 1073741824.0, 1),
                    ["label"] = d.VolumeLabel
                })
                .ToList();

            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["drives"] = drives
            });
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }
}

public sealed class StorageUsedPercentSensor : ISensor
{
    public string UniqueId => "storage_used_percent";
    public string Name => "Storage Used";
    public string SensorType => "sensor";
    public string? Icon => "mdi:harddisk";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            if (drive.TotalSize <= 0)
                return Task.FromResult<object?>(null);

            var usedPercent = (int)((drive.TotalSize - drive.AvailableFreeSpace) * 100.0 / drive.TotalSize);
            return Task.FromResult<object?>(Math.Clamp(usedPercent, 0, 100));
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}
