using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cursors = System.Windows.Input.Cursors;
using System.Windows.Media;

namespace ChiliMusic;

public partial class MainWindow
{
    private bool CloudSearch => Vm.SearchScope is "网易云音乐" or "全部来源" ||
        Vm.SearchScope == "当前来源" && Vm.IsNeteaseCatalog;
    private readonly Popup _suggestions = new() { AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Bottom, VerticalOffset = 12 };
    private string[]? _hotWords;
    private bool _loadingHot;
    private DateTime _nextHotAttempt;

    private bool CloudArtist => Vm.BrowseItem is { Kind: "artist" } artist && artist.Id.StartsWith("ncm:");
    private bool _artistAlbums;

    private void UpdateMatches()
    {
        BestMatches.Children.Clear();
        BestMatches.Visibility = Visibility.Collapsed;
        if (!Vm.IsSearch || Vm.SearchCategory != "全部" || Vm.Results.Count == 0 || Vm.IsBrowsing) return;
        BestMatches.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var (kind,label) in new[] { ("artist","歌手"), ("album","专辑"), ("playlist","歌单") })
        {
            var match = LibraryList.Items.Cast<LibraryItem>().FirstOrDefault(i => i.Kind == kind || i.Kind == "local-" + kind);
            if (match == null) continue;
            var chip = UiFactory.Button("", () => OpenRecord(match));
            chip.Height = 47;
            chip.Padding = new Thickness(8,0,8,0);
            chip.Margin = new Thickness(0,0,8,0);
            chip.Width = Math.Clamp(BrowseSurface.ActualWidth / 3 - 8, 112, 250);
            chip.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var row = new DockPanel();
            var arrow = new CenteredGlyph { Text = "\uE76C", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,0,4,0) };
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var content = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
            var text = new TextBlock { Text = label, FontSize = 10 };
            text.SetResourceReference(ForegroundProperty, "MutedBrush");
            content.Children.Add(text);
            content.Children.Add(new TextBlock { Text = match.Title, FontSize = 13, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,2,0,0) });
            row.Children.Add(content);
            chip.Content = row;
            chip.ToolTip = match.Title;
            BestMatches.Children.Add(chip);
        }
        BestMatches.Visibility = Shown(BestMatches.Children.Count > 0 && ActualHeight >= 665);
    }

    private void InitializeMusicNavigation(Action layout)
    {
        Vm.BrowseLeaving += () => _lookup++;
        void ArtistView(bool albums)
        {
            _artistAlbums = albums;
            foreach (var button in ArtistTabs.Children.OfType<Button>())
            {
                bool selected = (string)button.Content == (albums ? "专辑" : "热门歌曲");
                button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            }
            BrowseActions.Visibility = Shown(TracksList.Items.Count > 0 && !albums);
            LibraryMoreButton.Visibility = Shown(BrowseActions.Visibility != Visibility.Visible);
            layout();
            _coverTimer.Start();
        }
        Vm.BrowseArrived += state =>
        {
            if (CloudArtist) ArtistView(state.ArtistAlbums && Vm.Library.Count > 0);
        };
        foreach (var name in new[] { "热门歌曲", "专辑" })
        {
            var button = UiFactory.Button(name, () => ArtistView(name == "专辑"));
            button.Height = 30;
            ArtistTabs.Children.Add(button);
        }
        foreach (string category in new[] { "全部", "歌曲", "歌手", "专辑", "歌单" })
        {
            var tab = UiFactory.Button(category, () => Vm.SearchCategory = category);
            tab.Height = 30;
            tab.Padding = new Thickness(13,0,13,0);
            tab.Margin = new Thickness(0,0,4,0);
            SearchTabs.Children.Add(tab);
        }
        void Refresh()
        {
            SearchHint.Text = "搜索歌曲、歌手、专辑、歌单";
            SearchBox.ToolTip = SearchHint.Text;
            SearchTabs.Visibility = Shown(Vm.IsSearch);
            ArtistTabs.Visibility = Shown(CloudArtist && Vm.Library.Count > 0 && Vm.Results.Count > 0);
            LatestNavigation.Visibility = Shown(!Vm.IsNeteaseCatalog);
            FavoritesNavigation.Content = Vm.IsNeteaseCatalog ? "我喜欢的音乐" : "收藏";
            foreach (var tab in SearchTabs.Children.OfType<Button>())
            {
                bool selected = (string)tab.Content == Vm.SearchCategory;
                tab.Visibility = Visibility.Visible;
                tab.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                tab.SetResourceReference(ForegroundProperty, selected ? "AccentBrush" : "TextBrush");
            }
            HeroArtist.Cursor = AlbumPage || Vm.BrowseItem?.Kind is "local-folder" or "local-year" or "local-genre"
                or "local-artist" or "artist" ? Cursors.Hand : Cursors.Arrow;
        }
        Vm.PropertyChanged += (_,e) =>
        {
            if (e.PropertyName is nameof(Vm.Section) or nameof(Vm.SearchCategory) or nameof(Vm.SearchScope)
                or nameof(Vm.CatalogSource) or nameof(Vm.BrowseQuery) or nameof(Vm.IsBrowsing)) Refresh();
            if (e.PropertyName is nameof(Vm.BrowseQuery) or nameof(Vm.SearchCategory) or nameof(Vm.IsBrowsing) or nameof(Vm.BrowseSummary))
            {
                UpdateMatches();
                if (e.PropertyName == nameof(Vm.BrowseQuery)) _artistAlbums = false;
                if (CloudArtist && !Vm.IsBrowsing) ArtistView(_artistAlbums && Vm.Library.Count > 0);
                _coverTimer.Stop();
                _coverTimer.Start();
            }
        };
        BrowseSurface.SizeChanged += (_,_) => UpdateMatches();
        HeroArtist.MouseLeftButtonUp += (_,e) =>
        {
            if (Vm.BrowseItem?.Kind is "local-folder" or "local-year" or "local-genre" or "local-artist" or "artist" && _path.Count > 1)
            {
                FollowCrumb(_path[^2], false);
                e.Handled = true;
            }
            else if (AlbumPage && Vm.Results.FirstOrDefault() is { } song)
            {
                ShowArtist(song, HeroArtist);
                e.Handled = true;
            }
        };
        _suggestions.PlacementTarget = SearchBox;
        SearchBox.GotKeyboardFocus += (_,_) => ShowSuggestions();
        SearchBox.PreviewMouseLeftButtonUp += (_,_) => ShowSuggestions();
        SearchBox.TextChanged += (_,_) => _suggestions.IsOpen = false;
        Deactivated += (_,_) => _suggestions.IsOpen = false;
        SearchBox.PreviewKeyDown += (_,e) => { if (e.Key is Key.Escape or Key.Enter or Key.Tab) _suggestions.IsOpen = false; };
        AttachTrackMenu(TracksList.ContextMenu!, () => SelectedTracks().FirstOrDefault());
        AttachTrackMenu(QueueList.ContextMenu!, () => QueueList.SelectedItem as Track);
        Refresh();
    }

    private void ShowSuggestions()
    {
        if (!SearchBox.IsKeyboardFocusWithin || SearchBox.Text.Length > 0 || !IsActive) return;
        var body = new StackPanel();
        void Section(string label, IEnumerable<string> words, bool clear)
        {
            var heading = new DockPanel();
            if (clear)
            {
                var reset = UiFactory.Button("清空", () => { Vm.ClearSearchHistory(); ShowSuggestions(); });
                reset.Focusable = false;
                reset.Height = 26;
                DockPanel.SetDock(reset, Dock.Right);
                heading.Children.Add(reset);
            }
            var caption = UiFactory.Text(label, 14);
            caption.FontWeight = FontWeights.SemiBold;
            heading.Children.Add(caption);
            body.Children.Add(heading);
            var tags = new WrapPanel { Margin = new Thickness(0,4,0,8) };
            foreach (string keyword in words.Take(10))
            {
                var chip = UiFactory.Button(keyword, () =>
                {
                    _suggestions.IsOpen = false;
                    SearchBox.Text = keyword;
                    SearchBox.CaretIndex = keyword.Length;
                    _searchTimer.Stop();
                    Vm.Run(() => Vm.BrowseAsync("搜索", keyword));
                });
                chip.Height = 29;
                chip.MaxWidth = 175;
                chip.ToolTip = keyword;
                tags.Children.Add(chip);
            }
            body.Children.Add(tags);
        }
        if (Vm.SearchHistory.Count > 0) Section("搜索历史", Vm.SearchHistory, true);
        if (CloudSearch && _hotWords is { Length: >0 }) Section("网易云热搜", _hotWords, false);
        if (CloudSearch && _hotWords == null && !_loadingHot && DateTime.UtcNow >= _nextHotAttempt) _ = LoadHotAsync();
        if (body.Children.Count == 0) { _suggestions.IsOpen = false; return; }
        var panel = new Border { Child = new ScrollViewer { Content = body, MaxHeight = 315,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            CornerRadius = UiCorners.Standard, BorderThickness = new Thickness(1), Padding = new Thickness(16),
            Width = Math.Max(275, SearchBox.ActualWidth) };
        panel.SetResourceReference(Border.BackgroundProperty, "PopoverBrush");
        panel.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        panel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _suggestions.Child = panel;
        _suggestions.IsOpen = true;
    }

    private async Task LoadHotAsync()
    {
        _loadingHot = true;
        try { _hotWords = await Vm.Api.Netease.HotSearchAsync(default); }
        catch (Exception ex) when (ex is ApiException or OperationCanceledException or ObjectDisposedException) { _nextHotAttempt = DateTime.UtcNow.AddSeconds(30); }
        finally { _loadingHot = false; }
        if (_hotWords != null && IsVisible && IsActive && SearchBox.IsKeyboardFocusWithin && CloudSearch) ShowSuggestions();
    }

    private void AttachTrackMenu(ContextMenu menu, Func<Track?> selected)
    {
        var favorite = new MenuItem { Header = "收藏歌曲" };
        favorite.Click += (_,_) => { if (selected() is Track song) ToggleTrackHeart(song); };
        menu.Items.Add(favorite);
        var download = new MenuItem { Header = "下载" };
        if (menu == QueueList.ContextMenu)
        {
            menu.Items.Add(download);
            download.Click += (_,_) => DownloadTracks(QueueList.SelectedItems.Cast<Track>());
        }
        var album = new MenuItem { Header = "查看专辑" };
        var artist = new MenuItem { Header = "查看歌手" };
        menu.Items.Add(artist);
        menu.Items.Add(album);
        album.Click += (_, _) => { if (selected() is Track t) OpenAlbum(t); };
        artist.Click += (_, e) => { if (e.OriginalSource == artist && selected() is Track t) ShowArtist(t,artist); };
        menu.Opened += (_, _) =>
        {
            var song = selected();
            artist.Items.Clear();
            favorite.Visibility = Shown(song != null);
            favorite.Header = song?.FavoriteAction ?? "收藏歌曲";
            download.Visibility = Shown(song?.CanDownload == true);
            album.Visibility = Shown(song != null && song.Album.Length > 0);
            artist.Visibility = Shown(song != null && song.Artist.Length > 0);
            if (song != null && Links(song).Length > 1)
                foreach (var link in Links(song)) artist.Items.Add(ArtistMenuItem(link,song));
        };
    }
    private static ArtistLink[] Links(Track song)
    {
        if (!song.IsLocal && song.Artists is { Length: > 0 }) return song.Artists;
        return song.ArtistNames.Select((name,index) => new ArtistLink(index == 0 ? song.ArtistId : "",name)).ToArray();
    }
    private MenuItem ArtistMenuItem(ArtistLink link, Track song)
    {
        var item = new MenuItem { Header = link.Name };
        item.Click += (_,_) => OpenArtist(link,song);
        return item;
    }
    private void OpenArtist(ArtistLink link, Track song)
    {
        if (song.IsLocal)
            OpenRecord(new LibraryItem("local:歌手:" + link.Name,link.Name,"歌手","local-artist") { LocalCoverPath = song.EmbeddedCoverPath });
        else if (song.IsNetease ? ValidCloudId(link.Id) : !string.IsNullOrEmpty(link.Id))
            OpenRecord(new LibraryItem(link.Id,link.Name,"歌手","artist"));
        else SearchMetadata(song,link.Name,"歌手");
    }
    private int _lookup;
    private void SearchMetadata(Track song, string text, string category)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        int request = ++_lookup;
        var source = song.IsNetease ? "netease" : "navidrome";
        Vm.Run(async () =>
        {
            var found = await Vm.Api.CallSourceAsync(source, "search3",default, ("query",text), ("songCount","0"),
                ("artistCount", category == "歌手" ? "10" : "0"), ("albumCount",category == "专辑" ? "10" : "0"));
            if (request != _lookup) return;
            string key = category == "歌手" ? "artist" : "album";
            if (found.TryGetProperty("searchResult3",out var data) && data.TryGetProperty(key,out var rows) &&
                rows.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var row in rows.EnumerateArray())
                {
                    string id = NavidromeApiClient.Text(row,"id");
                    if (id.Length == 0 || song.IsNetease && !ValidCloudId(id) ||
                        !string.Equals(NavidromeApiClient.Text(row,"name"), text, StringComparison.CurrentCultureIgnoreCase)) continue;
                    if (key == "album" && !song.ArtistNames.Contains(NavidromeApiClient.Text(row,"artist"))) continue;
                    OpenRecord(new LibraryItem(id,text,key == "album" ? song.Artist : "歌手",key,NavidromeApiClient.Text(row,"coverArt")));
                    return;
                }
            }
            Vm.Status = $"未找到对应的{category}，已按名称搜索";
            await Vm.BrowseAsync("搜索", text);
            Vm.SearchCategory = category;
        });
    }
    private void ShowArtist(Track song, UIElement anchor)
    {
        var links = Links(song);
        if (links.Length == 0) return;
        if (links.Length == 1) { OpenArtist(links[0],song); return; }
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var link in links) menu.Items.Add(ArtistMenuItem(link,song));
        menu.IsOpen = true;
    }
    private static bool ValidCloudId(string id) => id.StartsWith("ncm:") && long.TryParse(id.AsSpan(4),out var value) && value > 0;
    private void OpenAlbum(Track song)
    {
        if (song.IsLocal)
        {
            OpenRecord(new LibraryItem(PlayerViewModel.LocalAlbumId(song),song.Album,
                song.AlbumArtist.Length > 0 ? song.AlbumArtist : song.Artist,"local-album") { LocalCoverPath = song.EmbeddedCoverPath });
            return;
        }
        if (string.IsNullOrEmpty(song.AlbumId) || song.IsNetease && !ValidCloudId(song.AlbumId))
        {
            SearchMetadata(song,song.Album,"专辑");
            return;
        }
        OpenRecord(new LibraryItem(song.AlbumId, song.Album, song.Artist, "album", song.CoverArt));
    }
    internal void OpenRecord(LibraryItem item)
    {
        if (Vm.BrowseItem?.Id == item.Id && Vm.BrowseItem.Kind == item.Kind) return;
        _searchTimer.Stop();
        Vm.Run(() => Vm.BrowseAsync(item.Title, item: item));
    }
    private void MusicLinkClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Track song } link) return;
        e.Handled = true;
        if ((string)link.Tag == "album") OpenAlbum(song);
        else ShowArtist(song, link);
    }
    private void DownloadsClick(object sender, RoutedEventArgs e) => Host.ShowTools("离线");
    private void ToggleTrackHeart(Track song)
    {
        if (song.IsNetease && !Vm.Api.Netease.LoggedIn) { Host.ShowNetease(); return; }
        Vm.Run(() => Vm.ToggleTrackFavoriteAsync(song));
    }
    private void FavoriteSongClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Track song }) ToggleTrackHeart(song);
        e.Handled = true;
    }
    internal void FollowSong(Track song, bool artist)
    {
        if (artist) ShowArtist(song, PlayingArtist);
        else OpenAlbum(song);
    }
    private void DownloadSongClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext:Track song }) DownloadTracks([song]);
        e.Handled = true;
    }
    private void DownloadTracks(IEnumerable<Track> tracks)
    {
        var songs = tracks.Where(t => !t.IsLocal).ToArray();
        if (songs.Length == 0) return;
        if (songs.All(t => t.IsNetease) && !Vm.Api.Netease.LoggedIn) { Host.ShowNetease(); return; }
        Host.ShowTools("离线");
        Vm.Run(() => Vm.DownloadSelectionAsync(songs));
    }
}
