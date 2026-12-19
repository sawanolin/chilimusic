using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using FontFamily = System.Windows.Media.FontFamily;

namespace ChiliMusic;

internal sealed class ImmersiveWindow : Window
{
    internal Popup QueuePopup { get; }
    internal ListBox QueueList { get; }
    internal LyricsView Lyrics { get; }
    internal Button StageSwitch { get; }
    internal PlaybackSeekSlider SeekSlider { get; }
    private IntPtr _slotHandle;
    internal void ConfigureSlot() => MainWindow.RegisterSlot(_slotHandle, ((App)Application.Current).Vm);
    private IntPtr SlotMessage(IntPtr hwnd, int message, IntPtr position, IntPtr size, ref bool handled)
    {
        if (message == 0x8413 && IsVisible)
        {
            handled = true;
            ((App)Application.Current).SetTaskbarSlot(position, size);
        }
        return IntPtr.Zero;
    }
    internal ImmersiveWindow(PlayerViewModel vm)
    {
        // The layout extension uses the native title to locate the visible playback host.
        Title = "chilimusic";
        SourceInitialized += (_, _) =>
        {
            _slotHandle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            System.Windows.Interop.HwndSource.FromHwnd(_slotHandle)?.AddHook(SlotMessage);
            ConfigureSlot();
        };
        Width = Math.Min(1100, SystemParameters.WorkArea.Width - 20); Height = Math.Min(760, SystemParameters.WorkArea.Height - 20); MinWidth = 860; MinHeight = 600;
        DataContext = vm; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; WindowStartupLocation = WindowStartupLocation.CenterScreen; ResizeMode = ResizeMode.CanResize;
        SetResourceReference(ForegroundProperty, "TextBrush"); SetResourceReference(FontFamilyProperty, "AppFont");
        WindowChrome.SetWindowChrome(this, new() { CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false });
        var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) }; frame.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush"); frame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var root = new Grid { ClipToBounds = true, Margin = new Thickness(1) }; frame.Child = root; Content = frame;
        var backdrop = new System.Windows.Controls.Image { Stretch = Stretch.UniformToFill, Opacity = .28, CacheMode = new BitmapCache(), Effect = new BlurEffect { Radius = 90, RenderingBias = RenderingBias.Performance }, IsHitTestVisible = false }; backdrop.SetBinding(System.Windows.Controls.Image.SourceProperty, new Binding("Cover")); root.Children.Add(backdrop);
        var shade = new Border { IsHitTestVisible = false }; shade.SetResourceReference(Border.BackgroundProperty, "BackgroundBrush"); root.Children.Add(shade);
        void UpdateTheme() => shade.Opacity = Theme.IsDark ? .58 : .78;
        Theme.Updated += UpdateTheme; UpdateTheme();
        var atmosphere = new CoverAtmosphere(); atmosphere.SetBinding(CoverAtmosphere.ArtworkProperty, new Binding("Cover")); root.Children.Add(atmosphere);
        var layout = new Grid(); layout.RowDefinitions.Add(new() { Height = new GridLength(44) }); layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); layout.RowDefinitions.Add(new() { Height = new GridLength(120) }); root.Children.Add(layout);
        var header = new Grid { Margin = new Thickness(16, 0, 10, 0) }; header.ColumnDefinitions.Add(new() { Width = new GridLength(130) }); header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); header.ColumnDefinitions.Add(new() { Width = new GridLength(130) }); layout.Children.Add(header);
        var back = new Button { Width = 78, Height = 34, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0), Margin = new Thickness(0), ToolTip = "返回音乐库 · Esc" }; back.SetResourceReference(StyleProperty, "IconButton"); back.ContentTemplate = null; back.SetResourceReference(FontFamilyProperty, "AppFont");
        var backLabel = new StackPanel { Orientation = Orientation.Horizontal }; backLabel.Children.Add(new CenteredGlyph { Text = "\uE76B", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 12, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }); backLabel.Children.Add(new TextBlock { Text = "返回", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }); back.Content = backLabel; back.Click += (_, _) => Close(); WindowChrome.SetIsHitTestVisibleInChrome(back, true); header.Children.Add(back);
        bool switchToWall = false;
        var modes = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        Grid.SetColumn(modes,1); header.Children.Add(modes);
        modes.Children.Add(new TextBlock { Text="唱片歌词", FontSize=13, FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center });
        StageSwitch = new Button { Content="专辑墙播放", ToolTip="专辑墙播放 · Ctrl+Shift+P", FontSize=13, Background=Brushes.Transparent,
            BorderThickness=new Thickness(0), Height=34, Padding=new Thickness(14,0,14,0), Margin=new Thickness(8,0,0,0) };
        StageSwitch.SetResourceReference(ForegroundProperty,"MutedBrush");
        WindowChrome.SetIsHitTestVisibleInChrome(StageSwitch,true);
        void OpenStage() { switchToWall=true; Close(); }
        StageSwitch.Click+=(_,_)=>OpenStage();
        modes.Children.Add(StageSwitch);
        PreviewKeyDown+=(_,e)=>
        {
            if (e.Key != Key.P || Keyboard.Modifiers != (ModifierKeys.Control|ModifierKeys.Shift)) return;
            e.Handled=true; if (!e.IsRepeat) OpenStage();
        };
        var caption = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(caption, 2); header.Children.Add(caption);
        foreach (var button in new[] { MakeIcon("\uE921", "最小化", () => WindowState = WindowState.Minimized, 36, 12), MakeIcon("\uE922", "最大化 / 还原", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, 36, 12), MakeIcon("\uE8BB", "关闭播放页", Close, 36, 13) }) { WindowChrome.SetIsHitTestVisibleInChrome(button, true); caption.Children.Add(button); }
        var content = new Grid { Margin = new Thickness(42, 18, 42, 4) }; content.ColumnDefinitions.Add(new() { Width = new GridLength(.43, GridUnitType.Star) }); content.ColumnDefinitions.Add(new() { Width = new GridLength(.57, GridUnitType.Star) }); Grid.SetRow(content, 1); layout.Children.Add(content);
        var record = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 42, 0) };
        var art = new Grid { Width = 360, Height = 360 }; var note = new CenteredGlyph { Text = "♪", FontSize = 100, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); art.Children.Add(note);
        var image = new Border(); var brush = new ImageBrush { Stretch = Stretch.UniformToFill }; BindingOperations.SetBinding(brush, ImageBrush.ImageSourceProperty, new Binding("Cover") { Source = vm }); image.Background = brush; art.Children.Add(image);
        var sleeve = new Grid { Width = 454, Height = 360 };
        var disc = new Image { Source = Vinyl(), Width = 350, Height = 350, HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false };
        var slide = new TranslateTransform(vm.IsProgressMoving ? 0 : -68, 0);
        disc.RenderTransform = slide;
        void PlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(vm.IsProgressMoving)) return;
            var destination = vm.IsProgressMoving ? 0 : -68;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(destination,
                TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 380 : 0))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        vm.PropertyChanged += PlaybackChanged;
        Closed += (_, _) => vm.PropertyChanged -= PlaybackChanged;
        sleeve.Children.Add(disc);
        var jacket = new Border { Width = 360, Height = 360, Child = art, HorizontalAlignment = HorizontalAlignment.Left,
            Effect = new DropShadowEffect { ShadowDepth = 9, Direction = 305, BlurRadius = 26, Opacity = .36 } };
        jacket.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        sleeve.Children.Add(jacket);
        var artwork = new Viewbox { Child = sleeve, HorizontalAlignment = HorizontalAlignment.Center };
        record.Children.Add(artwork);
        var title = new TextBlock { TextAlignment = TextAlignment.Center, FontSize = 27, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 7), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 78 }; title.SetBinding(TextBlock.TextProperty, new Binding("Title")); title.SetBinding(ToolTipProperty, new Binding("Title")); record.Children.Add(title);
        var artist = new TextBlock { TextAlignment = TextAlignment.Center, FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 5) }; artist.SetBinding(TextBlock.TextProperty, new Binding("Artist")); record.Children.Add(artist);
        var album = new TextBlock { TextAlignment = TextAlignment.Center, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis }; album.SetBinding(TextBlock.TextProperty, new Binding("Album")); album.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); record.Children.Add(album);
        void Link(TextBlock label, bool showArtist)
        {
            label.Cursor = System.Windows.Input.Cursors.Hand;
            label.ToolTip = showArtist ? "查看歌手" : "查看专辑";
            label.MouseEnter += (_,_) => label.TextDecorations = TextDecorations.Underline;
            label.MouseLeave += (_,_) => label.TextDecorations = null;
            label.MouseLeftButtonUp += (_,e) =>
            {
                if (vm.Current is not Track song || string.IsNullOrWhiteSpace(label.Text)) return;
                e.Handled = true;
                Close();
                Application.Current.Windows.OfType<MainWindow>().FirstOrDefault()?.FollowSong(song,showArtist);
            };
        }
        Link(artist,true);
        Link(album,false);
        var format = new TextBlock { FontSize = 10 }; format.SetBinding(TextBlock.TextProperty, new Binding("Current.Format")); var badge = new Border { Child = format, Background = new SolidColorBrush(Color.FromArgb(52,255,255,255)), CornerRadius = new CornerRadius(12), Padding = new Thickness(7, 3, 7, 3), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) }; badge.SetBinding(ToolTipProperty, new Binding("AudioInfo")); record.Children.Add(badge); content.Children.Add(record);
        void FitArtwork() { double size = Math.Clamp(Math.Min(record.ActualWidth / 1.26, content.ActualHeight - 174), 120, 360);
            artwork.Width = size * 1.26; artwork.Height = size; }
        content.SizeChanged += (_, _) => FitArtwork(); record.SizeChanged += (_, _) => FitArtwork();
        var words = new Grid(); words.RowDefinitions.Add(new() { Height = GridLength.Auto }); words.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); var tools = new LyricsToolbar(vm, true) { HorizontalAlignment = HorizontalAlignment.Right }; words.Children.Add(tools); Lyrics = new LyricsView(vm, true); Grid.SetRow(Lyrics, 1); words.Children.Add(Lyrics); Grid.SetColumn(words, 1); content.Children.Add(words);
        var footer = new Grid { Margin = new Thickness(40, 8, 40, 14) }; footer.RowDefinitions.Add(new() { Height = new GridLength(32) }); footer.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); Grid.SetRow(footer, 2); layout.Children.Add(footer);
        var progress = new Grid(); progress.RowDefinitions.Add(new() { Height = new GridLength(16) }); progress.RowDefinitions.Add(new() { Height = new GridLength(16) }); footer.Children.Add(progress);
        SeekSlider = new PlaybackSeekSlider { ToolTip = "播放进度", VerticalAlignment = VerticalAlignment.Center }; progress.Children.Add(SeekSlider);
        var elapsed = Time("PositionText", HorizontalAlignment.Left); var duration = Time("DurationText", HorizontalAlignment.Right); Grid.SetRow(elapsed, 1); Grid.SetRow(duration, 1); progress.Children.Add(elapsed); progress.Children.Add(duration);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; var previous = MakeIcon("\uE892", "上一首", null, 42, 24); previous.Command = vm.PreviousCommand; previous.Margin = new Thickness(0, 0, 12, 0); controls.Children.Add(previous);
        var play = MakeIcon("", "播放 / 暂停", null, 62, 29); play.Command = vm.ToggleCommand; play.SetBinding(ContentProperty, new Binding("PlayIcon")); play.SetResourceReference(StyleProperty, "CirclePlay"); controls.Children.Add(play);
        var next = MakeIcon("\uE893", "下一首", null, 42, 24); next.Command = vm.NextCommand; next.Margin = new Thickness(12, 0, 0, 0); controls.Children.Add(next); var dock = new Border { Child = controls, CornerRadius = new(36), Padding = new(14,3,14,3),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        dock.SetResourceReference(Border.BackgroundProperty, "PrismPane");
        Grid.SetRow(dock, 1); footer.Children.Add(dock);
        var mode = MakeIcon("", "切换播放模式", null, 36, 20); mode.Command = vm.ModeCommand; mode.SetBinding(ContentProperty, new Binding("ModeIcon")); mode.SetBinding(ToolTipProperty, new Binding("ModeText")); mode.Margin = new Thickness(0, 0, 12, 0); controls.Children.Insert(0, mode);
        var favorite = MakeIcon("", "收藏 / 取消收藏", null, 36, 24); favorite.FontFamily = new FontFamily("Segoe UI Symbol"); favorite.Command = vm.FavoriteCommand; favorite.SetBinding(ContentProperty, new Binding("FavoriteGlyph")); favorite.SetResourceReference(ForegroundProperty, "AccentBrush"); favorite.Margin = new Thickness(12, 0, 0, 0); controls.Children.Add(favorite);
        var notice = new System.Windows.Controls.ToolTip { PlacementTarget = favorite, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        var expiry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        expiry.Tick += (_, _) => { expiry.Stop(); notice.IsOpen = false; };
        void Feedback(string message)
        {
            if (!IsVisible) return;
            notice.Content = message; notice.IsOpen = true;
            expiry.Stop(); expiry.Start();
        }
        vm.FavoriteFeedback += Feedback;
        Closed += (_, _) => { expiry.Stop(); notice.IsOpen = false; vm.FavoriteFeedback -= Feedback; };
        var utilities = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right }; var mute = MakeIcon("\uE767", "静音", null, 36, 21); mute.Command = vm.MuteCommand; utilities.Children.Add(mute); var volume = new Slider { Minimum = 0, Maximum = 100, Width = 78, Margin = new Thickness(5, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "音量" }; volume.SetBinding(RangeBase.ValueProperty, new Binding("Volume") { Mode = BindingMode.TwoWay }); utilities.Children.Add(volume);
        var queue = MakeIcon("\uE8F1", "播放队列", null, 40, 22); utilities.Children.Add(queue); Grid.SetRow(utilities, 1); footer.Children.Add(utilities);
        QueueList = new ListBox { ItemsSource = vm.Queue, ItemTemplate = (DataTemplate)Application.Current.Resources["TrackTemplate"], BorderThickness = new Thickness(0), Height = 280, Background = Brushes.Transparent }; QueueList.SetResourceReference(FontFamilyProperty, "AppFont"); QueueList.SetResourceReference(ForegroundProperty, "TextBrush");
        var queueBody = new Grid(); queueBody.RowDefinitions.Add(new() { Height = GridLength.Auto }); queueBody.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); var queueHeading = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 12) }; queueHeading.SetBinding(TextBlock.TextProperty, new Binding("Queue.Count") { Source = vm, StringFormat = "播放队列 · {0}" }); queueBody.Children.Add(queueHeading);
        var queueContent = UiFactory.ListWithEmptyState(QueueList, "队列为空", "添加歌曲后会显示在这里。"); Grid.SetRow(queueContent, 1); queueBody.Children.Add(queueContent);
        var popupSurface = new Border { Child = queueBody, Width = 330, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 12) }; popupSurface.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); popupSurface.SetResourceReference(Border.BorderBrushProperty, "BorderBrush"); popupSurface.SetResourceReference(TextElement.FontFamilyProperty, "AppFont"); popupSurface.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        QueuePopup = new Popup { Child = popupSurface, PlacementTarget = queue, Placement = PlacementMode.Top, AllowsTransparency = true, StaysOpen = false }; queue.Click += (_, _) => QueuePopup.IsOpen = !QueuePopup.IsOpen; QueuePopup.Opened += (_, _) => { QueueList.SelectedItem = vm.Current; if (vm.Current != null) QueueList.ScrollIntoView(vm.Current); };
        void PlaySelected() { int index = QueueList.SelectedIndex; if (index >= 0) vm.Run(() => vm.PlayAsync(index)); }
        QueueList.MouseDoubleClick += (_, _) => PlaySelected(); QueueList.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { QueuePopup.IsOpen = false; e.Handled = true; } else if (e.Key == Key.Enter) { PlaySelected(); e.Handled = true; } };
        WindowAppearance.Attach(this); PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (QueuePopup.IsOpen) QueuePopup.IsOpen = false; else Close(); e.Handled = true; } };
        Closed += (_, _) => { QueuePopup.IsOpen = false; Theme.Updated -= UpdateTheme; var app = (App)Application.Current; if (!app.Exiting) { if (switchToWall) app.ShowStage(); else app.ShowMain(); } };
    }
    private static DrawingImage Vinyl()
    {
        // Alternating groove density and two narrow highlights suggest reflected light.
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var center = new Point(175, 175);
            var sheen = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(.32, 1) };
            foreach (var (offset, value) in new (double, byte)[] { (0, 8), (.18, 22), (.27, 57), (.32, 25), (.48, 7), (.67, 15), (.76, 48), (.81, 30), (1, 7) })
                sheen.GradientStops.Add(new(Color.FromRgb(value, (byte)(value + 2), (byte)(value + 6)), offset));
            dc.DrawEllipse(sheen, new System.Windows.Media.Pen(new SolidColorBrush(Color.FromArgb(80, 175, 190, 209)), 1.2), center, 174, 174);
            var groove = new System.Windows.Media.Pen(new SolidColorBrush(Color.FromArgb(43, 176, 184, 204)), .7);
            for (int radius = 65; radius < 173; radius += 2)
                if (radius % 26 > 3) dc.DrawEllipse(null, groove, center, radius, radius);
            dc.DrawEllipse(null, groove, center, 171, 171);
        }
        var vinyl = new DrawingImage(drawing); vinyl.Freeze(); return vinyl;
    }

    private static Button MakeIcon(string glyph, string tip, Action? action, double size, double font)
    {
        var button = new Button { Content = glyph, ToolTip = tip, Width = size, Height = size, Padding = new Thickness(0), Margin = new Thickness(0), FontSize = font }; button.SetResourceReference(StyleProperty, "IconButton"); if (action != null) button.Click += (_, _) => action(); return button;
    }
    private static TextBlock Time(string binding, HorizontalAlignment alignment) { var text = new TextBlock { FontSize = 11, HorizontalAlignment = alignment, VerticalAlignment = VerticalAlignment.Center }; text.SetBinding(TextBlock.TextProperty, new Binding(binding)); text.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); return text; }
}
