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
    private readonly PlayerViewModel _vm;
    private readonly TaskbarControl _control;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private long _slotTick;
    public bool Embedded => _slotTick != 0;

    internal void SetSlot(IntPtr origin, IntPtr size)
    {
        if (size == IntPtr.Zero) { if (Embedded) Dismiss(); return; }
        int x = (short)origin.ToInt64(), y = (short)(origin.ToInt64() >> 16);
        int w = (ushort)size.ToInt64(), h = (ushort)(size.ToInt64() >> 16);
        var monitor = System.Windows.Forms.Screen.FromPoint(new(x, y));
        if (!monitor.Primary && !_vm.Settings.TaskbarAllMonitors) return;
        if (h is < 20 or > 240 || w < 20 || w > 2400 || y + h > monitor.Bounds.Bottom + 1 ||
            y < monitor.Bounds.Bottom - h - 32 || x < monitor.Bounds.Left || x + w > monitor.Bounds.Right) return;
        _slotTick = Environment.TickCount64; // Heartbeat from the layout extension.
        if (GetDpiForMonitor(MonitorFromPoint(new System.Drawing.Point(x, y), 2), 0, out uint dpi, out _) == 0)
            _control.DpiScale = Math.Max(1, dpi / 96f);
        var bounds = new System.Drawing.Rectangle(x,y,w,h);
        _control.Opacity = Math.Clamp((w / _control.DpiScale - 55) / 100d, .1, 1);
        if (bounds != _control.Bounds)
        {
            _control.Bounds = bounds;
            _control.Invalidate();
        }
        if (!_control.Visible) _control.Show();
        _timer.Start();
    }

    public TaskbarService(PlayerViewModel vm, App app)
    {
        _vm = vm;
        _control = new(vm, app);
        _vm.PropertyChanged += Changed;
        _timer.Tick += CheckPointer;
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Cover") _control.UpdateCover();
        if (_control.Visible) _control.Invalidate();
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    private void CheckPointer(object? sender, EventArgs args)
    {
        if (Environment.TickCount64 - _slotTick > 420) Dismiss();
    }

    private void Dismiss() { _slotTick = 0; _timer.Stop(); _control.Hide(); }
    public void Refresh() { if (_control.Visible) Dismiss(); }
    internal void TestCoverClick() => _control.ClickCover();
    public object Diagnostics() => new { Embedded, _control.Visible, _control.Bounds };
    public object HitDiagnostics() => new { _control.Visible, _control.DpiScale };
    public void Capture(string path)
    {
        using var image = new System.Drawing.Bitmap(_control.Width, _control.Height);
        _control.DrawToBitmap(image, new(0, 0, image.Width, image.Height));
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
    public void CaptureDesktop(string path)
    {
        if (!_control.Visible) { Capture(path); return; }
        using var bitmap = new System.Drawing.Bitmap(_control.Width, _control.Height);
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        g.CopyFromScreen(_control.Location, System.Drawing.Point.Empty, _control.Size);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
    public void Dispose()
    {
        _timer.Stop();
        _vm.PropertyChanged -= Changed;
        _control.Dispose();
    }
    private sealed class TaskbarControl : System.Windows.Forms.Form
    {
        private readonly PlayerViewModel _vm; private readonly App _app; private System.Drawing.Bitmap? _cover; private readonly System.Windows.Forms.ToolTip _tips = new(); private string _lastTip = ""; private int _hover = -1;
        public float DpiScale { get; set; } = 1;
        private const float ButtonWidth = 33;
        private float _lightX;
        private float ButtonStart => Width / DpiScale - 4 * ButtonWidth;
        private float Center(int index) => ButtonStart + (index + .5f) * ButtonWidth;
        private int ButtonAt(int x) => Width / DpiScale < 220 || x / DpiScale < ButtonStart ? -1 : Math.Clamp((int)((x / DpiScale - ButtonStart) / ButtonWidth), 0, 3);
        public TaskbarControl(PlayerViewModel vm, App app) { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.None;
            StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            Size = new(vm.Settings.TaskbarWidth, 48);
            _vm = vm; _app = app; Text = "chilimusic任务栏播放器"; AccessibleName = "chilimusic任务栏播放器"; SetStyle(System.Windows.Forms.ControlStyles.UserPaint | System.Windows.Forms.ControlStyles.AllPaintingInWmPaint | System.Windows.Forms.ControlStyles.OptimizedDoubleBuffer, true); Cursor = System.Windows.Forms.Cursors.Hand; UpdateCover(); }
        protected override bool ShowWithoutActivation => true;
        protected override System.Windows.Forms.CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000080; return cp; }
        }
        public void UpdateCover() { _cover?.Dispose(); _cover = null; if (_vm.Cover is BitmapSource source) { double ratio = Math.Min(1, 64d / Math.Max(source.PixelWidth, source.PixelHeight)); var small = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(ratio, ratio)); small.Freeze(); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(small)); using var stream = new MemoryStream(); enc.Save(stream); stream.Position = 0; using var image = new System.Drawing.Bitmap(stream); _cover = new(image); } }
        internal void ClickCover() => OnMouseUp(new System.Windows.Forms.MouseEventArgs(System.Windows.Forms.MouseButtons.Left, 1, 12, 14, 0));
        protected override void OnMouseUp(System.Windows.Forms.MouseEventArgs e) { if (e.Button == System.Windows.Forms.MouseButtons.Right) { _app.ShowTrayMenu(); return; } if (e.Button != System.Windows.Forms.MouseButtons.Left) return; switch (ButtonAt(e.X)) { case 0: _vm.Run(_vm.PreviousAsync); break; case 1: _vm.Run(_vm.ToggleAsync); break; case 2: _vm.Run(() => _vm.NextAsync(false)); break; case 3: _vm.CycleMode(); break; default: _app.OpenFromTaskbar(); break; } }
        protected override void OnMouseDoubleClick(System.Windows.Forms.MouseEventArgs e) { if (e.Button == System.Windows.Forms.MouseButtons.Left && ButtonAt(e.X) < 0) _app.ShowMain(); }
        protected override void OnMouseWheel(System.Windows.Forms.MouseEventArgs e) => _vm.Volume += Math.Sign(e.Delta) * 5;
        private void RenderLayer() => Invalidate();
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 10 || Height < 10) return;
            using var outline = Rounded(new System.Drawing.RectangleF(0, 0, Width, Height), Math.Min(Width,Height) * .36f);
            Region = new System.Drawing.Region(outline);
        }
        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e) => Draw(e.Graphics);
        private void Draw(System.Drawing.Graphics g)
        {
            float scale = DpiScale; g.ScaleTransform(scale, scale); float h = Height / scale, width = Width / scale, buttons = ButtonStart; float cy = h / 2; bool dark = TaskbarDark();
            var fg = dark ? DColor.FromArgb(239, 244, 252) : DColor.FromArgb(24, 37, 55); var muted = dark ? DColor.FromArgb(165, 180, 200) : DColor.FromArgb(103, 119, 141);
            g.Clear(dark ? DColor.FromArgb(32,32,36) : DColor.FromArgb(245,248,252)); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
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
                float left = (1-t)*(width-28)/2 + 7*t;
                if (_cover != null) g.DrawImage(_cover, left, cy-14, 28, 28);
                using var tint = new System.Drawing.SolidBrush(DColor.FromArgb((int)(t*255),fg));
                using var icon = NativeFonts.Create(16);
                g.DrawString(_vm.PlayGlyph, icon, tint, Center(1)-8, cy-11);
                return;
            }
            if (_hover >= 0)
            {
                float x = Center(_hover);
                using var lens = Rounded(new System.Drawing.RectangleF(x-16,cy-16,32,32),15);
                using var light = new PathGradientBrush(lens)
                {
                    CenterPoint = new System.Drawing.PointF(x + Math.Clamp(_lightX-x,-12,12), cy-5),
                    CenterColor = DColor.FromArgb(dark ? 105 : 210, 143, 229, 246),
                    SurroundColors = [DColor.FromArgb(dark ? 40 : 65, 162, 151, 246)]
                };
                g.FillPath(light, lens);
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
            using var pen = new System.Drawing.Pen(fg, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round }; Previous(g, pen, Center(0), cy, false); Previous(g, pen, Center(2), cy, true);
            float play = Center(1);
            g.FillEllipse(textBrush, play - 12, cy - 12, 24, 24);
            using var mark = new System.Drawing.SolidBrush(dark ? DColor.FromArgb(24, 37, 55) : DColor.White);
            if (_vm.PlayGlyph == "▶")
                g.FillPolygon(mark, new System.Drawing.PointF[] { new(play - 4, cy - 5), new(play - 4, cy + 5), new(play + 4, cy) });
            else
                foreach (float offset in new[] { -2.8f, 2.8f })
                {
                    using var bar = Rounded(new System.Drawing.RectangleF(play + offset - 1.3f, cy - 5, 2.6f, 10), 1);
                    g.FillPath(mark, bar);
                }
            Mode(g, pen, Center(3), cy, _vm.Settings.Mode);
            if (_vm.Duration > 0) { using var progress = new System.Drawing.Pen(ThemeProgressColor(dark), 1.5f); g.DrawLine(progress, 8, h - 2, 8 + (float)Math.Clamp(_vm.Position / _vm.Duration, 0, 1) * Math.Max(0, width - 8), h - 2); }
        }
        private static bool TaskbarDark() { try { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return (int?)key?.GetValue("SystemUsesLightTheme") == 0; } catch { return Theme.IsDark; } }
        protected override void OnMouseMove(System.Windows.Forms.MouseEventArgs e) { base.OnMouseMove(e); int hover = ButtonAt(e.X); if (hover != _hover || hover >= 0 && Math.Abs(e.X / DpiScale - _lightX) > 1) { _lightX = e.X / DpiScale; _hover = hover; RenderLayer(); } string tip = hover switch { 3 => _vm.ModeText, 2 => "下一首", 1 => _vm.PlayGlyph == "▶" ? "播放" : "暂停", 0 => "上一首", _ => $"{_vm.Title} · {_vm.Artist}" }; if (tip != _lastTip) { _lastTip = tip; _tips.SetToolTip(this, tip); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; RenderLayer(); }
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
