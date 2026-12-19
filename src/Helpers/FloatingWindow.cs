using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace ChiliMusic;

internal static class FloatingWindow
{
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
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
}
