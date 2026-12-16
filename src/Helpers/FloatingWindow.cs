using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChiliMusic;

internal static class FloatingWindow
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref AttributeData data);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x, int y, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [StructLayout(LayoutKind.Sequential)] private struct AccentPolicy { public int State, Flags, Tint, Animation; }
    [StructLayout(LayoutKind.Sequential)] private struct AttributeData { public int Attribute; public IntPtr Data; public int Size; }

    internal static void Move(IntPtr handle, int x, int y) => SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
    internal static void Place(Window window, System.Drawing.Rectangle area, int right, int bottom)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        int width = (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
        Move(new WindowInteropHelper(window).Handle,
            Math.Max(area.Left, Math.Min(area.Right, right) - width),
            Math.Max(area.Top, Math.Min(area.Bottom, bottom) - height));
    }
    // The compositor blurs the desktop behind the HWND. Keep its region inside the WPF rounded surface.
    internal static unsafe bool Frost(Window window, int strength)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || window.ActualWidth <= 0 || window.ActualHeight <= 0) return false;
        if (strength > 0 && window.WindowState != System.Windows.WindowState.Maximized)
        {
            double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
            int d = (int)Math.Round(36 * scale);
            var region = CreateRoundRectRgn(0, 0, (int)Math.Round(window.ActualWidth * scale) + 1,
                (int)Math.Round(window.ActualHeight * scale) + 1, d, d);
            if (region != IntPtr.Zero && SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
        }
        else SetWindowRgn(hwnd, IntPtr.Zero, true);
        var policy = new AccentPolicy
        {
            State = strength == 0 ? 0 : OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? 4 : 3,
            Tint = (Math.Max(1, strength / 2) << 24) | (Theme.IsDark ? 0x241810 : 0xfffaf5)
        };
        var data = new AttributeData { Attribute = 19, Data = (IntPtr)(&policy), Size = sizeof(AccentPolicy) };
        try { return SetWindowCompositionAttribute(hwnd, ref data); }
        catch (EntryPointNotFoundException) { return false; }
    }
}

