using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DColor = System.Drawing.Color;
namespace ChiliMusic;

public sealed class TaskbarService : IDisposable
{
    private static DColor ThemeProgressColor(bool dark)
    {
        var accent = ((System.Windows.Media.SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color;
        var surface = dark ? System.Windows.Media.Color.FromRgb(32, 32, 32) : System.Windows.Media.Color.FromRgb(240, 242, 246);
        return Theme.Contrast(accent, surface) >= 3 ? DColor.FromArgb(accent.R, accent.G, accent.B)
            : dark ? DColor.FromArgb(118, 211, 236) : DColor.FromArgb(34, 108, 154);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] private struct ScreenPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(ScreenPoint point);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    private readonly PlayerViewModel _vm; private readonly App _app; private readonly DispatcherTimer _timer;
    private TaskbarControl? _control; private IntPtr _taskbar; private System.Drawing.Rectangle _bounds; private bool _disposed, _renderPending;
    private readonly Dictionary<IntPtr, TaskbarControl> _secondary = [];
    private long _slotTick;
    private bool Bloom => _vm.Settings.TaskbarBloom;
    public bool Embedded => _control is { IsDisposed:false, IsHandleCreated:true }
        && (Bloom ? _slotTick != 0 : _taskbar != IntPtr.Zero && GetParent(_control.Handle) == _taskbar);
    public TaskbarService(PlayerViewModel vm, App app)
    {
        _vm = vm;
        _app = app;
        _vm.PropertyChanged += Changed;
        _timer = new();
        _timer.Tick += (_, _) => Layout();
        Refresh();
    }
    private IEnumerable<TaskbarControl> Controls => (_control == null ? Enumerable.Empty<TaskbarControl>() : new[] { _control }).Concat(_secondary.Values);
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == "Cover") foreach (var control in Controls) control.UpdateCover(); if (e.PropertyName is "Title" or "Artist" or "Cover" or "PlayGlyph" or "Position" or "Duration" or "ModeText") { if (_renderPending) return; _renderPending = true; Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _renderPending = false; if (!_disposed) foreach (var control in Controls) { control.RefreshTip(); control.RenderLayer(); } }); } }
    private void Layout()
    {
        if (_disposed) return;
        if (!_vm.Settings.TaskbarEnabled) return;
        if (Bloom)
        {
            if (_slotTick != 0 && Environment.TickCount64 - _slotTick > 500) Dismiss();
            return;
        }
        var shell = FindWindow("Shell_TrayWnd", null); if (shell == IntPtr.Zero) { Dismiss(); return; } bool created = false;
        if (shell != _taskbar || _control == null || _control.IsDisposed || !_control.IsHandleCreated || GetParent(_control.Handle) != shell) { _control?.Dispose(); _taskbar = shell; _control = new(shell, _vm, _app); _ = _control.Handle; created = true; Store.Log("INFO", Embedded ? "已嵌入 Shell_TrayWnd 原生任务栏子窗口" : "任务栏嵌入未成功"); }
        _bounds = Place(shell, _control, created);
        var shells = new HashSet<IntPtr>();
        if (_vm.Settings.TaskbarAllMonitors) { IntPtr next = IntPtr.Zero; while ((next = FindWindowEx(IntPtr.Zero, next, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) shells.Add(next); }
        foreach (var old in _secondary.Keys.Where(h => !shells.Contains(h)).ToArray()) { _secondary[old].Dispose(); _secondary.Remove(old); }
        foreach (var handle in shells) { if (!_secondary.TryGetValue(handle, out var control) || !control.IsHandleCreated || GetParent(control.Handle) != handle) { control?.Dispose(); control = new(handle, _vm, _app); _secondary[handle] = control; _ = control.Handle; } Place(handle, control, false); }
    }
    private System.Drawing.Rectangle Place(IntPtr shell, TaskbarControl control, bool force)
    {
        if (!GetClientRect(shell, out var client) || !GetWindowRect(shell, out var screen)) return default;
        double scale = GetDpiForWindow(shell) / 96.0; if (scale <= 0) scale = 1; control.DpiScale = (float)scale;
        int w = Math.Min(client.Right, (int)(Math.Clamp(_vm.Settings.TaskbarWidth, 240, 480) * scale)), h = Math.Min((int)(40 * scale), Math.Max(1, client.Bottom - 2));
        var tray = FindWindowEx(shell, IntPtr.Zero, "TrayNotifyWnd", null); int right = client.Right - (int)((shell == _taskbar ? 220 : 160) * scale); if (tray != IntPtr.Zero && GetWindowRect(tray, out var nr)) right = nr.Left - screen.Left - (int)(6 * scale);
        if (client.Bottom > client.Right)
        {
            w = Math.Max(1, client.Right - 2);
            right = client.Right - 1;
        }
        var bounds = new System.Drawing.Rectangle(Math.Max(0, right - w), Math.Max(0, (client.Bottom - h) / 2), w, h);
        if (force || control.Bounds != bounds || !IsWindowVisible(control.Handle)) control.ShowAt(bounds);
        return bounds;
    }
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    internal void SetSlot(IntPtr origin, IntPtr size)
    {
        if (_disposed || !Bloom || !_vm.Settings.TaskbarEnabled) return;
        if (size == IntPtr.Zero) { if (Embedded) Dismiss(); return; }
        int x = (short)origin.ToInt64(), y = (short)(origin.ToInt64() >> 16);
        int w = (ushort)size.ToInt64(), h = (ushort)(size.ToInt64() >> 16);
        var monitor = System.Windows.Forms.Screen.FromPoint(new(x, y));
        if (!monitor.Primary && !_vm.Settings.TaskbarAllMonitors) return;
        if (h is < 20 or > 240 || w < 20 || w > 2400 || y + h > monitor.Bounds.Bottom + 1 ||
            y < monitor.Bounds.Bottom - h - 32 || x < monitor.Bounds.Left || x + w > monitor.Bounds.Right) return;
        _control ??= new(IntPtr.Zero, _vm, _app);
        _slotTick = Environment.TickCount64; // Heartbeat from the layout extension.
        if (GetDpiForMonitor(MonitorFromPoint(new System.Drawing.Point(x, y), 2), 0, out uint dpi, out _) == 0)
            _control.DpiScale = Math.Max(1, dpi / 96f);
        var bounds = new System.Drawing.Rectangle(x,y,w,h);
        if (bounds != _bounds || !IsWindowVisible(_control.Handle))
        {
            _bounds = bounds;
            SetWindowPos(_control.Handle, new IntPtr(-1), x, y, w, h, 0x0010 | 0x0040);
            _control.RenderLayer();
        }
        _timer.Start();
    }
    private void Dismiss()
    {
        _slotTick = 0;
        foreach (var control in Controls) control.Dispose();
        _secondary.Clear();
        _control = null;
        _taskbar = IntPtr.Zero;
        _bounds = default;
        if (Bloom) _timer.Stop();
    }
    public void Refresh()
    {
        if (_disposed) return;
        _timer.Stop();
        Dismiss();
        if (!_vm.Settings.TaskbarEnabled) return;
        _timer.Interval = TimeSpan.FromMilliseconds(Bloom ? 100 : 1600);
        if (!Bloom) { Layout(); _timer.Start(); }
    }
    internal void TestCoverClick() => _control?.ClickCover();
    public object Diagnostics() => new { Embedded, Bloom, Visible = _control != null && IsWindowVisible(_control.Handle), _bounds.Width, _bounds.Height, _bounds.X, _bounds.Y, Secondary = _secondary.Count };
    public void Capture(string path) { if (_control == null) return; using var bitmap = new System.Drawing.Bitmap(_bounds.Width, _bounds.Height); _control.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0, 0, _bounds.Width, _bounds.Height)); bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }
    public void CaptureDesktop(string path)
    {
        if (_control == null || !GetWindowRect(_control.Handle, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) return;
        using var bitmap = new System.Drawing.Bitmap(r.Right-r.Left, r.Bottom-r.Top);
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, bitmap.Size);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
    public object HitDiagnostics() { GetWindowRect(_taskbar, out var rect); double scale = _control?.DpiScale ?? 1; double first = _bounds.Width / scale - 132; var checks = new List<object>(); foreach (int dx in new[] { 2, 30, 35, 63, 68, 96, 101, 129 }) { var point = new ScreenPoint { X = rect.Left + _bounds.X + (int)((first + dx) * scale), Y = rect.Top + _bounds.Y + 5 }; checks.Add(new { X = first + dx, Hit = WindowFromPoint(point) == _control?.Handle }); } return checks; }
    public void Dispose() { if (_disposed) return; _disposed = true; _timer.Stop(); _vm.PropertyChanged -= Changed; foreach (var control in Controls) control.Dispose(); _secondary.Clear(); }
    internal class TaskbarControl : System.Windows.Forms.Control
    {
        private readonly IntPtr _parent; private readonly PlayerViewModel _vm; private readonly App _app; private System.Drawing.Bitmap? _cover; private readonly System.Windows.Forms.ToolTip _tips = new(); private string _lastTip = "";
        private const int Outside = -2, Info = -1;
        private int _hover = Outside, _pressed = Outside;
        public float DpiScale { get; set; } = 1;
        private const float ButtonWidth = 33;
        private float ButtonStart => Width / DpiScale - 4 * ButtonWidth;
        private float Center(int index) => ButtonStart + (index + .5f) * ButtonWidth;
        private int ButtonAt(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height) return Outside;
            float width = Width / DpiScale, px = x / DpiScale;
            if (width < 176) return Info;
            if (width < 220) return Math.Abs(px - Center(1)) < ButtonWidth / 2 ? 1 : Info;
            return px < ButtonStart ? Info : Math.Min((int)((px - ButtonStart) / ButtonWidth), 3);
        }
        public TaskbarControl(IntPtr parent, PlayerViewModel vm, App app) { _parent = parent; _vm = vm; _app = app; Text = "chilimusic任务栏播放器"; AccessibleName = "chilimusic任务栏播放器"; SetStyle(System.Windows.Forms.ControlStyles.UserPaint | System.Windows.Forms.ControlStyles.AllPaintingInWmPaint | System.Windows.Forms.ControlStyles.OptimizedDoubleBuffer, true); Cursor = System.Windows.Forms.Cursors.Hand; UpdateCover(); }
        protected override System.Windows.Forms.CreateParams CreateParams { get { var cp = base.CreateParams; cp.Parent = _parent; cp.Style = _parent == IntPtr.Zero ? unchecked((int)0x80000000) : 0x40000000; cp.ExStyle = 0x08080080; cp.Width = 316; cp.Height = 40; return cp; } }
        internal void ShowAt(System.Drawing.Rectangle bounds)
        {
            SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0010 | 0x0040);
            RenderLayer();
        }
        public void UpdateCover() { _cover?.Dispose(); _cover = null; if (_vm.Cover is BitmapSource source) { double ratio = Math.Min(1, 64d / Math.Max(source.PixelWidth, source.PixelHeight)); var small = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(ratio, ratio)); small.Freeze(); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(small)); using var stream = new MemoryStream(); enc.Save(stream); stream.Position = 0; using var image = new System.Drawing.Bitmap(stream); _cover = new(image); } }
        internal void ClickCover()
        {
            var click = new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, 12, 14, 0);
            OnMouseDown(click);
            OnMouseUp(click);
        }
        protected override void OnMouseDown(System.Windows.Forms.MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != System.Windows.Forms.MouseButtons.Left) return;
            _pressed = _hover = ButtonAt(e.X, e.Y);
            RenderLayer();
        }
        protected override void OnMouseUp(System.Windows.Forms.MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == System.Windows.Forms.MouseButtons.Right) { _app.ShowTrayMenu(); return; }
            if (e.Button != System.Windows.Forms.MouseButtons.Left) return;
            int origin = _pressed;
            _pressed = Outside;
            _hover = ButtonAt(e.X, e.Y);
            if (origin == _hover)
            {
                switch (origin)
                {
                    case 0: _vm.Run(_vm.PreviousAsync); break;
                    case 1: _vm.Run(_vm.ToggleAsync); break;
                    case 2: _vm.Run(() => _vm.NextAsync(false)); break;
                    case 3: _vm.CycleMode(); break;
                    case Info: _app.OpenFromTaskbar(); break;
                }
            }
            RefreshTip();
            RenderLayer();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || _pressed == Outside) return;
            _pressed = Outside;
            RenderLayer();
        }
        protected override void OnMouseDoubleClick(System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left && ButtonAt(e.X, e.Y) == Info) _app.ShowMain();
        }
        protected override void OnMouseWheel(System.Windows.Forms.MouseEventArgs e) => _vm.Volume += Math.Sign(e.Delta) * 5;
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct NativeSize { public int Width, Height; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct Blend { public byte Operation, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, IntPtr pos, ref NativeSize size, IntPtr source, ref NativePoint origin, uint key, ref Blend blend, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        public void RenderLayer() { if (IsDisposed || !IsHandleCreated || Width <= 0 || Height <= 0) return; using var bitmap = new System.Drawing.Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (var g = System.Drawing.Graphics.FromImage(bitmap)) Draw(g); var screen = GetDC(IntPtr.Zero); var dc = CreateCompatibleDC(screen); var dib = bitmap.GetHbitmap(DColor.FromArgb(0)); var previous = SelectObject(dc, dib); try { var size = new NativeSize { Width = Width, Height = Height }; var origin = new NativePoint(); var blend = new Blend { Alpha = 255, Format = 1 }; if (!UpdateLayeredWindow(Handle, screen, IntPtr.Zero, ref size, dc, ref origin, 0, ref blend, 2)) Store.Log("WARNING", "任务栏绘制失败 " + Marshal.GetLastWin32Error()); } finally { SelectObject(dc, previous); DeleteObject(dib); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen); } }
        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e) => Draw(e.Graphics);
        private void Draw(System.Drawing.Graphics g)
        {
            float scale = DpiScale; g.ScaleTransform(scale, scale); float h = Height / scale, width = Width / scale, buttons = ButtonStart; float cy = h / 2; bool dark = DarkTaskbar;
            var fg = dark ? DColor.FromArgb(239, 244, 252) : DColor.FromArgb(24, 37, 55); var muted = dark ? DColor.FromArgb(165, 180, 200) : DColor.FromArgb(103, 119, 141);
            g.Clear(DColor.FromArgb(1, 0, 0, 0)); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
            if (width < 176)
            {
                float d = Math.Min(h - 8, 28);
                if (_cover != null) g.DrawImage(_cover, (width-d)/2, cy-d/2, d, d);
                else
                {
                    using var font = NativeFonts.Create(18);
                    using var ink = new System.Drawing.SolidBrush(fg);
                    g.DrawString("♫",font,ink,width/2 - 11,cy - 12);
                }
                return;
            }
            // Reveal the transport from the right while the cover settles at the left.
            if (width < 220)
            {
                float t = (width-176)/44f;
                float left = Math.Min(Center(1) - 46, (1-t)*(width-28)/2 + 7*t);
                if (_cover != null) g.DrawImage(_cover, left, cy-14, 28, 28);
                DrawButton(g, 1, cy, dark);
                return;
            }
            var coverRect = new System.Drawing.RectangleF(7, cy - 14, 28, 28);
            if (_vm.Settings.TaskbarShowCover && _cover != null) { g.DrawImage(_cover, coverRect); }
            else if (_vm.Settings.TaskbarShowCover)
            {
                using var tile = new LinearGradientBrush(coverRect, DColor.FromArgb(46, 126, 170), DColor.FromArgb(64, 53, 145), 50f);
                g.FillRectangle(tile, coverRect);
                using var note = new System.Drawing.Font("Segoe UI", 20, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel);
                using var glyph = new GraphicsPath(); using var format = (System.Drawing.StringFormat)System.Drawing.StringFormat.GenericTypographic.Clone();
                glyph.AddString("♪", note.FontFamily, (int)note.Style, note.Size, new System.Drawing.PointF(0, 0), format);
                var bounds = glyph.GetBounds(); using var center = new Matrix(); center.Translate(coverRect.X + coverRect.Width / 2 - (bounds.X + bounds.Width / 2), coverRect.Y + coverRect.Height / 2 - (bounds.Y + bounds.Height / 2)); glyph.Transform(center);
                g.FillPath(System.Drawing.Brushes.White, glyph);
            }
            using var titleFont = NativeFonts.Create(12); using var artistFont = NativeFonts.Create(10); using var textBrush = new System.Drawing.SolidBrush(fg); using var mutedBrush = new System.Drawing.SolidBrush(muted); using var sf = new System.Drawing.StringFormat { Trimming = System.Drawing.StringTrimming.EllipsisCharacter, FormatFlags = System.Drawing.StringFormatFlags.NoWrap };
            float textStart = _vm.Settings.TaskbarShowCover ? 43 : 8; float textWidth = Math.Max(20, buttons - textStart - 7);
            g.DrawString(_vm.Current?.Title ?? "chilimusic", titleFont, textBrush, new System.Drawing.RectangleF(textStart, cy - (_vm.Settings.TaskbarShowArtist ? 15 : 9), textWidth, 18), sf); if (_vm.Settings.TaskbarShowArtist) g.DrawString(_vm.Current?.Artist ?? "选择音乐", artistFont, mutedBrush, new System.Drawing.RectangleF(textStart, cy + 2, textWidth, 15), sf);
            for (int index = 0; index < 4; index++) DrawButton(g, index, cy, dark);
            if (_vm.Duration > 0) { using var progress = new System.Drawing.Pen(ThemeProgressColor(dark), 1.5f); g.DrawLine(progress, 8, h - 2, 8 + (float)Math.Clamp(_vm.Position / _vm.Duration, 0, 1) * Math.Max(0, width - 8), h - 2); }
        }
        private void DrawButton(System.Drawing.Graphics g, int index, float cy, bool dark)
        {
            bool over = _hover == index;
            bool down = over && _pressed == index;
            float height = Math.Clamp(2 * cy - 8, 4, 32);
            var state = g.Save();
            g.TranslateTransform(Center(index), cy);
            // Leave the shell visible at rest. The layer's uniform 1/255 alpha
            // keeps the entire target clickable, including space around the ink.
            if (over)
            {
                float width = Math.Min(30, height + 2);
                using var tile = Rounded(new System.Drawing.RectangleF(-width / 2, -height / 2, width, height),
                    Math.Min(UiCorners.Radius, height / 3));
                using var face = new System.Drawing.SolidBrush(down ? DColor.FromArgb(187, 196, 209) : DColor.FromArgb(220, 225, 232));
                g.FillPath(face, tile);
            }
            float iconScale = Math.Min(1, height / 25);
            g.ScaleTransform(iconScale, iconScale);
            var ink = dark && !over ? DColor.FromArgb(239, 244, 252) : DColor.FromArgb(28, 38, 54);
            // GDI+ otherwise reduces shallow diagonals to hairlines at 96 DPI.
            using var pen = new System.Drawing.Pen(ink, Math.Max(1.5f, 1.75f / DpiScale))
            {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            };
            if (index is 0 or 2)
                Previous(g, pen, index == 0 ? -.2f : .2f, 0, index == 2);
            else if (index == 3)
            {
                g.ScaleTransform(.86f, .86f);
                Mode(g, pen, 0, 0, _vm.Settings.Mode);
            }
            else
            {
                using var mark = new System.Drawing.SolidBrush(ink);
                if (_vm.PlayGlyph == "▶")
                {
                    const float triangleWidth = 9.6f;
                    const float left = triangleWidth * ((float)CenteredGlyph.PlayShift - .5f);
                    g.FillPolygon(mark, new System.Drawing.PointF[] { new(left, -5.8f), new(left, 5.8f), new(left + triangleWidth, 0) });
                }
                else
                {
                    using var left = Rounded(new System.Drawing.RectangleF(-4.4f, -5.5f, 3, 11), .9f);
                    using var right = Rounded(new System.Drawing.RectangleF(1.4f, -5.5f, 3, 11), .9f);
                    g.FillPath(mark, left);
                    g.FillPath(mark, right);
                }
            }
            g.Restore(state);
        }
        protected virtual bool DarkTaskbar => TaskbarDark();
        private static bool TaskbarDark() { try { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return (int?)key?.GetValue("SystemUsesLightTheme") == 0; } catch { return Theme.IsDark; } }
        protected override void OnMouseMove(System.Windows.Forms.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hover = ButtonAt(e.X, e.Y);
            if (hover != _hover) { _hover = hover; RenderLayer(); }
            RefreshTip();
        }
        internal void RefreshTip()
        {
            if (_hover == Outside) return;
            string tip = _hover switch
            {
                3 => _vm.ModeText, 2 => "下一首", 1 => _vm.PlayGlyph == "▶" ? "播放" : "暂停",
                0 => "上一首", _ => $"{_vm.Title} · {_vm.Artist}"
            };
            if (tip == _lastTip) return;
            _lastTip = tip;
            _tips.SetToolTip(this, tip);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = Outside;
            RenderLayer();
        }
        private static void Mode(System.Drawing.Graphics g, System.Drawing.Pen pen, float x, float y, PlayMode mode)
        {
            if (mode == PlayMode.Sequential) { g.DrawLine(pen, x - 7, y, x + 7, y); g.DrawLines(pen, new System.Drawing.PointF[] { new(x + 3, y - 4), new(x + 7, y), new(x + 3, y + 4) }); }
            else if (mode == PlayMode.Shuffle) { g.DrawLines(pen, new System.Drawing.PointF[] { new(x - 7, y - 5), new(x - 4, y - 5), new(x + 4, y + 5), new(x + 7, y + 5) }); g.DrawLines(pen, new System.Drawing.PointF[] { new(x - 7, y + 5), new(x - 4, y + 5), new(x + 4, y - 5), new(x + 7, y - 5) }); g.DrawLines(pen, new System.Drawing.PointF[] { new(x + 4, y - 8), new(x + 7, y - 5), new(x + 4, y - 2) }); g.DrawLines(pen, new System.Drawing.PointF[] { new(x + 4, y + 2), new(x + 7, y + 5), new(x + 4, y + 8) }); }
            else { g.DrawArc(pen, x - 8, y - 6, 16, 12, 205, 145); g.DrawArc(pen, x - 8, y - 6, 16, 12, 25, 145); g.DrawLines(pen, new System.Drawing.PointF[] { new(x + 4, y - 8), new(x + 8, y - 4), new(x + 8, y - 9) }); g.DrawLines(pen, new System.Drawing.PointF[] { new(x - 4, y + 8), new(x - 8, y + 4), new(x - 8, y + 9) }); if (mode == PlayMode.RepeatOne) { g.DrawLines(pen, new System.Drawing.PointF[] { new(x - 1.5f, y - 1), new(x + .6f, y - 3), new(x + .6f, y + 3) }); } }
        }
        private static GraphicsPath Rounded(System.Drawing.RectangleF r, float radius) { var p = new GraphicsPath(); float d = radius * 2; p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p; }
        private static void Previous(System.Drawing.Graphics g, System.Drawing.Pen pen, float x, float y, bool next) { float sign = next ? -1 : 1; g.DrawLine(pen, x - 5 * sign, y - 5, x - 5 * sign, y + 5); g.DrawPolygon(pen, new[] { new System.Drawing.PointF(x - 3 * sign, y), new System.Drawing.PointF(x + 5 * sign, y - 5), new System.Drawing.PointF(x + 5 * sign, y + 5) }); }
        protected override void Dispose(bool disposing) { if (disposing) { _cover?.Dispose(); _tips.Dispose(); } base.Dispose(disposing); }
    }
}
