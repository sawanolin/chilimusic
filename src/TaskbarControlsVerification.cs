using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using ImageFormat = System.Drawing.Imaging.ImageFormat;

namespace ChiliMusic;

// Exercise the actual layered control without parenting a test window to Explorer.
// Route input to this child only. No system cursor, key or theme changes are needed.
internal static class TaskbarControlsVerification
{
    private sealed class Probe(IntPtr parent, App app) : TaskbarService.TaskbarControl(parent, app.Vm, app)
    {
        public bool Dark { get; set; }
        protected override bool DarkTaskbar => Dark;
        public int X(int button) => (int)Math.Round(Width - (3.5 - button) * 33 * DpiScale);
        private Forms.MouseEventArgs At(int button, Forms.MouseButtons key = Forms.MouseButtons.Left) =>
            new(key, 1, X(button), Height / 2, 0);
        public void EnterButton(int button) => OnMouseMove(At(button, Forms.MouseButtons.None));
        public void Press(int button) => OnMouseDown(At(button));
        public void Release(int button) => OnMouseUp(At(button));
        public void ReleaseOutside() => OnMouseUp(new(Forms.MouseButtons.Left, 1, Width + 4, -5, 0));
        public void ClickButton(int button) { EnterButton(button); Press(button); Release(button); }
        public void LeaveButtons() => OnMouseLeave(EventArgs.Empty);
        public void CancelPress() => OnMouseCaptureChanged(EventArgs.Empty);
        public void NativeClick(int button)
        {
            // Use this control's own WinForms message path. Never inject global input.
            var point = new IntPtr(X(button) | (Height / 2 << 16));
            var down = Forms.Message.Create(Handle, 0x201, new IntPtr(1), point);
            var up = Forms.Message.Create(Handle, 0x202, IntPtr.Zero, point);
            WndProc(ref down);
            WndProc(ref up);
        }
        public void Wheel(int delta) => OnMouseWheel(new(Forms.MouseButtons.None, 0, X(1), Height / 2, delta));
        public Drawing.Bitmap Frame()
        {
            var frame = new Drawing.Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using var graphics = Drawing.Graphics.FromImage(frame);
            using var paint = new Forms.PaintEventArgs(graphics, ClientRectangle);
            OnPaint(paint);
            return frame;
        }
    }

    // The interactive preview is only reachable in the separate demo profile.
    // Host the same native child window here as in the taskbar, at physical pixels.
    private sealed class PreviewWindow : Window
    {
        private readonly Forms.Panel _panel = new();
        private readonly ComboBox _palette = UiFactory.Combo(["浅色任务栏", "深色任务栏"]);
        private readonly ComboBox _scale = UiFactory.Combo(["100%", "125%", "150%", "175%", "200%"]);
        private Probe? _control;

        public PreviewWindow(MainWindow owner, App app)
        {
            Owner = owner;
            Title = "任务栏预览 · 独立体验版";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            ShowInTaskbar = false;
            var dpi = VisualTreeHelper.GetDpi(owner).DpiScaleX;
            Width = Math.Max(442, Math.Ceiling(632 / dpi) + 86);
            SetResourceReference(BackgroundProperty, "SurfaceBrush");
            SetResourceReference(FontFamilyProperty, "AppFont");
            var content = new StackPanel { Margin = new Thickness(18, 10, 18, 14) };
            var options = new StackPanel { Orientation = Orientation.Horizontal };
            _palette.SelectedIndex = Theme.IsDark ? 1 : 0;
            _scale.SelectedIndex = Math.Clamp((int)Math.Round((dpi - 1) * 4), 0, 4);
            _palette.Width = 156;
            _scale.Width = 108;
            _scale.Margin = new Thickness(12, 3, 0, 7);
            options.Children.Add(_palette);
            options.Children.Add(_scale);
            content.Children.Add(options);
            var host = new WindowsFormsHost { Child = _panel, Height = Math.Ceiling(80 / dpi) + 28 };
            content.Children.Add(host);
            content.Children.Add(UiFactory.Text("可以直接点击按键、滚轮调音量。这里的缩放和配色只影响预览。", 12));
            Content = content;
            void Refresh()
            {
                if (_control is not { IsDisposed: false } bar || !_panel.IsHandleCreated) return;
                bar.DpiScale = 1 + _scale.SelectedIndex * .25f;
                bar.Dark = _palette.SelectedIndex == 1;
                _panel.BackColor = bar.Dark ? Drawing.Color.FromArgb(32, 32, 32) : Drawing.Color.FromArgb(240, 242, 246);
                int w = (int)Math.Round(316 * bar.DpiScale), h = (int)Math.Round(40 * bar.DpiScale);
                bar.ShowAt(new((_panel.Width - w) / 2, (_panel.Height - h) / 2, w, h));
            }
            void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (_control is not { IsDisposed: false } bar) return;
                if (e.PropertyName == nameof(app.Vm.Cover)) bar.UpdateCover();
                if (e.PropertyName is "Title" or "Artist" or "Cover" or "PlayGlyph" or "Position" or "Duration" or "ModeText")
                {
                    bar.RefreshTip();
                    bar.RenderLayer();
                }
            }
            _panel.SizeChanged += (_, _) => Refresh();
            _scale.SelectionChanged += (_, _) => Refresh();
            _palette.SelectionChanged += (_, _) => Refresh();
            Loaded += (_, _) =>
            {
                _control = new Probe(_panel.Handle, app);
                app.Vm.PropertyChanged += Changed;
                Refresh();
            };
            Closed += (_, _) =>
            {
                app.Vm.PropertyChanged -= Changed;
                _control?.Dispose();
                host.Dispose();
            };
        }

        public async Task<bool> InspectAsync(PlayerViewModel vm, bool fresh)
        {
            if (_control == null || !_control.Visible) return false;
            for (int palette = 0; palette < 2; palette++)
            for (int scale = 0; scale < 5; scale++)
            {
                _palette.SelectedIndex = palette;
                _scale.SelectedIndex = scale;
                if (_control.Dark != (palette == 1) || _control.Width != 316 + 79 * scale ||
                    _control.Height != 40 + 10 * scale || !_panel.ClientRectangle.Contains(_control.Bounds)) return false;
            }
            if (!fresh) return true;
            int index = vm.Index;
            if (index <= 0 || index >= vm.Queue.Count - 1) return false;
            _control.NativeClick(1);
            for (int i = 0; i < 60 && !vm.IsProgressMoving; i++) await Task.Delay(40);
            if (!vm.IsProgressMoving || vm.PlayIcon != "\uE769") return false;
            _control.NativeClick(1);
            for (int i = 0; i < 60 && (!vm.Player.IsPaused || vm.IsProgressMoving); i++) await Task.Delay(40);
            return vm.Index == index && vm.Player.IsPaused && vm.PlayIcon == "\uE768";
        }
    }

    internal static Button AddPreviewButton(MainWindow main, App app)
    {
        PreviewWindow? preview = null;
        var button = UiFactory.Button("任务栏预览", () =>
        {
            if (preview != null) { preview.Activate(); return; }
            preview = new PreviewWindow(main, app);
            preview.Closed += (_, _) => preview = null;
            preview.Show();
        });
        button.FontSize = 12;
        button.Margin = new Thickness(0, 0, 4, 0);
        button.Height = 30;
        button.Padding = new Thickness(8, 0, 8, 0);
        main.TitleActions.Children.Insert(0, button);
        return button;
    }

    internal static async Task<bool> CheckPreviewAsync(Button button, PlayerViewModel vm, bool fresh)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(200);
        var preview = Application.Current.Windows.OfType<PreviewWindow>().Single();
        bool visible = await preview.InspectAsync(vm, fresh);
        preview.Close();
        return visible;
    }

    // On a transparent layer the alpha channel gives the actual glyph coverage.
    // This detects a lopsided mark even when its bounding rectangle is centered.
    private static (double X, double Y) InkCenter(Drawing.Bitmap frame, int index, float scale)
    {
        double cx = frame.Width - (3.5 - index) * 33 * scale, cy = frame.Height / 2d;
        double baseAlpha = frame.GetPixel((int)cx, (int)(cy - 10 * scale)).A;
        double weight = 0, dx = 0, dy = 0;
        for (int y = (int)(cy - 9 * scale); y < cy + 9 * scale; y++)
        for (int x = (int)(cx - 9 * scale); x < cx + 9 * scale; x++)
        {
            double px = (x + .5 - cx) / scale, py = (y + .5 - cy) / scale;
            if (px * px + py * py > 100) continue;
            double ink = Math.Max(0, frame.GetPixel(x, y).A - baseAlpha);
            weight += ink; dx += px * ink; dy += py * ink;
        }
        if (weight < 1000) throw new InvalidOperationException("播放图标缺失");
        return (Math.Round(dx / weight, 3), Math.Round(dy / weight, 3));
    }

    internal static async Task RunAsync(App app)
    {
        FeatureVerification.RequireIsolatedProfile();
        var vm = app.Vm;
        var passed = new List<string>();
        var measurements = new List<object>();
        void Check(bool value, string name)
        {
            if (!value) throw new InvalidOperationException(name);
            passed.Add(name);
        }
        async Task Until(Func<bool> ready)
        {
            for (int i = 0; i < 100 && !ready(); i++) await Task.Delay(40);
        }
        void CapturePlayer(FrameworkElement bar, string name)
        {
            bar.UpdateLayout();
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(bar);
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(bar), null, new Rect(bar.RenderSize));
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(bar.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(bar.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(Store.Root, name));
            encoder.Save(stream);
        }
        try
        {
            vm.Volume = 0;
            if (!vm.Settings.Mute) vm.ToggleMute();
            vm.Settings.NeteaseLyrics = false;
            vm.Settings.Mode = PlayMode.Sequential;
            var path = Path.Combine(Store.Root, "silence.wav");
            FeatureVerification.WriteWave(path, 75, 0);
            var tracks = new[] { "第一首", "海岸线", "第三首" }.Select((title, i) => new Track
                { Id = $"local:taskbar{i}", LocalPath = path, Title = title, Artist = "明川", Album = "海岸线", Duration = 75, Suffix = "wav" }).ToArray();
            vm.ReplaceQueue(tracks);
            await vm.PlayAsync(1);
            await Until(() => vm.IsProgressMoving);
            Check(vm.IsProgressMoving, "启动本地静音音频");
            vm.PausePlayback();
            await Until(() => vm.Player.IsPaused);
            vm.Cover = AppearanceVerification.Artwork(0, "海岸线");
            app.ShowMain();
            var main = Application.Current.Windows.OfType<MainWindow>().Single();
            using var host = new Forms.Form { ShowInTaskbar = false, FormBorderStyle = Forms.FormBorderStyle.None };
            using var control = new Probe(host.Handle, app);
            _ = control.Handle;
            bool states = true;
            bool balanced = true;
            foreach (bool dark in new[] { false, true })
            {
                string theme = dark ? "dark" : "light";
                Theme.Apply("sonora_" + theme);
                control.Dark = dark;
                await Task.Delay(100);
                CapturePlayer(main.MainPlayerBar.ControlRow, $"player-{theme}-play.png");
                foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f })
                {
                    control.DpiScale = scale;
                    control.Size = new((int)Math.Round(316 * scale), (int)Math.Round(40 * scale));
                    var image = Path.Combine(Store.Root, $"taskbar-{theme}-{scale * 100:0}.png");
                    using var sheet = new Drawing.Bitmap(control.Width, control.Height * 5);
                    using var graphics = Drawing.Graphics.FromImage(sheet);
                    graphics.Clear(dark ? Drawing.Color.FromArgb(32, 32, 32) : Drawing.Color.FromArgb(240, 242, 246));
                    Drawing.Bitmap Capture(int row)
                    {
                        var frame = control.Frame();
                        graphics.DrawImageUnscaled(frame, 0, row * control.Height);
                        return frame;
                    }
                    control.LeaveButtons();
                    using var normal = Capture(0);
                    control.EnterButton(0);
                    using var hover = Capture(1);
                    control.Press(0);
                    using var pressed = Capture(2);
                    control.ReleaseOutside();
                    control.LeaveButtons();
                    control.EnterButton(1);
                    control.Press(1);
                    using var playDown = Capture(3);
                    control.Release(1);
                    await Until(() => vm.IsProgressMoving);
                    Check(vm.IsProgressMoving, $"{theme} {scale * 100:0}% 单击播放");
                    control.LeaveButtons();
                    using var pause = Capture(4);
                    if (scale == 1.75f)
                    {
                        await Task.Delay(100);
                        CapturePlayer(main.MainPlayerBar.ControlRow, $"player-{theme}-pause.png");
                    }
                    control.ClickButton(1);
                    await Until(() => vm.Player.IsPaused);
                    Check(vm.Player.IsPaused && vm.Index == 1, $"{theme} {scale * 100:0}% 单击暂停，当前歌曲不变");
                    sheet.Save(image, ImageFormat.Png);
                    int Sample(Drawing.Bitmap frame, int index) => frame.GetPixel(control.X(index),
                        (int)(control.Height / 2 - 10 * scale)).ToArgb();
                    int idle = Sample(normal, 0), over = Sample(hover, 0), down = Sample(pressed, 0);
                    bool transparent = Enumerable.Range(0, 4).All(i =>
                        Drawing.Color.FromArgb(Sample(normal, i)).A <= 1 && Drawing.Color.FromArgb(Sample(pause, i)).A <= 1);
                    // A circle of the same width misses these four inner corners.
                    bool Square(Drawing.Bitmap frame, int i) =>
                        new[] { -1, 1 }.All(x => new[] { -1, 1 }.All(y =>
                            frame.GetPixel(control.X(i) + (int)(11 * x * scale),
                                control.Height / 2 + (int)(12 * y * scale)).A > 225));
                    bool square = !Square(pause, 1);
                    states &= transparent && idle != over && over != down && down != idle && Sample(normal, 1) != Sample(playDown, 1);
                    foreach (int button in Enumerable.Range(0, 4))
                    {
                        control.EnterButton(button);
                        using var overButton = control.Frame();
                        control.Press(button);
                        using var downButton = control.Frame();
                        states &= Sample(overButton, button) == over && Sample(downButton, button) == down;
                        square &= !Square(normal, button) && Square(overButton, button) && Square(downButton, button);
                        control.ReleaseOutside();
                    }
                    Check(square, $"{theme} {scale * 100:0}% 上一首、播放 / 暂停、下一首和模式常态透明，悬停和按下使用圆角方形");
                    var centers = new[] { InkCenter(normal, 0, scale), InkCenter(normal, 1, scale),
                        InkCenter(pause, 1, scale), InkCenter(normal, 2, scale) };
                    balanced &= centers.All(p => Math.Abs(p.X) < .85 && Math.Abs(p.Y) < .45) &&
                        Math.Abs(centers[0].X + centers[3].X) < .5 && Math.Abs(centers[2].X) < .45;
                    measurements.Add(new { theme, scale, transparent, square, idle = idle.ToString("X8"), over = over.ToString("X8"),
                        down = down.ToString("X8"), ink = centers.Select(p => new { p.X, p.Y }) });
                }
            }
            Store.Write("taskbar-states.json", measurements);
            control.DpiScale = 1.75f;
            foreach (int width in new[] { 240, 316, 480 })
            {
                control.Size = new((int)(width * control.DpiScale), 70);
                control.ClickButton(0);
                await Until(() => vm.Index == 0 && vm.IsProgressMoving);
                Check(vm.Index == 0 && vm.IsProgressMoving, $"宽度 {width} 上一首");
                control.ClickButton(2);
                await Until(() => vm.Index == 1 && vm.IsProgressMoving);
                Check(vm.Index == 1 && vm.IsProgressMoving, $"宽度 {width} 下一首");
                vm.PausePlayback();
                await Until(() => vm.Player.IsPaused);
                for (int i = 1; i <= 4; i++)
                {
                    control.ClickButton(3);
                    Check((int)vm.Settings.Mode == i % 4, $"宽度 {width} 模式 {vm.ModeText}");
                }
            }
            control.Wheel(120);
            Check(vm.Volume == 5 && vm.Settings.Mute, "滚轮调大音量保留静音");
            control.Wheel(-120);
            Check(vm.Volume == 0, "滚轮调低音量");
            Check(states, "明暗任务栏所有按钮常态无底色，悬停和按下可区分");
            Check(balanced, "逐像素核对播放、暂停及上一首和下一首的视觉重心与镜像对齐");
            control.Press(0); control.EnterButton(2); control.Release(2);
            control.Press(1); control.ReleaseOutside();
            control.Press(2); control.CancelPress(); control.Release(2);
            await Task.Delay(100);
            Check(vm.Index == 1 && vm.Player.IsPaused && vm.Settings.Mode == PlayMode.Sequential &&
                vm.Queue.SequenceEqual(tracks), "跨按钮或拖出后松手不触发其他操作");
            control.NativeClick(1);
            await Until(() => vm.IsProgressMoving);
            Check(vm.IsProgressMoving, "原生窗口消息播放");
            control.NativeClick(1);
            await Until(() => vm.Player.IsPaused);
            Check(vm.Player.IsPaused, "原生窗口消息暂停");
            // Only exercise shell slot placement on the separate test desktop.
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_TEST_PRIVATE_DESKTOP") == "1")
            {
                bool enabled = vm.Settings.TaskbarEnabled, bloom = vm.Settings.TaskbarBloom;
                try
                {
                    vm.Settings.TaskbarEnabled = vm.Settings.TaskbarBloom = true;
                    using var slot = new TaskbarService(vm, app);
                    var bounds = Forms.Screen.PrimaryScreen!.Bounds;
                    double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(main).DpiScaleX;
                    static IntPtr Pack(int x, int y) => new((x & 0xffff) | (y << 16));
                    foreach (int dip in new[] { 240, 316, 480 })
                    {
                        int width = (int)Math.Round(dip * dpi), height = (int)Math.Round(40 * dpi);
                        var origin = Pack(bounds.Right - width - 12, bounds.Bottom - height);
                        slot.SetSlot(origin, Pack(width, height));
                        var file = Path.Combine(Store.Root, $"taskbar-slot-{dip}.png");
                        slot.Capture(file);
                        using var frame = new Drawing.Bitmap(file);
                        Check(slot.Embedded && frame.Width == width && frame.Height == height &&
                            frame.GetPixel((int)(width - 82.5 * dpi), height / 2).A > 225,
                            $"独立桌面接收任务栏预留区域并绘制，宽度 {dip}");
                    }
                    slot.SetSlot(IntPtr.Zero, IntPtr.Zero);
                    Check(!slot.Embedded, "任务栏预留区域撤销后释放独立窗口");
                }
                finally { vm.Settings.TaskbarEnabled = enabled; vm.Settings.TaskbarBloom = bloom; }
            }
            var order = new PlaybackOrder();
            order.Reset(5); order.Record(3);
            Check(order.Previous() == 2 && order.Previous() == 1 && order.Next(1, PlayMode.Sequential, false) == 2 &&
                order.Next(2, PlayMode.Sequential, false) == 3, "从队列中途开始，连续上一首再下一首保持曲序");
            order.Reset(5); order.Record(0);
            Check(order.Previous(PlayMode.Sequential) == 0 && order.Previous(PlayMode.RepeatAll) == 4 &&
                order.Next(4, PlayMode.RepeatAll, false) == 0, "顺序播放与列表循环的首曲边界");
            Store.Write("taskbar-controls-report.json", new { Result = "PASS", Passed = passed });
        }
        catch (Exception error)
        {
            Store.Write("taskbar-controls-report.json", new { Result = "FAIL", error.Message, error.StackTrace, Passed = passed });
        }
        finally { app.Exit(); }
    }
}
