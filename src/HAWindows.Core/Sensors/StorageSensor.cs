namespace HAWindows.Sensors;

public readonly record struct DriveStorageInfo(string Name, double TotalGb, double FreeGb, string Label);

public sealed record StorageSpaceSnapshot(
    long? AvailableFreeBytes,
    long? TotalBytes,
    IReadOnlyList<DriveStorageInfo>? Drives = null);

/// <summary>
/// Platform-replaceable storage space probe (DriveInfo on desktop; StorageFolder.Properties on UWP AppContainer).
/// </summary>
public interface IStorageSpaceProbe
{
    Task<StorageSpaceSnapshot?> GetPrimaryStorageAsync();
    Task<IReadOnlyList<DriveStorageInfo>?> GetFixedDrivesAsync();
}

public sealed class DriveInfoStorageSpaceProbe : IStorageSpaceProbe
{
    public static DriveInfoStorageSpaceProbe Default { get; } = new();

    public Task<StorageSpaceSnapshot?> GetPrimaryStorageAsync()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            return Task.FromResult<StorageSpaceSnapshot?>(
                new StorageSpaceSnapshot(drive.AvailableFreeSpace, drive.TotalSize));
        }
        catch
        {
            return Task.FromResult<StorageSpaceSnapshot?>(null);
        }
    }

    public Task<IReadOnlyList<DriveStorageInfo>?> GetFixedDrivesAsync()
    {
        try
        {
            var drives = DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
                .Select(d => new DriveStorageInfo(
                    d.Name,
                    Math.Round(d.TotalSize / 1073741824.0, 1),
                    Math.Round(d.AvailableFreeSpace / 1073741824.0, 1),
                    d.VolumeLabel))
                .ToList();
            return Task.FromResult<IReadOnlyList<DriveStorageInfo>?>(drives);
        }
        catch
        {
            return Task.FromResult<IReadOnlyList<DriveStorageInfo>?>(null);
        }
    }
}

public sealed class StorageFreeSensor : ISensor
{
    private readonly IStorageSpaceProbe _probe;

    public StorageFreeSensor(IStorageSpaceProbe? probe = null)
    {
        _probe = probe ?? DriveInfoStorageSpaceProbe.Default;
    }

    public string UniqueId => "storage_free";
    public string Name => "Storage Free";
    public string SensorType => "sensor";
    public string? Icon => "mdi:harddisk";
    public string? DeviceClass => "data_size";
    public string? UnitOfMeasurement => "GB";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var snapshot = await _probe.GetPrimaryStorageAsync();
            if (snapshot?.AvailableFreeBytes is not long freeBytes)
                return null;

            return Math.Round(freeBytes / 1073741824.0, 1);
        }
        catch
        {
            return null;
        }
    }

    public async Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var fixedDrives = await _probe.GetFixedDrivesAsync();
            if (fixedDrives == null)
                return null;

            var drives = fixedDrives
                .Select(d => new Dictionary<string, object>
                {
                    ["name"] = d.Name,
                    ["total_gb"] = d.TotalGb,
                    ["free_gb"] = d.FreeGb,
                    ["label"] = d.Label
                })
                .ToList();

            return new Dictionary<string, object>
            {
                ["drives"] = drives
            };
        }
        catch
        {
            return null;
        }
    }
}

public sealed class StorageUsedPercentSensor : ISensor
{
    private readonly IStorageSpaceProbe _probe;

    public StorageUsedPercentSensor(IStorageSpaceProbe? probe = null)
    {
        _probe = probe ?? DriveInfoStorageSpaceProbe.Default;
    }

    public string UniqueId => "storage_used_percent";
    public string Name => "Storage Used";
    public string SensorType => "sensor";
    public string? Icon => "mdi:harddisk";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var snapshot = await _probe.GetPrimaryStorageAsync();
            if (snapshot?.TotalBytes is not long totalBytes || totalBytes <= 0 ||
                snapshot.AvailableFreeBytes is not long freeBytes)
                return null;

            var usedPercent = (int)((totalBytes - freeBytes) * 100.0 / totalBytes);
            return Math.Clamp(usedPercent, 0, 100);
        }
        catch
        {
            return null;
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}
