using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace HAWindows.Helpers;

/// <summary>
/// Represents an integer rectangle in screen pixel coordinates.
/// </summary>
public readonly record struct RectInt(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public readonly record struct TrayMenuAnchor(int X, int Y, bool PreferOpenAbove);

/// <summary>
/// Persisted window bounds validation and Win32 monitor work-area enumeration.
/// Uses Win32 EnumDisplayMonitors/GetMonitorInfoW instead of DisplayArea.FindAll()
/// to avoid E_NOINTERFACE under Native AOT.
/// </summary>
public static unsafe partial class WindowBoundsHelper
{
    public const int MinWidth = 480;
    public const int MinHeight = 360;
    private const uint MONITORINFOF_PRIMARY = 0x00000001;

    /// <summary>
    /// Resolves the screen-pixel anchor point and preferred vertical direction for a system tray
    /// context menu by clamping the cursor position into the nearest monitor's work area.
    /// </summary>
    public static TrayMenuAnchor ResolveTrayMenuAnchor(
        int cursorX,
        int cursorY,
        IReadOnlyList<RectInt> monitorWorkAreas)
    {
        if (monitorWorkAreas is null || monitorWorkAreas.Count == 0)
        {
            return new TrayMenuAnchor(cursorX, cursorY, PreferOpenAbove: true);
        }

        RectInt? bestWorkArea = null;
        long bestDistanceSq = long.MaxValue;

        foreach (var wa in monitorWorkAreas)
        {
            if (wa.Width <= 0 || wa.Height <= 0)
                continue;

            int clampedX = Math.Clamp(cursorX, wa.X, wa.Right - 1);
            int clampedY = Math.Clamp(cursorY, wa.Y, wa.Bottom - 1);
            long dx = (long)cursorX - clampedX;
            long dy = (long)cursorY - clampedY;
            long distSq = (dx * dx) + (dy * dy);

            if (distSq < bestDistanceSq)
            {
                bestDistanceSq = distSq;
                bestWorkArea = wa;
            }
        }

        if (bestWorkArea is not { } target)
        {
            return new TrayMenuAnchor(cursorX, cursorY, PreferOpenAbove: true);
        }

        int anchorX = Math.Clamp(cursorX, target.X, target.Right - 1);
        int anchorY = Math.Clamp(cursorY, target.Y, target.Bottom - 1);
        bool preferOpenAbove = cursorY >= target.Y + (target.Height / 2);
        return new TrayMenuAnchor(anchorX, anchorY, preferOpenAbove);
    }

    /// <summary>
    /// Validates and clamps saved window bounds against currently active monitor work areas.
    /// Returns null if saved dimensions are missing/invalid or no monitors are available.
    /// </summary>
    public static RectInt? ResolveRestoredBounds(
        int? savedX,
        int? savedY,
        int? savedWidth,
        int? savedHeight,
        IReadOnlyList<RectInt> monitorWorkAreas)
    {
        if (monitorWorkAreas is null || monitorWorkAreas.Count == 0)
            return null;

        if (savedWidth is not > 0 || savedHeight is not > 0)
            return null;

        RectInt targetWorkArea = monitorWorkAreas[0];
        bool hasSavedPosition = savedX.HasValue && savedY.HasValue;
        bool matchedMonitor = false;

        if (hasSavedPosition)
        {
            var savedRect = new RectInt(savedX!.Value, savedY!.Value, savedWidth.Value, savedHeight.Value);
            long bestOverlap = 0;

            foreach (var workArea in monitorWorkAreas)
            {
                if (workArea.Width <= 0 || workArea.Height <= 0)
                    continue;

                var overlap = ComputeIntersectionArea(savedRect, workArea);
                if (overlap > bestOverlap)
                {
                    bestOverlap = overlap;
                    targetWorkArea = workArea;
                    matchedMonitor = true;
                }
            }
        }

        if (targetWorkArea.Width <= 0 || targetWorkArea.Height <= 0)
        {
            targetWorkArea = default;
            foreach (var wa in monitorWorkAreas)
            {
                if (wa.Width > 0 && wa.Height > 0)
                {
                    targetWorkArea = wa;
                    break;
                }
            }
            if (targetWorkArea.Width <= 0 || targetWorkArea.Height <= 0)
                return null;
        }

        int minW = Math.Min(MinWidth, targetWorkArea.Width);
        int minH = Math.Min(MinHeight, targetWorkArea.Height);
        int width = Math.Clamp(savedWidth.Value, minW, targetWorkArea.Width);
        int height = Math.Clamp(savedHeight.Value, minH, targetWorkArea.Height);

        int x;
        int y;
        if (hasSavedPosition && matchedMonitor)
        {
            x = Math.Clamp(savedX!.Value, targetWorkArea.X, targetWorkArea.Right - width);
            y = Math.Clamp(savedY!.Value, targetWorkArea.Y, targetWorkArea.Bottom - height);
        }
        else
        {
            x = targetWorkArea.X + (targetWorkArea.Width - width) / 2;
            y = targetWorkArea.Y + (targetWorkArea.Height - height) / 2;
        }

        return new RectInt(x, y, width, height);
    }

    private static long ComputeIntersectionArea(RectInt a, RectInt b)
    {
        int left = Math.Max(a.X, b.X);
        int top = Math.Max(a.Y, b.Y);
        int right = Math.Min(a.Right, b.Right);
        int bottom = Math.Min(a.Bottom, b.Bottom);
        if (right <= left || bottom <= top)
            return 0;

        return (long)(right - left) * (bottom - top);
    }

    /// <summary>
    /// Enumerates visible monitor work areas via Win32 EnumDisplayMonitors + GetMonitorInfoW,
    /// placing the primary monitor first.
    /// </summary>
    public static IReadOnlyList<RectInt> GetMonitorWorkAreas()
    {
        var areas = new List<RectInt>();
        var handle = GCHandle.Alloc(areas);
        try
        {
            EnumDisplayMonitors(0, 0, &MonitorEnumCallback, GCHandle.ToIntPtr(handle));
        }
        catch { }
        finally
        {
            handle.Free();
        }
        return areas;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int MonitorEnumCallback(nint hMonitor, nint hdcMonitor, RECT* lprcMonitor, nint dwData)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (GetMonitorInfoW(hMonitor, ref info))
        {
            var work = info.rcWork;
            int width = work.Right - work.Left;
            int height = work.Bottom - work.Top;
            if (width > 0 && height > 0)
            {
                var handle = GCHandle.FromIntPtr(dwData);
                if (handle.Target is List<RectInt> areas)
                {
                    var rect = new RectInt(work.Left, work.Top, width, height);
                    if ((info.dwFlags & MONITORINFOF_PRIMARY) != 0)
                        areas.Insert(0, rect);
                    else
                        areas.Add(rect);
                }
            }
        }
        return 1;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(
        nint hdc,
        nint lprcClip,
        delegate* unmanaged[Stdcall]<nint, nint, RECT*, nint, int> lpfnEnum,
        nint dwData);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
