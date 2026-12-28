using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace HAWindows.Platform;

/// <summary>
/// Applies Light, Dark, and Windows High Contrast title bar styling to WinUI 3 windows
/// and listens for live AccessibilitySettings.HighContrastChanged updates.
/// </summary>
internal sealed partial class WindowTitleBarThemeHelper : IDisposable
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private readonly nint _hWnd;
    private readonly AppWindow _appWindow;
    private readonly FrameworkElement _rootElement;
    private readonly DispatcherQueue _dispatcher;
    private readonly AccessibilitySettings _accessibilitySettings;
    private readonly UISettings _uiSettings;
    private bool _disposed;

    public WindowTitleBarThemeHelper(
        nint hWnd,
        AppWindow appWindow,
        FrameworkElement rootElement,
        DispatcherQueue dispatcher)
    {
        _hWnd = hWnd;
        _appWindow = appWindow;
        _rootElement = rootElement;
        _dispatcher = dispatcher;
        _accessibilitySettings = new AccessibilitySettings();
        _uiSettings = new UISettings();

        try { _accessibilitySettings.HighContrastChanged += OnHighContrastChanged; } catch { }
        try { _uiSettings.ColorValuesChanged += OnColorValuesChanged; } catch { }
    }

    public void Apply()
    {
        if (_disposed) return;

        bool isHighContrast = false;
        try { isHighContrast = _accessibilitySettings.HighContrast; } catch { }

        bool isDark = _rootElement.ActualTheme == ElementTheme.Dark;
        int useDark = isDark ? 1 : 0;
        try { _ = DwmSetWindowAttribute(_hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)); } catch { }

        if (!AppWindowTitleBar.IsCustomizationSupported())
            return;

        var titleBar = _appWindow.TitleBar;

        if (isHighContrast)
        {
            // Reset custom caption colors so Windows High Contrast themes (Aquatic, Desert, Dusk, Night Sky)
            // render system-defined contrast-guaranteed button foregrounds and backgrounds.
            titleBar.ButtonBackgroundColor = null;
            titleBar.ButtonInactiveBackgroundColor = null;
            titleBar.ButtonForegroundColor = null;
            titleBar.ButtonHoverForegroundColor = null;
            titleBar.ButtonPressedForegroundColor = null;
            titleBar.ButtonInactiveForegroundColor = null;
            titleBar.ButtonHoverBackgroundColor = null;
            titleBar.ButtonPressedBackgroundColor = null;
            return;
        }

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x19, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF);
        }
        else
        {
            titleBar.ButtonForegroundColor = Colors.Black;
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonPressedForegroundColor = Colors.Black;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x99, 0x00, 0x00, 0x00);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x14, 0x00, 0x00, 0x00);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x22, 0x00, 0x00, 0x00);
        }
    }

    private void OnHighContrastChanged(AccessibilitySettings sender, object args) =>
        _dispatcher.TryEnqueue(Apply);

    private void OnColorValuesChanged(UISettings sender, object args) =>
        _dispatcher.TryEnqueue(Apply);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _accessibilitySettings.HighContrastChanged -= OnHighContrastChanged; } catch { }
        try { _uiSettings.ColorValuesChanged -= OnColorValuesChanged; } catch { }
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
