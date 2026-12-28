namespace HAWindows.Services;

public enum PermissionAccessState
{
    Allowed,
    Denied,
    Unknown,
}

public sealed record SensorPermissionInfo(
    string Key,
    string Name,
    string Description,
    PermissionAccessState State,
    string SettingsUri)
{
    public string StatusLabel => State switch
    {
        PermissionAccessState.Allowed => "Allowed",
        PermissionAccessState.Denied => "Denied",
        _ => "Check Windows Settings",
    };

    public bool IsDenied => State == PermissionAccessState.Denied;
}

/// <summary>
/// Inspects OS privacy permission states for sensor capabilities.
/// </summary>
public interface IPermissionStatusProvider
{
    IReadOnlyList<SensorPermissionInfo> GetSensorPermissions();
}

public sealed class EmptyPermissionStatusProvider : IPermissionStatusProvider
{
    public static EmptyPermissionStatusProvider Default { get; } = new();

    public IReadOnlyList<SensorPermissionInfo> GetSensorPermissions() => [];
}
