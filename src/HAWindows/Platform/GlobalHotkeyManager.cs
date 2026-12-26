using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HAWindows.Helpers;

namespace HAWindows.Platform;

/// <summary>
/// Registers a system-wide Win32 hotkey on MainWindow using SetWindowSubclass (Native AOT safe).
/// </summary>
public sealed partial class GlobalHotkeyManager : IDisposable
{
    private const uint WM_HOTKEY = 0x0312;
    private const nuint SubclassId = 0x48415731; // 'HAW1'
    private const int AssistHotkeyId = 1;

    private static readonly ConcurrentDictionary<nint, Action> Callbacks = new();

    private readonly nint _hwnd;
    private bool _subclassed;
    private bool _registered;
    private bool _disposed;

    public bool IsRegistered => _registered;

    public GlobalHotkeyManager(nint hwnd, Action onTriggered)
    {
        _hwnd = hwnd;
        Callbacks[hwnd] = onTriggered;
    }

    public bool Register(bool enabled, string? hotkeyText)
    {
        Unregister();
        if (!enabled || _hwnd == 0)
            return false;

        if (!HotkeyParser.TryParse(hotkeyText, out var parsed))
            return false;

        EnsureSubclassed();
        _registered = RegisterHotKey(_hwnd, AssistHotkeyId, parsed.Modifiers, parsed.VirtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered && _hwnd != 0)
        {
            try { UnregisterHotKey(_hwnd, AssistHotkeyId); } catch { }
            _registered = false;
        }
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
        if (msg == WM_HOTKEY && (int)wParam == AssistHotkeyId && Callbacks.TryGetValue(hwnd, out var cb))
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
        Unregister();
        if (_subclassed && _hwnd != 0)
        {
            delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> proc = &SubclassProc;
            try { RemoveWindowSubclass(_hwnd, (nint)proc, SubclassId); } catch { }
            _subclassed = false;
        }
        Callbacks.TryRemove(_hwnd, out _);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint hWnd, nint pfnSubclass, nuint uIdSubclass);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hWnd, uint uMsg, nuint wParam, nint lParam);
}
