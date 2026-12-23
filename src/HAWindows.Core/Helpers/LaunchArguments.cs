namespace HAWindows.Helpers;

/// <summary>
/// Command-line launch argument parsing and single-instance identity constants.
/// </summary>
public static class LaunchArguments
{
    public const string SingleInstanceKey = "shmuelie.HAWindows.MainInstance";
    public const string MinimizedFlag = "--minimized";

    public static bool HasMinimizedFlag(IEnumerable<string>? args)
    {
        if (args is null)
            return false;

        foreach (var arg in args)
        {
            if (string.Equals(arg?.Trim(), MinimizedFlag, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
