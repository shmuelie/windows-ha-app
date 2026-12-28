namespace HAWindows.Services;

/// <summary>
/// Full-trust desktop storage layout rooted at %LocalAppData%\HAWindows.
/// </summary>
public sealed class DesktopAppStoragePaths : AppStoragePaths
{
    public static DesktopAppStoragePaths Default { get; } = new();

    public DesktopAppStoragePaths()
        : base(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HAWindows"))
    {
    }
}
