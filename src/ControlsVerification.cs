using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ChiliMusic;

// Runs inside WPF with a disposable library. Hit testing and routed events do not
// inject mouse or keyboard input into the user's desktop.
internal static class ControlsVerification
{
    private static async Task<(string Album, string Root, string Folder)> CreateLibraryAsync(PlayerViewModel vm, bool preview = false)
    {
        await vm.LocalLibrary.InitializeAsync();
        string album = preview ? "海岸线" : "海岸线 · 录音室特别版（长标题 _ A › B）";
        var demo = Path.Combine(Store.Root, "演示音频");
        if (Directory.Exists(demo)) demo += "-" + Guid.NewGuid().ToString("N");
        string root = Path.Combine(demo, "音乐资料", "按地区分类", "现场与录音室", "明川");
        string folder = Path.Combine(root, "海岸线");
        Directory.CreateDirectory(folder);
        static string Cover(string path, int index, string title)
        {
            var artwork = new PngBitmapEncoder();
            artwork.Frames.Add(BitmapFrame.Create(AppearanceVerification.Artwork(index, title)));
            using var stream = File.Create(path);
            artwork.Save(stream);
            return path;
        }
        string cover = Cover(Path.Combine(folder, "cover.png"), 0, "海岸线");
        var files = new List<string>();
        for (int i = 1; i <= 14; i++)
        {
            var file = Path.Combine(folder, i + ".wav");
            FeatureVerification.WriteWave(file, i == 1 ? 80 : 5 + i, 0);
            TagEditorWindow.Write(file, new Dictionary<string, string>
            {
                ["标题"] = $"潮汐 {i:00}", ["专辑"] = album, ["歌手"] = "明川",
                ["曲目号"] = i.ToString(), ["年份"] = "2026"
            }, cover);
            files.Add(file);
        }
        await File.WriteAllTextAsync(Path.ChangeExtension(files[0], ".lrc"), "[00:00]序曲\n[00:20]海风经过码头\n[00:42]等候船只归来");
        string altair = Path.Combine(demo, "Altair.wav");
        FeatureVerification.WriteWave(altair, 23, 0);
        TagEditorWindow.Write(altair, new Dictionary<string, string>
        {
            ["标题"] = "Altair", ["歌手"] = "MindaRyn", ["专辑"] = "Altair"
        }, preview ? Cover(Path.Combine(demo, "Altair.png"), 1, "Altair") : null);
        files.Add(altair);
        if (preview)
        {
            // Additional sleeves make switching tracks and browsing the cover wall
            // visible in the interactive sample. All media stays in the demo profile.
            (string Album, string Artist, string[] Titles)[] records =
            [
                ("归航", "远川", ["港湾", "船灯", "岛屿", "回声", "清晨"]),
                ("松间", "林荫", ["光斑", "鸟鸣", "小径", "山雾"]),
                ("日落之前", "明川", ["旧信", "慢车", "橙色天际", "灯火"]),
                ("星图", "雨季", ["北斗", "夏夜", "望远镜", "星海"])
            ];
            for (int i = 0; i < records.Length; i++)
            {
                var (record, artist, titles) = records[i];
                string dir = Directory.CreateDirectory(Path.Combine(demo, record)).FullName;
                var sleeve = Cover(Path.Combine(dir, "cover.png"), i + 2, record);
                for (int j = 0; j < titles.Length; j++)
                {
                    string file = Path.Combine(dir, titles[j] + ".wav");
                    FeatureVerification.WriteWave(file, 12 + i + j, 0);
                    TagEditorWindow.Write(file, new Dictionary<string, string>
                    {
                        ["标题"] = titles[j], ["专辑"] = record, ["歌手"] = artist, ["曲目号"] = (j + 1).ToString()
                    }, sleeve);
                    files.Add(file);
                }
            }
        }
        await vm.LocalLibrary.ImportAsync(files);
        return (album, root, folder);
    }

    internal static async Task OpenPreviewAsync(App app, bool check)
    {
        FeatureVerification.RequireIsolatedProfile();
        var vm = app.Vm;
        await vm.LocalLibrary.InitializeAsync();
        bool fresh = !vm.LocalLibrary.Snapshot.Any();
        if (fresh)
        {
            await CreateLibraryAsync(vm, preview: true);
            // Put the paused selection between two different covers so Previous
            // and Next are both usable immediately.
            vm.ReplaceQueue(vm.LocalLibrary.Snapshot.OrderBy(t => t.TrackNumber)
                .ThenBy(t => t.Album == "海岸线" ? 1 : 0).ThenBy(t => t.Album, StringComparer.Ordinal).ToArray());
            vm.Volume = 32;
        }
        app.ShowMain();
        var main = Application.Current.Windows.OfType<MainWindow>().Single();
        main.Title = "chilimusic · 独立体验版";
        var previewButton = TaskbarControlsVerification.AddPreviewButton(main, app);
        if (fresh && vm.Queue.Count > 0)
        {
            // All generated files contain silence. Start paused with a visible current row.
            var first = vm.Queue.First(t => t.Title == "潮汐 01");
            await vm.PlayAsync(vm.Queue.IndexOf(first));
            for (int i = 0; i < 50 && !vm.IsProgressMoving; i++) await Task.Delay(60);
            vm.Seek(26);
            vm.PausePlayback();
        }
        if (!check) return;
        await Task.Delay(500);
        main.UpdateLayout();
        UiVerification.Capture(main, Path.Combine(Store.Root, "preview.png"));
        bool restored = vm.Duration > 79 && Math.Abs(vm.Position - 26) < 1 && vm.Cover != null && !vm.IsProgressMoving;
        if (!fresh && Environment.GetEnvironmentVariable("CHILIMUSIC_TEST_RESUME") == "1")
        {
            vm.Seek(34);
            restored &= !vm.IsProgressMoving && vm.Position == 34;
            await vm.ToggleAsync();
            for (int i = 0; i < 60 && (!vm.IsProgressMoving || vm.Player.Position < 33.9); i++) await Task.Delay(50);
            restored &= vm.IsProgressMoving && Math.Abs(vm.Player.Position - 34) < 1;
            vm.PausePlayback();
            vm.Seek(26);
            await Task.Delay(150);
        }
        bool taskbar = await TaskbarControlsVerification.CheckPreviewAsync(previewButton, vm, fresh);
        await vm.BrowseAsync("所有歌曲");
        await Task.Delay(650);
        main.UpdateLayout();
        int art = UiVerification.FindAll<TrackArtwork>(main.BrowseSurface).Count(a => a.IsVisible && a.Background is ImageBrush);
        UiVerification.Capture(main, Path.Combine(Store.Root, "tracks.png"));
        bool detailed = vm.Settings.DetailedTracks;
        vm.Settings.DetailedTracks = false;
        await vm.BrowseAsync("最近添加");
        await vm.BrowseAsync("所有歌曲");
        await Task.Delay(500);
        main.UpdateLayout();
        int simpleArt = UiVerification.FindAll<TrackArtwork>(main.TracksList).Count(a => a.IsVisible && a.Background is ImageBrush);
        UiVerification.Capture(main, Path.Combine(Store.Root, "simple.png"));
        vm.Settings.DetailedTracks = detailed;
        var lyrics = new DesktopLyricsWindow(vm);
        lyrics.Show();
        await Task.Delay(150);
        UiVerification.Capture(lyrics, Path.Combine(Store.Root, "lyrics-idle.png"));
        lyrics.RaiseEvent(new System.Windows.Input.MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
        lyrics.UpdateLayout();
        UiVerification.Capture(lyrics, Path.Combine(Store.Root, "lyrics-edit.png"));
        lyrics.Close();
        await vm.BrowseAsync("专辑");
        bool themes = await CheckThemePreviewAsync(main, vm);
        bool ok = simpleArt > 0 && art > 0 && restored && taskbar && themes && vm.Queue.Count == 32 && vm.Settings.Mute && vm.Library.Count == 6 &&
            vm.LocalLibrary.Snapshot.Any(t => t.Title == "Altair" && t.Artist == "MindaRyn") && !vm.IsProgressMoving;
        Store.Write("preview-report.json", new { Result = ok ? "PASS" : "FAIL", Albums = vm.Library.Count,
            SimpleCovers = simpleArt, RowCovers = art, Songs = vm.LocalLibrary.Snapshot.Count(), Queue = vm.Queue.Count, vm.Settings.Mute, vm.IsProgressMoving,
            vm.Position, vm.Duration, Cover = vm.Cover != null, Restored = restored, TaskbarPreview = taskbar, ThemePreview = themes });
        app.Exit();
    }

    private static async Task<bool> CheckThemePreviewAsync(MainWindow main, PlayerViewModel vm)
    {
        var cover = vm.Cover;
        var original = Theme.Current;
        var settings = new SettingsWindow(vm) { Owner = main };
        settings.Show();
        settings.ThemeBox.SelectedValue = ThemeCatalog.FollowCover;
        settings.GradientSlider.Value = 0;
        await Task.Delay(200);
        bool flat = Theme.FollowsCover && Theme.GradientStrength == 0 && settings.FollowHint.IsVisible;
        vm.Cover = AppearanceVerification.Artwork(0, "海岸线");
        var blue = Theme.Current;
        vm.Cover = null;
        bool stable = Theme.Current == blue;
        vm.Cover = AppearanceVerification.Artwork(1, "日落");
        bool switched = blue.Background != Theme.Current.Background && blue.Accent != Theme.Current.Accent;
        settings.GradientSlider.Value = 100;
        await Task.Delay(220);
        UiVerification.Capture(settings, Path.Combine(Store.Root, "theme-settings.png"));
        bool strong = Theme.GradientStrength == 100;
        bool smooth = await CheckCoverFadeAsync(main, vm);
        vm.Cover = null;
        await Task.Delay(460);
        bool fallback = Theme.FollowsCover && Theme.PlayingPalette.Primary == null;
        vm.Cover = cover;
        settings.Close();
        bool cancelled = Theme.Current == original && Theme.GradientStrength == vm.Settings.GradientStrength;
        bool neutral = UiVerification.FindAll<Border>(main.SourceBox).Any(b => b.Name == "ComboBorder" &&
            b is not GlassSurface && b.Background is SolidColorBrush { Color.A: 0 });
        var save = new SettingsWindow(vm) { Owner = main };
        save.Show();
        save.ThemeBox.SelectedValue = ThemeCatalog.FollowCover;
        save.GradientSlider.Value = 31;
        save.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var stored = Store.Read("config.json", new AppSettings());
        bool persisted = !save.IsVisible && Theme.FollowsCover && Theme.GradientStrength == 31 &&
            stored.Theme == ThemeCatalog.FollowCover && stored.GradientStrength == 31;
        bool ok = flat && strong && stable && switched && smooth && fallback && cancelled && neutral && persisted;
        Store.Write("theme-report.json", new { Result = ok ? "PASS" : "FAIL", flat, strong, stable, switched, smooth, fallback, cancelled, neutral, persisted });
        return ok;
    }

    private static async Task<bool> CheckCoverFadeAsync(MainWindow main, PlayerViewModel vm)
    {
        if (!Theme.CanAnimate) return true;
        static System.Windows.Media.Color Accent() => ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).Color;
        int[] Sample()
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(main.GlassBase), null, new Rect(0, 0, 20, 20));
            var bmp = new RenderTargetBitmap(20, 20, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            byte[] pixel = new byte[4];
            bmp.CopyPixels(new Int32Rect(3, 2, 1, 1), pixel, 4, 0);
            var accent = Accent();
            return [pixel[2], pixel[1], pixel[0], pixel[3], accent.R, accent.G, accent.B];
        }
        await Task.Delay(Theme.FadeDuration);
        var start = Sample();
        vm.Cover = AppearanceVerification.Artwork(0, "海岸线");
        await Task.Delay(385);
        var middle = Sample();
        bool midFade = ((SolidColorBrush)Application.Current.Resources["AccentBrush"]).HasAnimatedProperties;
        var before = Accent();
        vm.Cover = AppearanceVerification.Artwork(4, "再切一首");
        var after = Accent();
        bool continuous = (before.R, before.G, before.B) == (after.R, after.G, after.B);
        await Task.Delay(65);
        var resumed = Sample();
        continuous &= Enumerable.Range(0, 7).All(i => Math.Abs(middle[i] - resumed[i]) < 15);
        await Task.Delay(Theme.FadeDuration + TimeSpan.FromMilliseconds(160));
        var end = Sample();
        var brush = (SolidColorBrush)Application.Current.Resources["AccentBrush"];
        bool settled = !brush.HasAnimatedProperties && brush.Color != before;
        Store.Write("fade-samples.json", new { start, middle, before = before.ToString(), after = after.ToString(), resumed, end, continuous, settled });
        return continuous && settled && midFade && !start.Take(3).SequenceEqual(middle.Take(3)) &&
            !start.Skip(4).SequenceEqual(middle.Skip(4)) && Math.Abs(start[3] - middle[3]) <= 1;
    }

    internal static async Task RunAsync(App app)
    {
        FeatureVerification.RequireIsolatedProfile();
        var vm = app.Vm;
        var passed = new List<string>();
        int icons = 0, buttons = 0;
        double worstOffset = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            passed.Add(message);
        }

        try
        {
            vm.Volume = 0;
            vm.Settings.NeteaseLyrics = false;
            app.ShowMain();
            var main = Application.Current.Windows.OfType<MainWindow>().Single();
            async Task Settle()
            {
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                await Task.Delay(55);
                main.UpdateLayout();
            }
            bool Hit(FrameworkElement target, double horizontal = .5)
            {
                if (PresentationSource.FromVisual(target)?.RootVisual is not UIElement window) return false;
                window.UpdateLayout();
                if (!target.IsVisible || !target.IsEnabled) return false;
                var center = target.TranslatePoint(new Point(target.ActualWidth * horizontal, target.ActualHeight / 2), window);
                var hit = window.InputHitTest(center) as DependencyObject;
                while (hit != null && hit != target)
                    hit = hit is FrameworkContentElement text ? text.Parent : VisualTreeHelper.GetParent(hit);
                return hit == target;
            }
            async Task Click(Button button)
            {
                if (!Hit(button)) throw new InvalidOperationException($"按钮不可点击 {button.Name} {button.ToolTip}");
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                button.Command?.Execute(button.CommandParameter);
                await Settle();
            }
            Button Navigation(string name) => main.NavigationStack.Children.OfType<Button>().Single(b => Equals(b.Content, name));
            Button Crumb(string label) => main.Breadcrumbs.Children.OfType<Button>()
                .Single(b => b.Tag is BrowseCrumb c && c.Label == label);
            async Task ViewCommand(string name)
            {
                var button = UiVerification.FindAll<Button>(main.BrowseSurface).Single(b => Equals(b.ToolTip, "列表与队列视图"));
                await Click(button);
                var menu = PresentationSource.CurrentSources.OfType<PresentationSource>().Where(s => s.RootVisual != null)
                    .SelectMany(s => UiVerification.FindAll<ContextMenu>(s.RootVisual))
                    .Single(m => m.IsOpen && m.PlacementTarget == button);
                var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, name));
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                menu.IsOpen = false;
                await Settle();
            }
            async Task Open(LibraryItem item)
            {
                main.LibraryList.ScrollIntoView(item);
                await Settle();
                var row = (ListBoxItem)main.LibraryList.ItemContainerGenerator.ContainerFromItem(item);
                main.LibraryList.SelectedItem = item;
                foreach (var action in new[] { Mouse.PreviewMouseDownEvent, Mouse.MouseUpEvent })
                    row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = action });
                await Settle();
                Check(vm.BrowseItem?.Id == item.Id, "打开 " + item.DisplayTitle);
            }
            void Inspect(Window window)
            {
                window.UpdateLayout();
                var visible = UiVerification.FindAll<Button>(window).Where(b => b.IsVisible && b.Tag is not Track).ToArray();
                foreach (var b in visible)
                {
                    var rect = b.TransformToAncestor(window).TransformBounds(new Rect(b.RenderSize));
                    if (rect.IsEmpty || rect.Top < -1 || rect.Bottom > window.ActualHeight + 1 ||
                        rect.Left < -1 || rect.Right > window.ActualWidth + 1)
                        throw new InvalidOperationException($"按钮越界 {window.Title} {b.Name} {b.ToolTip} {rect}");
                    if (b.Background is not SolidColorBrush { Color.A: 0 })
                        throw new InvalidOperationException($"常态按钮底色未清除或缺少透明点击区域 {b.Name} {b.ToolTip}");
                    buttons++;
                    if (b.Content is not string { Length: 1 } || b.ContentTemplate == null) continue;
                    var glyph = UiVerification.FindAll<CenteredGlyph>(b).SingleOrDefault();
                    if (glyph == null) continue;
                    var ink = VisualTreeHelper.GetDrawing(glyph)?.Bounds ?? Rect.Empty;
                    if (ink.IsEmpty) throw new InvalidOperationException($"缺少图标 {b.Name} {b.ToolTip}");
                    var bounds = glyph.TransformToAncestor(b).TransformBounds(ink);
                    double opticalX = glyph.Text == "\uE768" ? bounds.Width * CenteredGlyph.PlayShift : 0;
                    double error = Math.Max(Math.Abs(bounds.Left + bounds.Width / 2 - b.ActualWidth / 2 - opticalX),
                        Math.Abs(bounds.Top + bounds.Height / 2 - b.ActualHeight / 2));
                    if (error > .75) throw new InvalidOperationException($"图标偏移 {b.Name} {b.ToolTip} {error:F2}");
                    worstOffset = Math.Max(worstOffset, error);
                    icons++;
                }
            }

            var (album, root, folder) = await CreateLibraryAsync(vm);
            await Click(main.StageSwitch);
            UiVerification.Capture(main, Path.Combine(Store.Root, "wall-empty.png"));
            Check(Hit(main.StageVolume) && Hit(main.StageMute), "空队列进入专辑墙也可预调音量和静音");
            await Click(UiVerification.FindAll<Button>(main.Stage).Single(b => Equals(b.Content, "返回曲库")));
            var measurements = new List<object>();
            bool positioned = true;
            var work = SystemParameters.WorkArea;
            async Task MeasureFilter(string step)
            {
                await Settle();
                var target = main.FilterButton;
                if (step.EndsWith("打开")) await Click(target);
                if (!main.FilterPopup.IsOpen) throw new InvalidOperationException(step + "时筛选弹层意外关闭");
                var popup = (FrameworkElement)main.FilterPopup.Child;
                var start = target.PointToScreen(new Point());
                var end = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
                var from = popup.PointToScreen(new Point());
                var to = popup.PointToScreen(new Point(popup.ActualWidth, popup.ActualHeight));
                var area = System.Windows.Forms.Screen.FromPoint(new((int)start.X, (int)start.Y)).WorkingArea;
                var scale = VisualTreeHelper.GetDpi(target).DpiScaleY;
                bool inside = from.X >= area.Left - 1 && to.X <= area.Right + 1 && from.Y >= area.Top - 1 && to.Y <= area.Bottom + 1;
                double expectedLeft = Math.Clamp(end.X - to.X + from.X, area.Left, area.Right - to.X + from.X);
                bool anchored = Math.Abs(from.X - expectedLeft) < 2 &&
                    (Math.Abs(from.Y - end.Y - 6 * scale) < 2 || Math.Abs(start.Y - to.Y - 6 * scale) < 2);
                measurements.Add(new { step, vm.Section, vm.BrowseQuery, scale, Window = main.PointToScreen(new Point()).ToString(),
                    Button = new Rect(start, end).ToString(), Popup = new Rect(from, to).ToString(), Screen = area.ToString(), inside, anchored });
                positioned &= inside && anchored;
                Store.Write("filter-placement.json", measurements);
            }
            main.WindowState = WindowState.Normal;
            main.Left = work.Left + 64; main.Top = work.Top + 38;
            main.Width = 1000; main.Height = 630;
            await Click(Navigation("专辑"));
            await MeasureFilter("专辑打开");
            var filter = (FrameworkElement)main.FilterPopup.Child;
            UiVerification.Capture(filter, Path.Combine(Store.Root, "filter-albums.png"));
            UiVerification.Capture(main, Path.Combine(Store.Root, "filter-albums-window.png"), filter);
            Check(System.Windows.Documents.TextElement.GetFontFamily(main.FilterFields).Source == main.FontFamily.Source &&
                main.ArtistFilterBox.FontFamily.Source == main.FontFamily.Source, "筛选面板使用正文字体，避免继承图标字体");
            main.ArtistFilterBox.Text = "MindaRyn"; await Settle();
            Check(main.LibraryList.Items.Count == 1 && main.ResetFilterButton.IsEnabled, "在专辑列表按歌手过滤");
            await Click(main.ResetFilterButton);
            Check(main.LibraryList.Items.Count == 2 && main.ArtistFilterBox.Text == "" && !main.ResetFilterButton.IsEnabled,
                "弹层内重置恢复完整列表");
            main.FormatBox.SelectedValue = "MP3"; await Settle();
            Check(main.LibraryList.Items.Count == 0, "专辑列表按收录歌曲格式筛选");
            main.FormatBox.SelectedValue = "WAV"; await Settle();
            Check(main.LibraryList.Items.Count == 2, "切换到匹配的格式恢复专辑");
            await Click(main.ResetFilterButton);
            main.Left += 100; main.Top += 50; await MeasureFilter("保持展开移动");
            main.Width = 900; main.Height = 610; await MeasureFilter("保持展开缩小");
            main.Left = work.Left; main.Top = work.Top; await MeasureFilter("左上角");
            main.WindowState = WindowState.Maximized; await MeasureFilter("最大化");
            main.WindowState = WindowState.Normal; await MeasureFilter("还原窗口");
            await Click(main.FilterButton);
            Check(!main.FilterPopup.IsOpen, "再次单击漏斗收起筛选");
            main.SearchBox.Text = "Altair";
            await Task.Delay(500); await Settle();
            await MeasureFilter("搜索打开");
            UiVerification.Capture(filter, Path.Combine(Store.Root, "filter-search.png"));
            UiVerification.Capture(main, Path.Combine(Store.Root, "filter-search-window.png"), filter);
            main.FormatBox.Focus();
            main.FormatBox.IsDropDownOpen = true;
            await Settle();
            Check(main.FormatBox.IsDropDownOpen && main.FilterPopup.IsOpen, "弹层内可展开格式列表");
            main.FormatBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(filter), Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Settle();
            Check(main.FilterPopup.IsOpen, "下拉列表展开时按 Esc 保留外层筛选");
            main.FormatBox.IsDropDownOpen = false;
            main.FormatBox.SelectedValue = "MP3"; await Settle();
            Check(main.TracksList.Items.Count == 0 && main.FilterButton.ToolTip.ToString()!.Contains("1 项"), "格式筛选生效且漏斗提示已启用条件数");
            await Click(main.ResetFilterButton);
            Check(main.TracksList.Items.Count == 1 && main.FormatBox.SelectedValue?.ToString() == "全部格式", "重置格式筛选恢复 Altair");
            main.Width = 1050; main.Height = 670;
            main.Left = work.Right - main.Width; main.Top = work.Bottom - main.Height; await MeasureFilter("右下角");
            main.Top = work.Bottom - 360; await MeasureFilter("下边缘向上展开");
            main.Top = work.Top + 18;
            main.Left = work.Left + 14 - main.FilterButton.TranslatePoint(new Point(), main).X;
            await MeasureFilter("漏斗紧靠左边缘");
            main.Left = work.Right - 10 - main.FilterButton.TranslatePoint(new Point(main.FilterButton.ActualWidth, 0), main).X;
            await MeasureFilter("漏斗紧靠右边缘");
            main.ArtistFilterBox.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(filter), Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            await Settle();
            Check(!main.FilterPopup.IsOpen, "Esc 关闭筛选");
            main.Left = work.Left + 20;
            await MeasureFilter("移动后重新打开");
            main.SearchBox.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            await Settle();
            Check(!main.FilterPopup.IsOpen, "单击外部关闭筛选");
            Check(positioned, "专辑及搜索筛选弹层跟随窗口与按钮，贴边时自动避让");
            main.Left = work.Left + 20; main.Top = work.Top + 20;
            await Settle();
            var link = UiVerification.FindAll<TextBlock>(main.BrowseSurface)
                .First(t => t.IsVisible && Equals(t.Tag, "artist") && t.Text == "MindaRyn");
            link.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            await Settle();
            Check(vm.BrowseItem?.Kind == "local-artist" && vm.BrowsePath().Select(c => c.Label)
                .SequenceEqual(new[] { "本地音乐", "搜索“Altair”", "歌手", "MindaRyn" }), "从 Altair 搜索结果点击 MindaRyn，路径显示歌手");
            Check(Navigation("歌手").FontWeight == FontWeights.SemiBold && Navigation("专辑").FontWeight == FontWeights.Normal,
                "搜索进入歌手详情时侧栏不保留专辑高亮");
            UiVerification.Capture(main, Path.Combine(Store.Root, "minda-artist.png"));
            await Click(Crumb("歌手"));
            Check(vm.Section == "歌手" && vm.Library.Any(i => i.Title == "MindaRyn"), "歌手层级打开歌手列表");
            await Click(main.FilterButton);
            main.ArtistFilterBox.Text = "mindaryn"; await Settle();
            Check(main.LibraryList.Items.Count == 1 && ((LibraryItem)main.LibraryList.Items[0]).Title == "MindaRyn",
                "按歌手名筛选歌手列表，不依赖歌曲数量副标题");
            await Click(main.ResetFilterButton);
            var scope = UiVerification.FindAll<ComboBox>(main.FilterFields).Single(box => Equals(box.ToolTip, "搜索范围"));
            scope.SetCurrentValue(ComboBox.SelectedItemProperty, "本地音乐"); await Settle();
            Check(vm.SearchScope == "本地音乐", "在歌手列表切换搜索范围");
            await Click(main.FilterButton);
            await Click(main.BackButton);
            await Click(Crumb("搜索“Altair”"));
            Check(main.SearchBox.Text == "Altair" && vm.IsSearch && vm.Results.Any(t => t.Title == "Altair"), "返回 Altair 搜索结果");
            Check(vm.SearchScope == "当前来源" && Equals(scope.SelectedItem, vm.SearchScope), "恢复搜索结果时同步恢复当时的搜索范围");
            main.SearchBox.Clear(); await Settle();
            main.Width = 1200; main.Height = 800; await Settle();
            await Click(Navigation("专辑"));
            Check(vm.Section == "专辑" && Equals(main.LocalViewBox.SelectedItem, "专辑"), "侧栏和分类同步");
            var record = vm.Library.Single(i => i.Title == album);
            await Open(record);
            Check(main.Breadcrumbs.Children.OfType<Button>().Count() == 3 && vm.Results.Count == 14, "专辑名中的分隔符不会拆成多级");
            await Click(main.PlayListButton);
            for (int i = 0; i < 75 && (!vm.IsProgressMoving || vm.LyricLines.Count == 0); i++) await Task.Delay(80);
            Check(vm.IsProgressMoving && vm.Queue.Count == 14 && vm.Current == vm.Results[0], "列表按钮启动本地播放");
            await Click(main.PlayListButton);
            Check(vm.Player.IsPaused, "列表按钮暂停");
            vm.Seek(26);
            await Settle();
            Check(vm.Position > 25 && PlaybackSeekSlider.PreviewAt(vm,26)[2] == "海风经过码头", "暂停定位和同步歌词预览");
            var originalQueue = vm.Queue.ToArray();
            var libraryVolume = UiVerification.FindAll<VolumeSlider>(main.PlaybackUtilities).Single();
            var libraryMute = UiVerification.FindAll<Button>(main.PlaybackUtilities).Single(b => b.Command == vm.MuteCommand);
            var initialVolume = vm.Volume;
            var initialMute = vm.Settings.Mute;
            void Adjust(VolumeSlider slider, double value)
            {
                var peer = new System.Windows.Automation.Peers.SliderAutomationPeer(slider);
                ((System.Windows.Automation.Provider.IRangeValueProvider)peer).SetValue(value);
            }
            async Task Wheel(VolumeSlider slider, int delta)
            {
                slider.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                    { RoutedEvent = Mouse.PreviewMouseWheelEvent });
                await Settle();
            }
            Adjust(libraryVolume, 32);
            if (vm.Settings.Mute) await Click(libraryMute);
            await Click(main.StageSwitch);
            Check(main.StageVolume.Value == 32 && main.StageVolumeValue.Text == "32%" &&
                Equals(main.StageMute.ToolTip, "静音"), "专辑墙继承曲库音量和静音状态");
            Adjust(main.StageVolume, 57);
            await Wheel(main.StageVolume, 120);
            Check(vm.Volume == 62 && libraryVolume.Value == 62 && main.StageVolumeValue.Text == "62%" &&
                Math.Abs(vm.Player.Volume - 62) < .01, "专辑墙调整滑块与滚轮同步主界面和播放引擎");
            foreach (var (width, height) in new[] { (900, 610), (1000, 630), (1200, 800), (1440, 900) })
            {
                main.Width = width; main.Height = height; await Settle();
                Rect Position(FrameworkElement e) => e.TransformToAncestor(main.StageFooter).TransformBounds(new Rect(e.RenderSize));
                var row = Position(main.StagePlayerBar.ControlRow);
                var volumePanel = Position(main.StageVolumePanel);
                var seats = Position(main.StageSeats);
                Check(row.Left > volumePanel.Right && row.Right < seats.Left &&
                    Math.Abs(row.Left + row.Width / 2 - main.StageFooter.ActualWidth / 2) <= 1 &&
                    Math.Abs(row.Top + row.Height / 2 - volumePanel.Top - volumePanel.Height / 2) <= 1 &&
                    Hit(main.StageMute) && Hit(main.StageVolume, .05) && Hit(main.StageVolume) && Hit(main.StageVolume, .95) &&
                    main.StagePlayerBar.ControlRow.Children.OfType<Button>().All(b => Hit(b)) &&
                    main.StageSeats.Children.OfType<Button>().All(b => Hit(b)) && Hit(main.StagePlayerBar.SeekSlider),
                    $"专辑墙 {width}×{height} 音量、播放、进度及听音位置各自可点且对齐");
                UiVerification.Capture(main, Path.Combine(Store.Root, $"wall-{width}.png"));
            }
            await Click(main.StageMute);
            Check(vm.Settings.Mute && vm.Player.Get("mute") == "yes" && Equals(libraryMute.Content, main.StageMute.Content) &&
                Equals(main.StageMute.ToolTip, "取消静音"), "专辑墙静音同步引擎、图标和提示");
            await Click(UiVerification.FindAll<Button>(main.Stage).Single(b => Equals(b.Content, "唱片歌词")));
            var lyrics = Application.Current.Windows.OfType<ImmersiveWindow>().Single();
            var lyricsSlider = UiVerification.FindAll<VolumeSlider>(lyrics).Single(s => s.IsVisible);
            var lyricsMute = UiVerification.FindAll<Button>(lyrics).Single(b => b.Command == vm.MuteCommand);
            Check(Hit(lyricsSlider) && lyricsSlider.Value == 62 && Equals(lyricsMute.ToolTip, "取消静音"), "唱片歌词保持专辑墙音量和静音");
            Adjust(lyricsSlider, 43);
            await Wheel(lyricsSlider, -120);
            Check(vm.Settings.Mute && vm.Volume == 38, "静音中调节音量不意外出声");
            await Click(lyricsMute);
            await Click(lyrics.StageSwitch);
            Check(main.Stage.IsVisible && !vm.Settings.Mute && main.StageVolume.Value == 38 &&
                Equals(main.StageMute.ToolTip, "静音") && libraryVolume.Value == 38, "唱片歌词取消静音后返回专辑墙同步");
            Adjust(main.StageVolume, 99); await Wheel(main.StageVolume, 120);
            Check(vm.Volume == 100 && main.StageVolumeValue.Text == "100%", "音量上限为 100%");
            Adjust(main.StageVolume, 1); await Wheel(main.StageVolume, -120);
            Check(vm.Volume == 0 && main.StageVolumeValue.Text == "0%", "音量下限为 0%");
            if (vm.Settings.Mute != initialMute) await Click(main.StageMute);
            Adjust(main.StageVolume, initialVolume);
            await Click(UiVerification.FindAll<Button>(main.Stage).Single(b => Equals(b.Content, "返回曲库")));
            main.Width = 1200; main.Height = 800; await Settle();
            Check(vm.Player.IsPaused && vm.Queue.SequenceEqual(originalQueue) && vm.Index == 0 && Math.Abs(vm.Position - 26) < 1 &&
                vm.Volume == initialVolume && vm.Settings.Mute == initialMute, "切换界面未改变播放进度、暂停及队列，并恢复测试配置");
            var selected = vm.Results[6];
            main.TracksList.SelectedItem = selected;
            var scroll = UiVerification.FindAll<ScrollViewer>(main.TracksList).First();
            scroll.ScrollToBottom(); await Settle();
            Check(scroll.VerticalOffset > 0, "详情列表可滚动");
            await Click(Crumb(album));
            Check(scroll.VerticalOffset == 0 && main.TracksList.SelectedItem == selected, "点击当前层回到页首且保留选中行");
            await Click(Crumb("专辑"));
            Check(ReferenceEquals(record, main.LibraryList.SelectedItem) && vm.CanGoForward, "上级保留卡片和前进历史");
            await Click(main.ForwardButton);
            Check(vm.BrowseItem == record && main.TracksList.SelectedItem == selected, "前进恢复当前详情和选中歌曲");
            Check(vm.Player.IsPaused && vm.Position > 25 && vm.Queue.SequenceEqual(originalQueue), "浏览不改变队列、暂停状态或进度");

            main.SearchBox.Text = "明川";
            await Task.Delay(500); await Settle();
            await Click(main.SearchTabs.Children.OfType<Button>().Single(b => Equals(b.Content, "歌手")));
            var artist = vm.Library.Single(i => i.Title == "明川" && i.Kind == "local-artist");
            await Open(artist);
            main.FollowSong(vm.Results.First(t => t.Album == album), false); await Settle();
            Check(vm.BrowsePath().Select(c => c.Label).SequenceEqual(new[] { "本地音乐", "搜索“明川”", "歌手", "明川", album }), "搜索、歌手、专辑层级正确");
            await Click(Crumb("搜索“明川”"));
            Check(vm.SearchCategory == "歌手" && main.SearchBox.Text == "明川" && main.LibraryList.SelectedItem == artist, "跨级返回恢复搜索词、分类和选中项");
            await Click(main.ForwardButton);
            Check(vm.BrowseItem == artist, "前进保留跳过的歌手层级");
            await Click(main.ForwardButton);
            Check(vm.BrowseItem?.Title == album, "连续前进到原专辑");
            await Click(Crumb("本地音乐"));
            Check(vm.BrowseItem == null && vm.Section == "本地音乐" && main.SearchBox.Text == "", "来源按钮返回曲库");
            main.LocalViewBox.SelectedItem = "文件夹"; await Settle();
            var directory = vm.Library.Single(i => i.Title == folder);
            await Open(directory);
            Check(vm.BrowsePath().Any(c => c.Label == "文件夹") && vm.BrowsePath().Last().Label == "海岸线", "目录名称与路径分段正确");
            main.Width = 1000; main.Height = 630; await Settle();
            UiVerification.Capture(main, Path.Combine(Store.Root, "folder-path.png"));
            var more = main.Breadcrumbs.Children.OfType<Button>().Single(b => b.ContextMenu != null);
            await Click(more);
            Check(more.ContextMenu!.IsOpen && more.ContextMenu.Items.Count > 0, "长路径折叠菜单可打开");
            var hidden = more.ContextMenu.Items.OfType<MenuItem>().Last();
            var expected = (string)hidden.Header;
            hidden.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            more.ContextMenu.IsOpen = false; await Settle();
            Check(vm.BrowsePath().Last().Label == expected && vm.Library.Count > 0, "折叠层级可访问且只列已入库子目录");
            await Click(main.BackButton);
            Check(vm.BrowseItem == directory, "从父目录返回原文件夹");
            main.HeroArtist.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            await Settle();
            Check(vm.BrowseItem?.Title == root, "目录标题下的上一级也可点击");
            await Click(main.BackButton);
            await Click(Crumb("明川"));
            Check(vm.BrowseItem?.Title == root && vm.Library.Any(i => i.Title == folder), "点击父目录后能进入下级");
            await Open(vm.Library.Single(i => i.Title == folder));
            await Click(Crumb("本地音乐"));
            main.LocalViewBox.SelectedItem = "流派"; await Settle();
            await Open(vm.Library.Single(i => i.Title == "未知流派"));
            Check(vm.Results.Contains(originalQueue[0]), "未知流派能列出没有流派标签的歌曲");
            await Click(Crumb("流派"));
            Check(vm.LocalView == "流派" && vm.BrowseItem == null, "分类返回不误跳到专辑");
            await Click(Navigation("所有歌曲"));
            await Settle();
            UiVerification.Capture(main, Path.Combine(Store.Root, "songs.png"));
            var details = UiVerification.FindAll<ListView>(main.BrowseSurface).Single(l => l.IsVisible);
            var view = (GridView)details.View;
            var title = view.Columns.Single(c => Equals(((GridViewColumnHeader)c.Header).Tag, "Title"));
            double narrow = title.Width;
            main.Width = 1200; await Settle();
            Check(title.Width > narrow && details.ActualWidth - view.Columns.Sum(c => c.Width) is >= 15 and < 25 &&
                UiVerification.FindAll<ScrollViewer>(details).First().ScrollableWidth < 1, "详细列表随可用空间展开，默认无需水平滚动");
            details.SelectedItem = selected;
            UiVerification.FindAll<ScrollViewer>(details).First().ScrollToVerticalOffset(4);
            await Settle();
            await ViewCommand("切换简洁列表");
            Check(main.TracksList.IsVisible && main.TracksList.SelectedItem == selected &&
                UiVerification.FindAll<ScrollViewer>(main.TracksList).First().VerticalOffset > 0, "切到简洁列表保留歌曲选择和浏览位置");
            await ViewCommand("切换详细列表");
            Check(details.IsVisible && details.SelectedItem == selected && UiVerification.FindAll<ScrollViewer>(details).First().VerticalOffset > 0,
                "切回详细列表保留歌曲选择和浏览位置");
            title.Width = 182;
            main.Width = 1000; await Settle();
            Check(title.Width == 182, "窗口缩放保留手动列宽");

            await vm.SetMobileOutputAsync(true);
            vm.ReplaceQueue([originalQueue[0],originalQueue[2],originalQueue[0]]);
            await vm.PlayAsync(2); vm.UpdateMobilePosition(15); await Settle();
            var search = UiVerification.FindAll<TextBox>(main.QueueBorder).Single(b => Equals(b.ToolTip, "搜索歌曲或歌手"));
            search.Text = "潮汐 01"; await Settle();
            Check(main.QueueList.Items.Count == 2 && (int)main.QueueList.Tag == 1 &&
                CollectionViewSource.GetDefaultView(vm.Queue).Cast<Track>().Count() == 3, "重复项仅标记当前行，搜索不影响其他窗口");
            var transport = UiVerification.FindAll<Button>(main.QueueList).Single(b => b.IsVisible && b.Name == "PlayingMark");
            await Click(transport);
            Check(!vm.MobilePlaying && vm.Index == 2 && Equals(transport.Content, "\uE768"), "点击搜索结果的当前封面暂停，重复歌曲不跳行");
            await Click(transport);
            Check(vm.MobilePlaying && vm.Index == 2 && Equals(transport.Content, "\uE769"), "封面恢复播放并切换为暂停图标");
            search.Text = "曲库中没有这个名字"; await Settle();
            Check(main.QueueEmptyText.IsVisible && main.QueueEmptyText.Text.Contains("匹配"), "队列无匹配提示");
            await Click(UiVerification.FindAll<Button>(main.QueueBorder).Single(b => Equals(b.ToolTip, "清空队列搜索")));
            Check(main.QueueList.Items.Count == 3 && search.Text == "", "一键清除队列搜索");
            await Click(main.QueueFollowButton);
            Check(main.QueueList.SelectedIndex == 2, "定位到同一首歌的正确队列位置");
            var entries = Enumerable.Range(0, 32).Select(i => originalQueue[i % originalQueue.Length]).ToArray();
            vm.ReplaceQueue(entries);
            await vm.PlayAsync(30); vm.UpdateMobilePosition(5); vm.PausePlayback();
            search.Text = "潮汐 03"; await Settle();
            Check(main.QueueList.Items.Count == 3 && (int)main.QueueList.Tag == 2, "32 首队列能搜索并标出第三次出现的当前歌曲");
            UiVerification.Capture(main, Path.Combine(Store.Root, "queue-matches.png"));
            search.Text = "没有匹配的歌"; await Settle();
            Check(main.QueueList.Items.Count == 0 && main.QueueEmptyText.IsVisible && main.QueueEmptyText.Text.Contains("匹配") &&
                vm.Queue.Count == 32, "32 首队列搜索无结果时区别于空队列");
            UiVerification.Capture(main, Path.Combine(Store.Root, "queue-no-match.png"));
            await Click(main.QueueFollowButton);
            Check(search.Text.Length == 0 && main.QueueList.SelectedIndex == 30 && vm.Queue.SequenceEqual(entries) &&
                !vm.MobilePlaying && vm.Position == 5, "定位当前曲目清除搜索并保留 32 首队列、暂停状态和进度");
            var located = main.QueueList.ItemContainerGenerator.ContainerFromIndex(30) as ListBoxItem;
            Check(located != null && located.IsSelected && Hit(UiVerification.FindAll<Button>(located)
                .Single(b => b.Name == "PlayingMark")), "定位当前曲目后，第三次出现的同名歌曲和播放键在可视范围内");
            var volume = UiVerification.FindAll<Button>(main.PlaybackUtilities).Single(b => b.Command == vm.MuteCommand);
            string before = (string)volume.Content;
            await Click(volume);
            Check(!Equals(volume.Content, before) && Equals(volume.ToolTip, vm.MuteText), "静音图标和操作提示同步");
            await Click(volume);
            await Click(main.ShuffleListButton);
            Check(vm.IsShuffle && vm.Current != null && vm.Queue.Count == main.TracksList.Items.Count, "随机播放保留当前列表范围");
            await Click(main.StageSwitch);
            Check(main.StageActive && main.Stage.IsVisible, "从播放栏进入专辑墙");
            UiVerification.Capture(main, Path.Combine(Store.Root, "wall-playing.png"));
            await Click(UiVerification.FindAll<Button>(main.Stage).Single(b => Equals(b.Content, "返回曲库")));
            Check(!main.StageActive && main.LibraryShell.IsVisible, "返回曲库保留队列");
            await Click(Navigation("专辑"));
            await Open(vm.Library.Single(i => i.Title == album));
            foreach (string theme in new[] { "sonora_light", "sonora_dark" })
            {
                Theme.Apply(theme);
                foreach (var (width, height) in new[] { (900,610), (1000,610), (1160,660), (1200,800) })
                {
                    main.Width = width; main.Height = height; await Settle();
                    Inspect(main);
                    UiVerification.Capture(main, Path.Combine(Store.Root, $"controls-{theme}-{width}.png"));
                }
                app.ShowMini(); await Settle();
                var mini = Application.Current.Windows.OfType<MiniPlayerWindow>().First();
                Inspect(mini);
                mini.Hide();
            }
            Check(icons > 60, "检查图标实际绘制范围、播放三角视觉偏移与其他图标中心");
            Store.Write("controls-report.json", new { Result = "PASS", Passed = passed, Buttons = buttons, Icons = icons, WorstOffset = worstOffset });
        }
        catch (Exception error)
        {
            Store.Write("controls-report.json", new { Result = "FAIL", error.Message, error.StackTrace, Passed = passed });
            if (Application.Current.Windows.OfType<MainWindow>().FirstOrDefault() is { } window)
                UiVerification.Capture(window, Path.Combine(Store.Root, "failure.png"));
        }
        finally { app.Exit(); }
    }
}
