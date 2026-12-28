using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HAWindows.Helpers;
using HAWindows.Services;

namespace HAWindows.Platform;

/// <summary>
/// Integrates with Windows Restart Manager (RegisterApplicationRestart) and handles
/// WM_QUERYENDSESSION / WM_ENDSESSION on MainWindow using SetWindowSubclass (Native AOT safe).
/// </summary>
public sealed partial class ApplicationRestartManager : IDisposable
{
    private const uint WM_QUERYENDSESSION = 0x0011;
    private const uint WM_ENDSESSION = 0x0016;
    private const nuint SubclassId = 0x48415732; // 'HAW2'

    private static readonly ConcurrentDictionary<nint, Action> SessionEndingCallbacks = new();

    private readonly nint _hwnd;
    private readonly AppLogger _logger;
    private bool _subclassed;
    private bool _registered;
    private string? _lastCommandLine;
    private bool _disposed;

    public ApplicationRestartManager(nint hwnd, Action onSessionEnding, AppLogger? logger = null)
    {
        _hwnd = hwnd;
        _logger = logger ?? AppLogger.Shared;
        if (_hwnd != 0)
        {
            SessionEndingCallbacks[_hwnd] = onSessionEnding;
            EnsureSubclassed();
        }
    }

    public bool Register(bool isHiddenToTray, bool isKioskMode = false)
    {
        if (_disposed) return false;

        var args = LaunchArguments.BuildRestartArguments(isHiddenToTray, isKioskMode);
        if (_registered && string.Equals(_lastCommandLine, args, StringComparison.Ordinal))
            return true;

        try
        {
            int hr = RegisterApplicationRestart(args, dwFlags: 0);
            _registered = hr >= 0;
            if (_registered)
            {
                _lastCommandLine = args;
                _logger.Debug("RestartManager", $"Registered for Windows Restart Manager with args '{args}'.");
            }
            else
            {
                _logger.Warning("RestartManager", $"RegisterApplicationRestart failed (HRESULT 0x{hr:X8}).");
            }
            return _registered;
        }
        catch (Exception ex)
        {
            _logger.Warning("RestartManager", $"RegisterApplicationRestart threw: {ex.Message}");
            return false;
        }
    }

    public void Unregister()
    {
        if (!_registered) return;
        _registered = false;
        _lastCommandLine = null;
        try
        {
            _ = UnregisterApplicationRestart();
            _logger.Debug("RestartManager", "Unregistered from Windows Restart Manager.");
        }
        catch { }
    }

    private unsafe void EnsureSubclassed()
    {
        if (_subclassed || _hwnd == 0) return;
        delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
        _subclassed = SetWindowSubclass(_hwnd, (nint)proc, SubclassId, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (msg == WM_QUERYENDSESSION)
        {
            return 1; // TRUE: allow Windows Update / logoff / restart to proceed
        }

        if (msg == WM_ENDSESSION && wParam != 0 && SessionEndingCallbacks.TryGetValue(hwnd, out var cb))
        {
            try { cb(); } catch { }
            return 0;
        }

        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    public unsafe void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subclassed && _hwnd != 0)
        {
            delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
            try { RemoveWindowSubclass(_hwnd, (nint)proc, SubclassId); } catch { }
            _subclassed = false;
        }
        SessionEndingCallbacks.TryRemove(_hwnd, out _);
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegisterApplicationRestart(string? pwzCommandline, uint dwFlags);

    [LibraryImport("kernel32.dll")]
    private static partial int UnregisterApplicationRestart();

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hWnd, uint uMsg, nuint wParam, nint lParam);
}
