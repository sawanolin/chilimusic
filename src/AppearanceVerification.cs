using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pen = System.Windows.Media.Pen;
using FlowDirection = System.Windows.FlowDirection;

namespace ChiliMusic;

// Offline visual acceptance: only generated artwork/audio in an isolated QA profile.
internal static class AppearanceVerification
{
    internal static async Task RunAsync(App app)
    {
        FeatureVerification.RequireIsolatedProfile();
        var vm = app.Vm; var passed = new List<string>();
        void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); passed.Add(message); }
        async Task Capture(FrameworkElement element, string name)
        { await Task.Delay(160); element.UpdateLayout(); UiVerification.Capture(element, Path.Combine(Store.Root, name + ".png")); }
        try
        {
            var recording = new Track { Title = "夜航", Artist = "林间", Duration = 240 };
            var edition = new Track { Id = "ncm:1", Title = "夜航", Artist = "林间", Duration = 240.1 };
            var reissue = new Track { Id = "ncm:2", Title = "夜航", Artist = "林间", Duration = 241 };
            var other = new Track { Title = "夜航", Artist = "另一位歌手", Duration = 240 };
            Check(NeteaseClient.ChooseLyricsMatch(recording, [reissue, edition]) == edition, "同一录音优先时长最接近的版本");
            Check(NeteaseClient.ChooseLyricsMatch(recording, [other, new Track { Title = "夜航 (Live)", Artist = "林间", Duration = 240 },
                new Track { Title = "夜航", Artist = "林间", Duration = 260 }]) == null, "自动匹配排除不同歌手、现场版和时长不符的版本");
            var untagged = new Track { LocalPath = "01. 林间 - 夜航.wav", Title = "01. 林间 - 夜航", Artist = "本地音乐", Duration = 240 };
            Check(NeteaseClient.ChooseLyricsMatch(untagged, [other, edition]) == edition, "无标签文件从文件名识别歌手与歌名");
            untagged.Title = "夜航";
            Check(NeteaseClient.ChooseLyricsMatch(untagged, [other, edition]) == null, "未知歌手时跳过有歧义的结果");
            var gray = BitmapSource.Create(96, 96, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat(new byte[] { 100, 100, 100, 255 }, 96 * 96).SelectMany(x => x).ToArray(), 384);
            Check(CoverPalette.Sample(gray).Primary == null, "灰阶封面不生成错误强调色");
            string fixtures = Path.Combine(Store.Root, "fixtures"); Directory.CreateDirectory(fixtures);
            string[] albums = ["夜航 / NIGHT FLIGHT", "薄雾中的来信", "After the rain", "月亮与海", "静谧回声", "慢慢地走"];
            string[] titles = ["夜航", "穿过城市的风", "无人知晓的清晨", "沿途的光", "等一场雨停", "回声", "夜色温柔", "与海相拥", "远方来信", "慢慢地走", "另一种蓝", "晚安，明天见"];
            var files = new List<string>();
            for (int album = 0; album < albums.Length; album++)
            {
                string directory = Path.Combine(fixtures, album.ToString()); Directory.CreateDirectory(directory);
                var art = Artwork(album, albums[album]); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(art)); using var memory = new MemoryStream(); encoder.Save(memory); string cover = Path.Combine(directory, "cover.png"); File.WriteAllBytes(cover, memory.ToArray());
                for (int i = 0; i < (album == 0 ? 12 : 1); i++)
                {
                    string file = Path.Combine(directory, i + ".wav"); FeatureVerification.WriteWave(file, 90, 0);
                    TagEditorWindow.Write(file, new Dictionary<string, string> { ["标题"] = titles[i], ["歌手"] = album == 0 ? "林间 / LIN JIAN" : "Chili Sessions", ["专辑"] = albums[album], ["曲目号"] = (i + 1).ToString(), ["年份"] = "2026" }, cover);
                    files.Add(file);
                }
            }
            await vm.LocalLibrary.InitializeAsync(); await vm.LocalLibrary.ImportAsync(files); await vm.BrowseAsync("本地音乐");
            app.ShowMain(); var main = Application.Current.Windows.OfType<MainWindow>().First(); await Task.Delay(250);
            Check(main.FontFamily.Source.Contains("MiSans") && !main.FontFamily.Source.StartsWith("Segoe UI"),"主窗口优先使用 MiSans");
            Check(main.NavigationStack.Children.OfType<Button>().Where(b=>b.IsVisible).All(b=>b.Content.ToString() is not ("下载管理" or "离线音乐" or "私人 FM" or "每日推荐" or "推荐歌单")), "本地音乐隐藏在线专属入口");
            await vm.BrowseAsync("搜索","林间");
            vm.SearchCategory = "歌手";
            Check(main.LibraryList.Items.Cast<LibraryItem>().Any(i => i.Title == "林间"), "本地搜索可定位合作歌手");
            await vm.BrowseAsync("搜索","夜航");
            vm.SearchCategory = "专辑";
            Check(main.LibraryList.Items.Cast<LibraryItem>().Any(i => i.Title.Contains("NIGHT FLIGHT")), "本地搜索可定位专辑");
            await vm.ClearSearchAsync();
            var tracks = vm.LocalLibrary.Snapshot.Where(t => t.Album == albums[0]).OrderBy(t => t.TrackNumber).ToArray();
            var original = Enumerable.Range(0, 12).Select(i => new LyricLine(i * 6, new[] { "让风带走今天的疲惫", "穿过城市闪烁的灯火", "我们在夜色里缓缓前行", "在每一段旋律中找到自己", "还有远方的光，和未完的故事", "晚安，明天见" }[i % 6])).ToList();
            var translated = Enumerable.Range(0, 12).Select(i => new LyricLine(i * 6, new[] { "Let the wind carry the day away", "Through the lights of the city", "We wander slowly through the night", "Find ourselves in every melody", "A distant light, a story still unfolding", "Good night, see you tomorrow" }[i % 6])).ToList();
            Store.Write(vm.Lyrics.CachePath(tracks[2]) + ".match.json", new List<LyricsDocument> { new("歌词", original), new("翻译", translated) });
            Store.Write(vm.Lyrics.CachePath(tracks[1]) + ".json", new List<LyricsDocument> { LyricsService.Parse("[00:00]上一首") });
            await vm.SetMobileOutputAsync(true);
            await vm.PlayFromListAsync(tracks[1], tracks);
            await vm.PlayFromListAsync(tracks[2], tracks); vm.UpdateMobilePosition(24);
            for (int i = 0; i < 100 && vm.LyricLines.Count == 0; i++) await Task.Delay(30);
            Check(vm.LyricLines.Count == 12 && vm.HasLyricTranslation && vm.LyricLines[0].Text == original[0].Text, "真实歌词加载路径恢复测试歌词与翻译");
            if (Environment.GetCommandLineArgs().Contains("--qa-interactions-only"))
            {
                await InteractionVerification.RunAsync(app, main);
                Store.Write("appearance-report.json", new { Result = "PASS", Passed = passed, InteractionsOnly = true }); return;
            }
            foreach (string theme in new[] { "sonora_dark", "sonora_light" })
            {
                Theme.Apply(theme); vm.Settings.LocalView = "专辑"; vm.Changed(nameof(vm.LocalView)); await vm.BrowseAsync("本地音乐"); main.Width = 1200; main.Height = 800; await Capture(main, "library-" + theme);
                var album = vm.Library.First(item => item.Title == albums[0]);
                main.LibraryList.SelectedItem = album;
                await Capture(main, "library-selection-" + theme);
                var card = (ListBoxItem)main.LibraryList.ItemContainerGenerator.ContainerFromItem(album);
                var selectionMark = UiVerification.FindAll<Border>(card).Single(border => border.Name == "CardSelectionMark");
                Check(selectionMark.IsVisible && VisualTreeHelper.GetChild(card, 0) is Border { Background: SolidColorBrush { Color.A: 0 } },
                    theme + " 专辑选中时只显示标题标记");
                main.LibraryList.SelectedIndex = -1;
                Check(selectionMark.Visibility == Visibility.Collapsed, theme + " 专辑取消选中后隐藏标记");
                vm.Settings.LocalView = "歌手"; vm.Changed(nameof(vm.LocalView)); await vm.BrowseAsync("本地音乐"); await Capture(main, "artists-" + theme);
                var musician = vm.Library.First(); await vm.BrowseAsync(musician.Title, item: musician); await Capture(main, "artist-detail-" + theme);
                await vm.BrowseAsync("搜索", "夜"); await Capture(main, "search-" + theme);
                await vm.BrowseAsync("搜索", "__no_result__"); await Capture(main, "empty-" + theme);
                Check(main.EmptyClear.IsVisible && !main.EmptyAdd.IsVisible && !main.EmptyReset.IsVisible, theme + " 无搜索结果只提供清除搜索");
                vm.FormatFilter = "FLAC"; main.UpdateLayout();
                Check(main.EmptyReset.IsVisible, theme + " 有筛选时可重置");
                main.EmptyReset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(vm.FormatFilter == "全部格式" && !main.EmptyReset.IsVisible, theme + " 重置后保留搜索并更新按钮");
                vm.Settings.LocalView = "专辑"; vm.Changed(nameof(vm.LocalView)); await vm.BrowseAsync(album.Title, item: album);
                await Capture(main, "detail-" + theme);
                var details = (ListView)typeof(MainWindow).GetField("_details", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main)!; if (details.IsVisible) details.SelectedIndex = 0; else main.TracksList.SelectedIndex = 0;
                var songs = (ListBox)main.FindName("TracksList"); var menu = songs.ContextMenu!; menu.PlacementTarget = songs; menu.IsOpen = true;
                await Capture(menu, "menu-" + theme); menu.IsOpen = false;
                var playButton = (Button)main.FindName("PlayListButton");
                playButton.Focus(); await Capture(main, "focus-" + theme);
                Check(playButton.FocusVisualStyle != null
                    && playButton.Template.FindName("AccentSurface", playButton) is Border { BorderThickness.Left: 0 },
                    theme + " 播放按钮获得焦点时不显示常驻边框");
                ((Button)main.FindName("FilterButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var filter = (System.Windows.Controls.Primitives.Popup)main.FindName("FilterPopup"); await Capture((FrameworkElement)filter.Child, "filters-" + theme); filter.IsOpen = false;
                main.Width = 900; main.Height = 610; await Capture(main, "small-" + theme);
                var more = (Button)main.FindName("BrowseMoreButton"); var hero = (Grid)main.FindName("HeroTextGrid");
                Check(more.TranslatePoint(new Point(more.ActualWidth, 0), hero).X <= hero.ActualWidth + 1, theme + " 最小窗口操作组可见");
                var end = more.TranslatePoint(new Point(more.ActualWidth, more.ActualHeight), hero);
                Check(end.Y <= hero.ActualHeight + 1, theme + " 操作按钮下沿完整");
                Check(!main.DownloadListButton.IsVisible && main.TracksList.IsVisible, theme + " 本地专辑显示精简曲目和适用操作");
                Check(main.QueueColumn.ActualWidth == 0 && !main.QueueBorder.IsVisible, theme + " 窄窗口队列默认收起");
                double listWidth = songs.ActualWidth;
                main.QueueToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); main.UpdateLayout();
                Check(main.QueueBorder.IsVisible && Math.Abs(listWidth - songs.ActualWidth) < 1, theme + " 队列抽屉不挤压曲目");
                await Capture(main, "drawer-" + theme);
                main.QueueToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                main.Width = 1200; main.Height = 800;
                var settings = new SettingsWindow(vm) { Owner = main }; settings.Show();
                var themes = (ComboBox)settings.FindName("ThemeBox"); themes.IsDropDownOpen = true; await Task.Delay(80);
                if (themes.Template.FindName("PART_Popup", themes) is System.Windows.Controls.Primitives.Popup dropdown) await Capture((FrameworkElement)dropdown.Child, "themes-" + theme); themes.IsDropDownOpen = false;
                for (int page = 0; page < settings.SettingsTabs.Items.Count; page++) { settings.SelectPage(page); await Capture(settings, $"settings-{page}-{theme}"); } settings.Close();
                foreach (string tab in new[] { "歌单", "离线", "定时", "歌词" }) { var tools = new MusicToolsWindow(vm, tab) { Owner = main }; tools.Show(); await Capture(tools, $"tools-{tab}-{theme}"); tools.Close(); }
                var account = new NeteaseAccountWindow(vm, false) { Owner = main }; account.Show(); await Capture(account, "account-" + theme); account.Close();
                if (Environment.GetCommandLineArgs().Contains("--qa-mini-corners"))
                    await VerifyDesktopAsync(main,"main-"+theme,Check);
                app.ShowMini(); var mini = Application.Current.Windows.OfType<MiniPlayerWindow>().First(); await Capture(mini, "mini-" + theme);
                double height=mini.ActualHeight;
                foreach(string text in new[]{"有歌词时的第一句","","暂无歌词"})
                {
                    mini.LyricSlot.SetCurrentValue(TextBlock.TextProperty,text); mini.UpdateLayout();
                    Check(mini.LyricSlot.IsVisible && Math.Abs(mini.ActualHeight-height)<.5,theme+" 歌词行固定 "+text);
                }
                mini.LyricSlot.GetBindingExpression(TextBlock.TextProperty)?.UpdateTarget();
                Check(mini.ActualHeight is > 150 and < 280, theme + " 高清封面不撑高迷你播放器");
                mini.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                mini.Appearance.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                mini.Transparency.Value = 39; mini.Frost.Value = 0;
                await Task.Delay(100);
                Check(mini.Mist.Opacity == 0 && Math.Abs(mini.Glass.Opacity - .61) < .01 && mini.AppearancePanel.IsVisible, theme + " 小窗透明度与关闭毛玻璃");
                if (Environment.GetCommandLineArgs().Contains("--qa-mini-corners"))
                    await VerifyMiniCornersAsync(mini, theme, Check);
                mini.Frost.Value = 80;
                mini.Left = main.Left + 130; mini.Top = main.Top + 150;
                await Capture(mini, "mini-pinned-" + theme);
                Store.Write("frost-" + theme + ".json", new { mini.Mist.Opacity, mini.MistBlur.Radius });
                vm.SaveSettings();
                var saved = Store.Read("config.json", new AppSettings());
                Check(saved.MiniPinned && saved.MiniFrost == 80 && saved.MiniTransparency == 39, theme + " 小窗外观与固定设置已保存");
                main.Activate(); await Task.Delay(100);
                Check(mini.Topmost && mini.IsVisible && !mini.IsActive, theme + " 固定后切换窗口仍置顶");
                mini.Activate(); mini.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                mini.Transparency.Value = 18; mini.Frost.Value = 60;
                main.Activate(); await Task.Delay(100);
                Check(!mini.Topmost && !mini.IsVisible, theme + " 解除固定后失焦收起");
                app.CaptureTrayMenu(Path.Combine(Store.Root, "tray-" + theme + ".png"));
                app.CaptureTaskbar(Path.Combine(Store.Root, "taskbar-" + theme + ".png"));
                app.ShowTrayMenu(); await Task.Delay(80);
                var tray = Application.Current.Windows.OfType<TrayMenuWindow>().Single();
                Check(tray.IsVisible && UiVerification.FindAll<Button>(tray).Count(b => b.IsVisible) == 20, theme + " 托盘菜单显示全部快捷操作与播放控制");
                tray.Library.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!tray.IsVisible && mini.IsVisible, theme + " 托盘打开小窗");
                mini.ExpandButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(!mini.IsVisible && main.IsVisible, theme + " 展开按钮返回主窗口");
                app.ShowMain(); app.ShowImmersive(); var immersive = Application.Current.Windows.OfType<ImmersiveWindow>().First();
                Check(vm.LyricLines.Count == 12, theme + " 歌词截图包含完整歌词"); immersive.Lyrics.Center(); await Task.Delay(450); await Capture(immersive, "lyrics-" + theme); immersive.Close();
            }
            await InteractionVerification.RunAsync(app, main);
            vm.ClearQueue(); main.UpdateLayout();
            Check(!main.QueueBorder.IsVisible, "空队列默认收起");
            main.QueueToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); main.UpdateLayout();
            Check(main.QueueBorder.IsVisible && vm.Settings.QueuePinned, "宽窗口可固定空队列");
            main.QueueToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            app.ShowMini(); var idle = Application.Current.Windows.OfType<MiniPlayerWindow>().First();
            await Capture(idle, "mini-idle");
            Check(idle.ChooseMusic.IsVisible && !idle.MiniTransport.ControlRow.IsVisible && !idle.MiniTransport.SeekSlider.IsVisible, "迷你空闲状态只显示选曲入口和空进度轨");
            idle.Hide();
            app.CaptureTrayMenu(Path.Combine(Store.Root, "tray-idle.png"));
            Theme.Apply("sonora_dark");
            Check(Theme.Contrast(((SolidColorBrush)Application.Current.Resources["AccentFillBrush"]).Color, ((SolidColorBrush)Application.Current.Resources["AccentForegroundBrush"]).Color) >= 4.5, "主按钮文字对比度");
            Store.Write("appearance-report.json", new { Result = "PASS", Passed = passed, Screenshots = Directory.GetFiles(Store.Root, "*.png").Length });
        }
        catch (Exception e) { Store.Write("appearance-report.json", new { Result = "FAIL", e.Message, e.StackTrace, Passed = passed }); }
        finally { app.Exit(); }
    }

    // Check the composited window over a known color, not just the WPF visual tree.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);
    internal static async Task VerifyDesktopAsync(Window target, string name, Action<bool,string> check)
    {
        bool pinned = target.Topmost; var owner = target.Owner;
        var plate = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, AllowsTransparency=true,
            Width = target.ActualWidth + 40, Height = target.ActualHeight + 40,
            Left = target.Left - 20, Top = target.Top - 20,
            Background = new SolidColorBrush(Color.FromRgb(235, 38, 179)) };
        try
        {
            target.Topmost=true;
            plate.Show();
            target.Owner = plate;
            target.Show();
            target.Activate();
            await Task.Delay(600);
            if (!target.IsActive) { target.Activate(); await Task.Delay(400); }
            if (!target.IsActive) throw new InvalidOperationException("测试窗口未位于前台，跳过桌面取样。");
            var file = Path.Combine(Store.Root, name + "-desktop.png");
            // Keep the opaque reference plate directly behind the test window.
            var top = new System.Windows.Interop.WindowInteropHelper(target).Handle;
            var background = new System.Windows.Interop.WindowInteropHelper(plate).Handle;
            for (int attempt=0;attempt<4;attempt++)
            {
                SetWindowPos(background,new IntPtr(-1),0,0,0,0,0x13);
                SetWindowPos(top,IntPtr.Zero,0,0,0,0,0x13);
                await Task.Delay(240);
                WindowAppearance.Capture(target,file);
                using var sample=new System.Drawing.Bitmap(file);
                bool Background(int x,int y)
                {
                    var pixel=sample.GetPixel(x,y);
                    return pixel.R==235 && pixel.G==38 && pixel.B==179;
                }
                // Re-establish the fixture if a window intervened, without weakening the edge test.
                if (Background(0,0) && Background(sample.Width-1,0) && Background(0,sample.Height-1) &&
                    Background(sample.Width-1,sample.Height-1) && !Background(sample.Width/2,sample.Height/2)) break;
                plate.Activate(); target.Activate();
            }
            using var pixels = new System.Drawing.Bitmap(file);
            int r = (int)Math.Round(18 * VisualTreeHelper.GetDpi(target).DpiScaleX);
            bool Pink(int x, int y)
            {
                var c = pixels.GetPixel(x,y);
                return Math.Abs(c.R-235) + Math.Abs(c.G-38) + Math.Abs(c.B-179) < 12;
            }
            bool clear = true;
            foreach (bool right in new[] {false,true})
            foreach (bool bottom in new[] {false,true})
            {
                bool PlateAt(int x, int y) => Pink(right ? pixels.Width-1-x : x, bottom ? pixels.Height-1-y : y);
                for (int y=0; y<r; y++)
                for (int x=0; x<r; x++)
                    if ((r-x)*(r-x)+(r-y)*(r-y) > (r+3)*(r+3)) clear &= PlateAt(x,y);
                clear &= !PlateAt(r,r);
            }
            check(clear, name + " 桌面合成四角未出现额外底色");
        }
        finally { target.Owner = owner; plate.Close(); target.Topmost = pinned; }
    }

    private static async Task VerifyMiniCornersAsync(MiniPlayerWindow mini, string theme, Action<bool, string> check)
    {
        mini.Transparency.Value = 70;
        try
        {
            foreach (int frost in new[] { 0, 80 })
            {
                mini.Frost.Value = frost;
                await Task.Delay(150);
                string path = Path.Combine(Store.Root, $"mini-corners-{theme}-{frost}.png");
                UiVerification.Capture(mini, path);
                using var pixels = new System.Drawing.Bitmap(path);
                int radius = (int)Math.Round(mini.FrameEdge.CornerRadius.TopLeft * VisualTreeHelper.GetDpi(mini).DpiScaleX);
                bool CornersMatch(Func<int, int, bool> contains, int offset, bool inside)
                {
                    int right = pixels.Width - 1 - offset, bottom = pixels.Height - 1 - offset;
                    return contains(offset, offset) == inside && contains(right, offset) == inside
                        && contains(offset, bottom) == inside && contains(right, bottom) == inside;
                }
                bool VisibleAt(int x, int y) => pixels.GetPixel(x, y).A > 0;
                check(CornersMatch(VisibleAt, radius / 8, false) && CornersMatch(VisibleAt, radius * 5 / 8, true),
                    $"{theme} 毛玻璃 {frost}% 时界面四角无漏色");

                await VerifyDesktopAsync(mini, $"mini-{theme}-{frost}", check);
            }
        }
        finally { mini.Transparency.Value = 39; }
    }


    internal static BitmapSource Artwork(int index, string title)
    {
        var colors = new[] { Color.FromRgb(44, 111, 126), Color.FromRgb(150, 101, 100), Color.FromRgb(95, 106, 155), Color.FromRgb(124, 137, 96), Color.FromRgb(143, 110, 65), Color.FromRgb(105, 90, 136) };
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(8, 19, 24), colors[index], 50), null, new Rect(0, 0, 480, 480));
            for (int i = 0; i < 7; i++) dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(28, 230, 240, 235)), 1.5), new Point(380, 110), 45 + i * 35, 45 + i * 35);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(228, 222, 197)), null, new Point(358, 128), 32, 32);
            dc.DrawText(new FormattedText("CHILI SESSIONS  /  0" + (index + 1), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.White, 1), new Point(32, 36));
            dc.DrawText(new FormattedText(title.Split('/')[0], CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 32, Brushes.White, 1), new Point(32, 340));
            dc.DrawText(new FormattedText("SOUNDTRACK FOR SLOWER DAYS", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.White, 1), new Point(34, 405));
        }
        var bitmap = new RenderTargetBitmap(480, 480, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }
}
