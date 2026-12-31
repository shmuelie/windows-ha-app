using System.Runtime.InteropServices;
using HAWindows.Helpers;
using HAWindows.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace HAWindows.Platform;

/// <summary>
/// Hosts a WinUI 3 <see cref="MenuFlyout"/> for the system tray icon without
/// H.NotifyIcon's SecondWindow width-clamping bug. Uses a single reusable 1x1
/// borderless tool window anchored at the cursor and relies on WinUI 3's
/// <see cref="FlyoutBase.ShouldConstrainToRootBounds"/> = <c>false</c> so
/// <see cref="MenuFlyoutPresenter"/> measures and renders its own unconstrained
/// popup at full width across all DPI scales, localized labels, and dynamic items.
/// </summary>
internal sealed partial class TrayContextMenuHost : IDisposable
{
    private Window? _hostWindow;
    private AppWindow? _hostAppWindow;
    private nint _hostHwnd;
    private Grid? _anchor;
    private bool _isLoaded;
    private bool _disposed;
    private ElementTheme _requestedTheme = ElementTheme.Default;
    private MenuFlyout? _activeFlyout;
    private MenuFlyout? _pendingFlyout;
    private FlyoutPlacementMode _pendingPlacement = FlyoutPlacementMode.Top;

    public void ApplyRequestedTheme(ElementTheme theme)
    {
        _requestedTheme = theme;
        if (_anchor != null)
        {
            _anchor.RequestedTheme = theme;
        }
    }

    public void Show(MenuFlyout flyout)
    {
        if (_disposed)
            return;

        EnsureHostWindow();
        if (_hostWindow == null || _hostAppWindow == null || _anchor == null || _hostHwnd == 0)
            return;

        if (!GetCursorPos(out var cursor))
            return;

        var anchorPoint = WindowBoundsHelper.ResolveTrayMenuAnchor(
            cursor.X,
            cursor.Y,
            WindowBoundsHelper.GetMonitorWorkAreas());
        var placement = anchorPoint.PreferOpenAbove
            ? FlyoutPlacementMode.Top
            : FlyoutPlacementMode.Bottom;

        _hostAppWindow.MoveAndResize(new RectInt32(anchorPoint.X, anchorPoint.Y, 1, 1));
        _anchor.RequestedTheme = _requestedTheme;

        if (!_isLoaded)
        {
            _pendingFlyout = flyout;
            _pendingPlacement = placement;
            _hostWindow.Activate();
            _ = SetForegroundWindow(_hostHwnd);
            return;
        }

        _ = ShowWindow(_hostHwnd, SW_SHOW);
        _ = SetForegroundWindow(_hostHwnd);
        _hostWindow.Activate();
        ShowFlyoutNow(flyout, placement);
    }

    private void EnsureHostWindow()
    {
        if (_hostWindow != null)
            return;

        var anchor = new Grid
        {
            Width = 1,
            Height = 1,
            Background = new SolidColorBrush(Colors.Transparent),
            RequestedTheme = _requestedTheme,
        };
        anchor.Loaded += OnAnchorLoaded;

        var window = new Window
        {
            Content = anchor,
        };
        window.Activated += OnHostWindowActivated;

        var hwnd = WindowNative.GetWindowHandle(window);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.IsShownInSwitchers = false;

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }

        ConfigureToolWindowStyles(hwnd);

        _anchor = anchor;
        _hostWindow = window;
        _hostAppWindow = appWindow;
        _hostHwnd = hwnd;
    }

    private void OnAnchorLoaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        if (_pendingFlyout is { } flyout)
        {
            var placement = _pendingPlacement;
            _pendingFlyout = null;
            ShowFlyoutNow(flyout, placement);
        }
    }

    private void ShowFlyoutNow(MenuFlyout flyout, FlyoutPlacementMode placement)
    {
        if (_disposed || _anchor == null || _anchor.XamlRoot == null)
        {
            HideHostWindow();
            return;
        }

        if (_activeFlyout != null && !ReferenceEquals(_activeFlyout, flyout))
        {
            _activeFlyout.Closed -= OnFlyoutClosed;
            try { _activeFlyout.Hide(); } catch { }
        }

        flyout.Closed -= OnFlyoutClosed;
        if (flyout.IsOpen)
        {
            flyout.Hide();
        }

        flyout.Closed += OnFlyoutClosed;
        flyout.ShouldConstrainToRootBounds = false;
        flyout.Placement = placement;

        _activeFlyout = flyout;
        try
        {
            flyout.ShowAt(_anchor, new FlyoutShowOptions
            {
                Placement = placement,
                ShowMode = FlyoutShowMode.Standard,
            });
        }
        catch (Exception ex)
        {
            flyout.Closed -= OnFlyoutClosed;
            if (ReferenceEquals(_activeFlyout, flyout))
            {
                _activeFlyout = null;
            }
            AppLogger.Shared.Error("TrayMenu", "Failed to display system tray context menu.", ex);
            HideHostWindow();
        }
    }

    private void OnFlyoutClosed(object? sender, object e)
    {
        if (sender is MenuFlyout flyout)
        {
            flyout.Closed -= OnFlyoutClosed;
            if (ReferenceEquals(_activeFlyout, flyout))
            {
                _activeFlyout = null;
            }
        }

        HideHostWindow();
    }

    private void OnHostWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
            return;

        // Only dismiss when focus moved to another process (e.g., clicking the taskbar
        // or another app). Clicking a MenuFlyoutItem inside the unconstrained WinUI popup
        // stays within this process and closes cleanly via Flyout.Closed after Command runs.
        var fg = GetForegroundWindow();
        if (fg != 0)
        {
            _ = GetWindowThreadProcessId(fg, out var fgPid);
            if (fgPid == (uint)Environment.ProcessId)
                return;
        }

        if (_activeFlyout is { IsOpen: true } flyout)
        {
            try { flyout.Hide(); } catch { }
        }
        HideHostWindow();
    }

    private void HideHostWindow()
    {
        if (_hostHwnd != 0)
        {
            _ = ShowWindow(_hostHwnd, SW_HIDE);
        }
    }

    private static void ConfigureToolWindowStyles(nint hwnd)
    {
        var style = GetWindowLongPtr(hwnd, GWL_STYLE);
        style = (nint)(((long)style & ~(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU)) | WS_POPUP);
        _ = SetWindowLongPtr(hwnd, GWL_STYLE, style);

        var exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        exStyle = (nint)(((long)exStyle & ~WS_EX_APPWINDOW) | WS_EX_TOOLWINDOW);
        _ = SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);

        int noRound = DWMWCP_DONOTROUND;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(int));

        uint noBorder = DWMWA_COLOR_NONE;
        _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref noBorder, sizeof(uint));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _pendingFlyout = null;

        if (_activeFlyout != null)
        {
            _activeFlyout.Closed -= OnFlyoutClosed;
            try { _activeFlyout.Hide(); } catch { }
            _activeFlyout = null;
        }

        if (_anchor != null)
        {
            _anchor.Loaded -= OnAnchorLoaded;
            _anchor = null;
        }

        if (_hostWindow != null)
        {
            _hostWindow.Activated -= OnHostWindowActivated;
            try { _hostWindow.Close(); } catch { }
            _hostWindow = null;
        }

        _hostAppWindow = null;
        _hostHwnd = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_THICKFRAME = 0x00040000L;
    private const long WS_MINIMIZEBOX = 0x00020000L;
    private const long WS_MAXIMIZEBOX = 0x00010000L;
    private const long WS_SYSMENU = 0x00080000L;
    private const long WS_POPUP = 0x80000000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_DONOTROUND = 1;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);
}
