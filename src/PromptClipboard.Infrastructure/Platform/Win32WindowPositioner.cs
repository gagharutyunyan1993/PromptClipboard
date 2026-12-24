namespace PromptClipboard.Infrastructure.Platform;

using PromptClipboard.Domain.Interfaces;
using Serilog;
using System.Runtime.InteropServices;

public sealed class Win32WindowPositioner : IWindowPositioner
{
    private readonly ILogger _log;

    public Win32WindowPositioner(ILogger log)
    {
        _log = log;
    }

    public ScreenPosition GetPositionNearCaret(IntPtr targetHwnd, double width, double height)
    {
        var threadId = NativeMethods.GetWindowThreadProcessId(targetHwnd, out _);

        var guiInfo = new NativeMethods.GUITHREADINFO();
        guiInfo.cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>();

        double dpiScale = 1.0;

        if (NativeMethods.GetGUIThreadInfo(threadId, ref guiInfo) && guiInfo.hwndCaret != IntPtr.Zero)
        {
            var rcCaret = guiInfo.rcCaret;
            NativeMethods.MapWindowPoints(guiInfo.hwndCaret, IntPtr.Zero, ref rcCaret, 2);

            var screenX = rcCaret.Left;
            var screenY = rcCaret.Bottom + 4; // small offset below caret

            var pt = new NativeMethods.POINT { X = screenX, Y = screenY };
            var monitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            dpiScale = GetDpiScale(monitor);

            var clamped = ClampToMonitor(screenX, screenY, width, height, monitor, dpiScale);
            return new ScreenPosition { X = clamped.X, Y = clamped.Y, DpiScale = dpiScale };
        }

        // Fallback: cursor position
        _log.Debug("Caret not found, using cursor position");
        if (NativeMethods.GetCursorPos(out var cursorPt))
        {
            var monitor = NativeMethods.MonitorFromPoint(cursorPt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            dpiScale = GetDpiScale(monitor);
            var clamped = ClampToMonitor(cursorPt.X, cursorPt.Y + 20, width, height, monitor, dpiScale);
            return new ScreenPosition { X = clamped.X, Y = clamped.Y, DpiScale = dpiScale };
        }

        return new ScreenPosition { X = 100, Y = 100, DpiScale = 1.0 };
    }

    public ScreenPosition GetCenteredPosition(double width, double height)
    {
        NativeMethods.GetCursorPos(out var cursor);
        var monitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var dpiScale = GetDpiScale(monitor);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
            return new ScreenPosition { X = 100, Y = 100, DpiScale = dpiScale };

        var work = mi.rcWork;
        return new ScreenPosition
        {
            X = work.Left / dpiScale + Math.Max(0, ((work.Right - work.Left) / dpiScale - width) / 2),
            Y = work.Top / dpiScale + Math.Max(0, ((work.Bottom - work.Top) / dpiScale - height) / 2),
            DpiScale = dpiScale
        };
    }

    private static double GetDpiScale(IntPtr monitor)
    {
        if (NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0)
            return dpiX / 96.0;
        return 1.0;
    }

    private static (double X, double Y) ClampToMonitor(int x, int y, double width, double height, IntPtr monitor, double dpiScale)
    {
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
            return (x / dpiScale, y / dpiScale);

        var work = mi.rcWork;
        var clampedX = Math.Max(work.Left, Math.Min(x, work.Right - width * dpiScale));
        var clampedY = Math.Max(work.Top, Math.Min(y, work.Bottom - height * dpiScale));

        // WPF uses device-independent pixels
        return (clampedX / dpiScale, clampedY / dpiScale);
    }
}
