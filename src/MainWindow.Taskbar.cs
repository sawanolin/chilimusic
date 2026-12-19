using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Drawing;
using System.Drawing.Imaging;

namespace ChiliMusic;

public partial class MainWindow
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmSetIconicThumbnail(IntPtr h, IntPtr bitmap, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmInvalidateIconicBitmaps(IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr hwnd, string name, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RemoveProp(IntPtr hwnd, string name);
    internal static void RegisterSlot(IntPtr handle, PlayerViewModel vm)
    {
        if (handle == IntPtr.Zero) return;
        if (vm.Settings.TaskbarEnabled && vm.Settings.TaskbarBloom) SetProp(handle, "ChiliMusic.Bloom.Width", Math.Clamp(vm.Settings.TaskbarWidth, 240, 480));
        else RemoveProp(handle, "ChiliMusic.Bloom.Width");
    }
    private IntPtr _previewHandle;

    private void AttachPreview()
    {
        _previewHandle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_previewHandle)?.AddHook(PreviewMessage);
        Vm.PropertyChanged += (_, e) =>
        {
            if (Vm.Settings.TaskbarEnabled && e.PropertyName is "Title" or "Artist" or "Cover" or "PlayGlyph")
                DwmInvalidateIconicBitmaps(_previewHandle);
        };
        ConfigurePreview();
    }

    internal void ConfigurePreview()
    {
        if (_previewHandle == IntPtr.Zero) return;
        int enabled = Vm.Settings.TaskbarEnabled ? 1 : 0;
        RegisterSlot(_previewHandle, Vm);
        foreach (var button in TaskbarItemInfo.ThumbButtonInfos)
            button.Visibility = enabled == 1 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // DWMWA_FORCE_ICONIC_REPRESENTATION and DWMWA_HAS_ICONIC_BITMAP.
        DwmSetWindowAttribute(_previewHandle, 7, ref enabled, sizeof(int));
        DwmSetWindowAttribute(_previewHandle, 10, ref enabled, sizeof(int));
        DwmInvalidateIconicBitmaps(_previewHandle);
    }

    private IntPtr PreviewMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x8000 + 0x413)
        {
            handled = true;
            if (Vm.Settings.TaskbarEnabled && IsVisible) Host.SetTaskbarSlot(wParam, lParam);
            return IntPtr.Zero;
        }
        if (message != 0x0323 || !Vm.Settings.TaskbarEnabled) return IntPtr.Zero;
        int width = (int)(lParam.ToInt64() >> 16) & 65535;
        int height = Math.Min((int)lParam.ToInt64() & 65535, width / 3);
        if (width < 96 || width > 4096 || height < 28) return IntPtr.Zero;
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Theme.IsDark ? System.Drawing.Color.FromArgb(29,32,42) : System.Drawing.Color.WhiteSmoke);
            float scale = height / 72f;
            g.ScaleTransform(scale, scale);
            float x = 10;
            if (Vm.Settings.TaskbarShowCover && Vm.Cover is System.Windows.Media.Imaging.BitmapSource cover)
            {
                var small = new System.Windows.Media.Imaging.TransformedBitmap(cover,
                    new System.Windows.Media.ScaleTransform(64d / cover.PixelWidth, 64d / cover.PixelHeight));
                var pixels = new System.Windows.Media.Imaging.FormatConvertedBitmap(small, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
                using var art = new Bitmap(pixels.PixelWidth, pixels.PixelHeight, PixelFormat.Format32bppPArgb);
                var bits = art.LockBits(new Rectangle(0,0,art.Width,art.Height), ImageLockMode.WriteOnly, art.PixelFormat);
                try { pixels.CopyPixels(System.Windows.Int32Rect.Empty, bits.Scan0, bits.Stride * art.Height, bits.Stride); }
                finally { art.UnlockBits(bits); }
                g.DrawImage(art, 8, 8, 56, 56);
                x = 72;
            }
            using var font = NativeFonts.Create(14);
            using var sub = NativeFonts.Create(11);
            using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            bool artist = Vm.Settings.TaskbarShowArtist && Vm.Current != null;
            g.DrawString(Vm.Current?.Title ?? "chilimusic", font, Theme.IsDark ? System.Drawing.Brushes.White : System.Drawing.Brushes.Black,
                new RectangleF(x, artist ? 14 : 25, width / scale - x - 6, 23), format);
            if (artist) g.DrawString(Vm.Artist, sub, Theme.IsDark ? System.Drawing.Brushes.LightGray : System.Drawing.Brushes.DimGray,
                new RectangleF(x, 40, width / scale - x - 6, 22), format);
        }
        var handle = bitmap.GetHbitmap();
        try { handled = DwmSetIconicThumbnail(hwnd, handle, 0) == 0; }
        finally { DeleteObject(handle); }
        return IntPtr.Zero;
    }
}
