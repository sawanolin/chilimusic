using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ChiliMusic;

public partial class MainWindow
{
    private CancellationTokenSource? _wallRequest;
    private readonly SemaphoreSlim _wallArt = new(5);

    private void AccountWallChanged() => Dispatcher.BeginInvoke(() =>
    {
        RefreshSidebarPlaylists();
        if (WallScroll.Visibility == Visibility.Visible) LoadWall();
        else RefreshTide();
    });

    private void RefreshWall(object sender, RoutedEventArgs args) => LoadWall();

    private void UpdateWall(bool home)
    {
        BrowseSurface.Visibility = home || Tide.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (home == (WallScroll.Visibility == Visibility.Visible)) { if (home && _wallSource != Vm.CatalogSource) LoadWall(); return; }
        WallScroll.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (home) { WallScroll.ScrollToTop(); LoadWall(); }
        else _wallRequest?.Cancel();
    }

    private static TextBlock WallLabel(string text, double size, bool muted = false)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty, muted ? "MutedBrush" : "TextBrush");
        return label;
    }

    private string _wallSource = "";
    private void LoadWall()
    {
        _wallSource = Vm.CatalogSource;
        _wallRequest?.Cancel();
        _wallRequest?.Dispose();
        _wallRequest = new();
        var token = _wallRequest.Token;
        CloudHome.Children.RemoveRange(1, CloudHome.Children.Count - 1);
        WallDate.Text = DateTime.Now.ToString("M 月 d 日   dddd", new System.Globalization.CultureInfo("zh-CN")) + "    /    " + Vm.CatalogName;
        foreach (var (name, tint, mark) in new[] { ("每日推荐", "#FF946D", "☼"), ("推荐歌单", "#54B3C3", "♫"), ("我喜欢的音乐", "#EE7197", "♥") })
        {
            var panel = new StackPanel();
            var color = (Color)ColorConverter.ConvertFromString(tint);
            // Titles and artwork sit directly on the main window's glass.
            panel.Margin = new Thickness(0,5,0,22);
            CloudHome.Children.Add(panel);
            var row = new DockPanel { Margin = new(8,0,6,9) };
            panel.Children.Add(row);
            var open = new Button { Content = "查看全部  ›", Height = 29, FontSize = 12, Padding = new(10,0,10,0),
                Background = Brushes.Transparent, BorderThickness = new(0) };
            open.Click += (_, _) =>
            {
                if (Vm.IsNeteaseCatalog && name != "推荐歌单" && !Vm.Api.Netease.LoggedIn) Host.ShowNetease();
                else Vm.Run(() => Vm.BrowseAsync(name == "推荐歌单" && !Vm.IsNeteaseCatalog ? "歌单" : name));
            };
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            var icon = WallLabel(mark, 20);
            icon.Foreground = new SolidColorBrush(color);
            icon.Margin = new(0,0,9,0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(icon);
            var heading = WallLabel(name == "推荐歌单" && !Vm.IsNeteaseCatalog ? "我的歌单" : name, 18);
            heading.FontWeight = FontWeights.SemiBold;
            heading.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(heading);
            var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            panel.Children.Add(body);
            body.Content = WallLabel("   正在载入…", 12, true);
            _ = FillWallAsync(body, name, token);
        }
    }

    private async Task FillWallAsync(ContentControl body, string name, CancellationToken ct)
    {
        bool picks = name == "推荐歌单";
        if (Vm.IsNeteaseCatalog && !picks && !Vm.Api.Netease.LoggedIn)
        {
            var login = new Button { Content = name == "每日推荐" ? "登录后查看今天为你挑选的歌曲   ›" : "登录后同步红心歌曲   ›",
                Height = 45, Margin = new(8,1,8,3), Background = Brushes.Transparent, BorderThickness = new(0) };
            login.Click += NeteaseClick;
            body.Content = login;
            return;
        }
        try
        {
            var tiles = new List<Button>();
            if (picks && !Vm.IsNeteaseCatalog)
            {
                var root = await Vm.Api.CallAsync("getPlaylists", ct);
                ct.ThrowIfCancellationRequested();
                if (root.TryGetProperty("playlists", out var lists) && lists.TryGetProperty("playlist", out var rows))
                foreach (var p in rows.EnumerateArray().Take(8))
                {
                    var item = new LibraryItem(NavidromeApiClient.Text(p,"id"), NavidromeApiClient.Text(p,"name"), "歌单", "playlist", NavidromeApiClient.Text(p,"coverArt"));
                    tiles.Add(WallCard(item.Title, "", item.CoverArt, () => Vm.BrowseAsync(item.Title, item: item), ct));
                }
            }
            else if (picks)
            {
                var root = await Vm.Api.Netease.SubsonicAsync("cloudPicks", [], ct);
                ct.ThrowIfCancellationRequested();
                foreach (var p in root.GetProperty("playlist").EnumerateArray().Take(8))
                {
                    var item = new LibraryItem(p.GetProperty("id").GetString()!, p.GetProperty("name").GetString()!,
                        "网易云歌单", "playlist", p.GetProperty("coverArt").GetString());
                    tiles.Add(WallCard(item.Title, "", item.CoverArt, () => Vm.BrowseAsync(item.Title, item: item), ct));
                }
            }
            else
            {
                var songs = Vm.IsNeteaseCatalog ? await Vm.Api.Netease.WallSongsAsync(name == "每日推荐", ct) : await Vm.NavWallSongsAsync(name, ct);
                ct.ThrowIfCancellationRequested();
                foreach (var song in songs.Take(8))
                    tiles.Add(WallCard(song.Title, song.Artist, song.CoverArt, () => Vm.PlayFromListAsync(song, songs), ct));
            }
            if (tiles.Count == 0) { body.Content = WallLabel("   暂无内容", 12, true); return; }
            var grid = new UniformGrid { Rows = 1 };
            void Fit()
            {
                int columns = Math.Clamp((int)(body.ActualWidth / 146), 3, 8);
                if (grid.Columns == columns) return;
                grid.Columns = columns;
                grid.Children.Clear();
                foreach (var tile in tiles.Take(columns)) grid.Children.Add(tile);
            }
            body.SizeChanged += (_, _) => Fit();
            Fit();
            body.Content = grid;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested) return;
            Store.Log("WARNING", name + " " + ex.GetType().Name);
            var retry = new Button { Content = "加载失败，点击重试", Height = 40 };
            retry.Click += (_, _) => { if (!ct.IsCancellationRequested) _ = FillWallAsync(body, name, ct); };
            body.Content = retry;
        }
    }

    private Button WallCard(string title, string artist, string? art, Func<Task> action, CancellationToken ct)
    {
        var stack = new StackPanel();
        var tile = new Button { Content = stack, Style = (Style)FindResource("WallTile"), ToolTip = title };
        System.Windows.Automation.AutomationProperties.SetName(tile, title);
        tile.Click += (_, _) => Vm.Run(action);
        var frame = new Border { CornerRadius = new(14), Height = 108, Margin = new(0,0,0,8) };
        frame.SetResourceReference(BackgroundProperty, "SubtleBrush");
        frame.SizeChanged += (_, _) => frame.Height = Math.Max(1, frame.ActualWidth);
        stack.Children.Add(frame);
        var heading = WallLabel(title, 13);
        heading.FontWeight = FontWeights.SemiBold;
        stack.Children.Add(heading);
        if (artist.Length > 0) { var sub = WallLabel(artist, 11, true); sub.Margin = new(0,3,0,0); stack.Children.Add(sub); }
        _ = LoadWallArtAsync(frame, art, ct);
        return tile;
    }

    private async Task LoadWallArtAsync(Border frame, string? art, CancellationToken ct, int pixels = 320)
    {
        try
        {
            await _wallArt.WaitAsync(ct);
            try
            {
                var cover = await Vm.Covers.GetThumbnailAsync(art, Vm.Settings.CoverCacheMb, ct, pixels);
                if (ct.IsCancellationRequested || cover == null) return;
                frame.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
                frame.BeginAnimation(OpacityProperty, new DoubleAnimation(.15, frame.Opacity, TimeSpan.FromMilliseconds(240)) { FillBehavior = FillBehavior.Stop });
            }
            finally { _wallArt.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Store.Log("WARNING", "封面加载失败 " + e.GetType().Name); }
    }
}
