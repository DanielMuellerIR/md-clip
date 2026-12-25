using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MdClip;

internal static class ViewNative
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int WindowExtendedStyle = -20;
    private const int NoActivate = 0x08000000;
    private const int ToolWindow = 0x00000080;
    private const int Transparent = 0x00000020;
    private const uint NoResize = 0x0001;
    private const uint NoZOrder = 0x0004;
    private const uint NoActivation = 0x0010;
    private const uint MonitorDefaultToNearest = 2;

    internal static void SetDarkTitlebar(Window window, bool dark)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        int value = dark ? 1 : 0;
        if (handle != 0)
            _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref value, sizeof(int));
    }

    internal static void SizePreview(Window window, Size client, Size minimum)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (!GetWindowRect(handle, out var outer) || !GetClientRect(handle, out var inner))
            return;

        var dpi = VisualTreeHelper.GetDpi(window);
        double frameWidth = (outer.Width - inner.Width) / dpi.DpiScaleX;
        double frameHeight = (outer.Height - inner.Height) / dpi.DpiScaleY;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var work = GetMonitorInfo(MonitorFromWindow(handle, MonitorDefaultToNearest), ref info)
            ? new Size(Math.Floor(info.WorkArea.Width / dpi.DpiScaleX), Math.Floor(info.WorkArea.Height / dpi.DpiScaleY))
            : SystemParameters.WorkArea.Size;
        FitPreview(window, client, minimum, new Size(frameWidth, frameHeight), work);
    }

    internal static void FitPreview(Window window, Size client, Size minimum, Size frame, Size work)
    {
        window.MinWidth = Math.Min(minimum.Width + frame.Width, work.Width);
        window.MinHeight = Math.Min(minimum.Height + frame.Height, work.Height);
        window.Width = Math.Min(client.Width + frame.Width, work.Width);
        window.Height = Math.Min(client.Height + frame.Height, work.Height);
    }

    internal static void MakePassive(Window window, bool clickThrough)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        int style = GetWindowLong(handle, WindowExtendedStyle) | NoActivate | ToolWindow;
        if (clickThrough)
            style |= Transparent;
        _ = SetWindowLong(handle, WindowExtendedStyle, style);
    }

    internal static bool TryActiveWorkArea(out NativeRect area)
    {
        nint foreground = GetForegroundWindow();
        nint monitor = foreground != 0
            ? MonitorFromWindow(foreground, MonitorDefaultToNearest)
            : 0;
        if (monitor == 0 && GetCursorPos(out var cursor))
            monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        bool success = monitor != 0 && GetMonitorInfo(monitor, ref info);
        area = info.WorkArea;
        return success;
    }

    internal static void MovePassive(Window window, int x, int y)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        _ = SetWindowPos(handle, 0, x, y, 0, 0, NoResize | NoZOrder | NoActivation);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
        internal readonly int Width => Right - Left;
        internal readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        internal int Size;
        internal NativeRect ScreenArea;
        internal NativeRect WorkArea;
        internal int Flags;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
