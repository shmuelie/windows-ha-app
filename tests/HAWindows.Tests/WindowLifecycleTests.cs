using System.Xml.Linq;
using HAWindows.Helpers;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class WindowLifecycleTests : IDisposable
{
    private readonly string _tempDir;

    public WindowLifecycleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.WindowTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData(new[] { "--minimized" }, true)]
    [InlineData(new[] { "--MINIMIZED" }, true)]
    [InlineData(new[] { "foo", " --minimized ", "bar" }, true)]
    [InlineData(new[] { "--other" }, false)]
    [InlineData(new string[0], false)]
    public void HasMinimizedFlag_ParsesArguments(string[] args, bool expected)
    {
        Assert.Equal(expected, LaunchArguments.HasMinimizedFlag(args));
    }

    [Fact]
    public void HasMinimizedFlag_NullArgs_ReturnsFalse()
    {
        Assert.False(LaunchArguments.HasMinimizedFlag(null));
    }

    [Theory]
    [InlineData(false, false, "--restarted")]
    [InlineData(true, false, "--restarted --minimized")]
    [InlineData(false, true, "--restarted --kiosk")]
    [InlineData(true, true, "--restarted --kiosk")]
    public void BuildRestartArguments_ProducesExpectedCommandLine(bool hiddenToTray, bool kiosk, string expected)
    {
        var args = LaunchArguments.BuildRestartArguments(hiddenToTray, kiosk);
        Assert.Equal(expected, args);

        var tokens = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(LaunchArguments.HasRestartedFlag(tokens));
        Assert.Equal(hiddenToTray && !kiosk, LaunchArguments.HasMinimizedFlag(tokens));
    }

    [Theory]
    [InlineData("hawindows://dashboard", "hawindows://dashboard/")]
    [InlineData("hawindows://sensors", "hawindows://sensors/")]
    [InlineData("hawindows://settings", "hawindows://settings/")]
    [InlineData("--navigate sensors", "hawindows://sensors/")]
    [InlineData("--navigate=settings", "hawindows://settings/")]
    [InlineData("--minimized \"hawindows://navigate/lovelace/0\"", "hawindows://navigate/lovelace/0")]
    [InlineData("--navigate /lovelace/overview", "hawindows://navigate/lovelace/overview")]
    public void TryParseNavigationUri_ValidArguments_ReturnsExpectedUri(string rawArgs, string expectedAbsoluteUri)
    {
        Assert.True(LaunchArguments.TryParseNavigationUri(rawArgs, out var uri));
        Assert.NotNull(uri);
        Assert.Equal(expectedAbsoluteUri, uri!.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("--minimized")]
    [InlineData("https://example.com")]
    [InlineData("--navigate unknown")]
    public void TryParseNavigationUri_InvalidOrMissingArguments_ReturnsFalse(string? rawArgs)
    {
        Assert.False(LaunchArguments.TryParseNavigationUri(rawArgs, out var uri));
        Assert.Null(uri);
    }

    [Fact]
    public void ResolveRestoredBounds_ValidBoundsOnPrimary_RestoresExactBounds()
    {
        var monitors = new[] { new RectInt(0, 0, 1920, 1040) };

        var resolved = WindowBoundsHelper.ResolveRestoredBounds(100, 120, 1200, 800, monitors);

        Assert.Equal(new RectInt(100, 120, 1200, 800), resolved);
    }

    [Fact]
    public void ResolveRestoredBounds_SecondaryMonitor_RestoresOnSecondary()
    {
        var monitors = new[]
        {
            new RectInt(0, 0, 1920, 1040),
            new RectInt(1920, 0, 2560, 1400),
        };

        var resolved = WindowBoundsHelper.ResolveRestoredBounds(2100, 100, 1280, 900, monitors);

        Assert.Equal(new RectInt(2100, 100, 1280, 900), resolved);
    }

    [Fact]
    public void ResolveRestoredBounds_DisconnectedOffscreenMonitor_CentersOnPrimary()
    {
        var monitors = new[] { new RectInt(0, 0, 1920, 1040) };

        var resolved = WindowBoundsHelper.ResolveRestoredBounds(3840, 200, 1200, 800, monitors);

        Assert.Equal(new RectInt(360, 120, 1200, 800), resolved);
    }

    [Fact]
    public void ResolveRestoredBounds_OversizedOrPartiallyOffscreen_ClampsInsideWorkArea()
    {
        var monitors = new[] { new RectInt(0, 0, 1366, 728) };

        var resolved = WindowBoundsHelper.ResolveRestoredBounds(500, 200, 2000, 1200, monitors);

        Assert.Equal(new RectInt(0, 0, 1366, 728), resolved);
    }

    [Fact]
    public void ResolveRestoredBounds_TooSmall_EnforcesMinimumSize()
    {
        var monitors = new[] { new RectInt(0, 0, 1920, 1040) };

        var resolved = WindowBoundsHelper.ResolveRestoredBounds(50, 50, 100, 100, monitors);

        Assert.Equal(new RectInt(50, 50, WindowBoundsHelper.MinWidth, WindowBoundsHelper.MinHeight), resolved);
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData(100, 100, 0, 800)]
    [InlineData(100, 100, 1200, -10)]
    public void ResolveRestoredBounds_MissingOrInvalidSize_ReturnsNull(int? x, int? y, int? w, int? h)
    {
        var monitors = new[] { new RectInt(0, 0, 1920, 1040) };

        Assert.Null(WindowBoundsHelper.ResolveRestoredBounds(x, y, w, h, monitors));
    }

    [Fact]
    public void GetMonitorWorkAreas_EnumeratesWithoutThrowing()
    {
        var areas = WindowBoundsHelper.GetMonitorWorkAreas();

        Assert.NotNull(areas);
        Assert.All(areas, a =>
        {
            Assert.True(a.Width > 0);
            Assert.True(a.Height > 0);
        });
    }

    [Fact]
    public async Task SettingsService_RoundTripsWindowBounds()
    {
        var path = Path.Combine(_tempDir, "bounds.json");
        var service = new SettingsService(path);
        await service.LoadAsync();

        service.Data.WindowX = 240;
        service.Data.WindowY = 160;
        service.Data.WindowWidth = 1100;
        service.Data.WindowHeight = 760;
        await service.SaveAsync();

        var reloaded = new SettingsService(path);
        await reloaded.LoadAsync();

        Assert.Equal(240, reloaded.Data.WindowX);
        Assert.Equal(160, reloaded.Data.WindowY);
        Assert.Equal(1100, reloaded.Data.WindowWidth);
        Assert.Equal(760, reloaded.Data.WindowHeight);
    }

    [Fact]
    public void WindowXaml_ContainersWithKeyboardAccelerators_HideAutoTooltips()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HAWindows.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        var xamlDir = Path.Combine(dir!.FullName, "src", "HAWindows");
        var xamlFiles = Directory.GetFiles(xamlDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.NotEmpty(xamlFiles);

        int checkedContainers = 0;
        foreach (var file in xamlFiles)
        {
            var doc = XDocument.Load(file);
            var acceleratorNodes = doc.Descendants()
                .Where(e => e.Name.LocalName.EndsWith(".KeyboardAccelerators", StringComparison.Ordinal));

            foreach (var accNode in acceleratorNodes)
            {
                var owner = accNode.Parent;
                Assert.NotNull(owner);
                if (string.Equals(owner!.Name.LocalName, "Grid", StringComparison.Ordinal))
                {
                    checkedContainers++;
                    var placementMode = owner.Attribute("KeyboardAcceleratorPlacementMode")?.Value;
                    Assert.True(
                        string.Equals(placementMode, "Hidden", StringComparison.Ordinal),
                        $"{Path.GetFileName(file)} <Grid> with KeyboardAccelerators must set KeyboardAcceleratorPlacementMode=\"Hidden\" to prevent stray tooltips.");
                }
            }
        }

        Assert.Equal(3, checkedContainers);
    }
}
