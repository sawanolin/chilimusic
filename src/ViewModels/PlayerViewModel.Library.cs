using System.Windows.Data;
namespace ChiliMusic;

public sealed partial class PlayerViewModel
{
    public LocalLibraryService LocalLibrary { get; }
    public OfflineCacheService Offline { get; }
    public PlaylistService Playlists { get; }
    public event Action? SettingsChanged;
    private LibraryItem? _browseItem;
    private string _browseQuery = "";
    private BrowseState? _beforeSearch;
    private readonly Stack<BrowseState> _browseHistory = new();
    private readonly Stack<BrowseState> _browseForward = new();
    private string _browseLocalView = "歌曲";
    internal event Action? BrowseLeaving;
    internal event Action<BrowseViewport>? BrowseArrived;
    internal BrowseViewport BrowseViewport { get; set; } = new();
    public bool CanGoBack => _browseHistory.Count > 0;
    public bool CanGoForward => _browseForward.Count > 0;
    public string BrowseQuery => _browseQuery;
    public bool CanSortAlbums => !IsLocalCatalog && !IsNeteaseCatalog && _browseItem == null && Section is "最近添加" or "专辑";
    internal bool IsNavidromeAlbums => CanSortAlbums && Section == "专辑" && Api.Configured;
    public bool IsSearch => _browseItem == null && Section == "搜索";
    private int _songOffset, _albumOffset, _artistOffset;
    private bool _hasMore, _browsing;
    private const int PageSize = 60;
    private string _formatFilter = "全部格式", _artistFilter = "", _albumFilter = "";
    private string _searchCategory = "全部";
    private int _coverViewportGeneration;
    private bool _browseFailed;
    public bool BrowseFailed { get => _browseFailed; private set { _browseFailed = value; Changed(); } }
    public void ResetBrowseFilters() => RestoreFilters("全部格式", "", "", "全部");
    public bool HasMore { get => _hasMore; private set { _hasMore = value; Changed(); } }
    public bool IsBrowsing { get => _browsing; private set { _browsing = value; Changed(); } }
    public string FormatFilter { get => _formatFilter; set { if (_formatFilter == value) return; _formatFilter = value; ApplyResultFilter(); Changed(); } }
    public string ArtistFilter { get => _artistFilter; set { if (_artistFilter == value) return; _artistFilter = value; ApplyResultFilter(); Changed(); } }
    public string AlbumFilter { get => _albumFilter; set { if (_albumFilter == value) return; _albumFilter = value; ApplyResultFilter(); Changed(); } }
    public string SearchCategory { get => _searchCategory; set { if (_searchCategory == value) return; _searchCategory = value; ApplyResultFilter(); Changed(); } }
    public bool ShowSongs => !IsSearch || SearchCategory is "全部" or "歌曲";
    public bool ShowAlbums => SearchCategory != "歌曲";
    public string AlbumSort { get => Settings.AlbumSort; set { if (Settings.AlbumSort == value) return; Settings.AlbumSort = value; SaveSettings(); if (Navigation is "专辑" or "最近添加") Run(() => BrowseAsync("专辑")); } }
    public IReadOnlyList<OfflineEntry> OfflineEntries => Offline.Entries;
    public string OfflineSize => $"{Offline.Bytes / 1048576d:0.0} MB / {Settings.OfflineCacheMb} MB";
    public bool IsDownloading => Offline.Downloading;
    private string _downloadStatus = "选择歌曲或专辑后下载";
    public string DownloadStatus { get => _downloadStatus; set { _downloadStatus = value; Changed(); } }
    public async Task BrowseAsync(string section, string query = "", LibraryItem? item = null, bool remember = true)
    {
        var current = CaptureBrowseState();
        if (remember) { _browseForward.Clear(); Changed(nameof(CanGoForward)); }
        bool search = section == "搜索" && item == null;
        bool changedView = section == "本地音乐" && item == null && LocalView != _browseLocalView;
        if (remember && (section != Section || item?.Id != _browseItem?.Id || item?.Kind != _browseItem?.Kind || changedView || !search && query != _browseQuery))
        {
            _browseHistory.Push(current);
            if (_browseHistory.Count > 32)
            {
                var recent = _browseHistory.Take(32).Reverse().ToArray();
                _browseHistory.Clear(); foreach (var state in recent) _browseHistory.Push(state);
            }
            Changed(nameof(CanGoBack));
        }
        if (search) { query = query.Trim(); RememberSearch(query); }
        if (remember && search && !IsSearch) _beforeSearch = current;
        if (IsLocalCatalog && item == null && section is "最近添加" or "所有歌曲" or "专辑" or "歌手" or "流派" or "年份" or "文件夹")
        {
            Settings.LocalView = section is "所有歌曲" or "最近添加" ? "歌曲" : section;
            Changed(nameof(LocalView));
        }
        foreach (var album in Library) album.Cover = null;
        _browseCts.Cancel(); _browseCts.Dispose(); _browseCts = new(); int generation = ++_browseGeneration;
        BrowseFailed = false; _browseItem = item; Changed(nameof(AlbumLeadArtist)); _browseQuery = query; _songOffset = _albumOffset = _artistOffset = 0; _browseLocalView = LocalView;
        CollectionViewSource.GetDefaultView(Results).SortDescriptions.Clear();
        if (item == null && section != "搜索") { Navigation = section; Settings.LastSection = section; SaveSettings(); }
        if (!search) { _searchCategory = "全部"; _formatFilter = "全部格式"; _artistFilter = _albumFilter = ""; Changed(nameof(SearchCategory)); Changed(nameof(FormatFilter)); Changed(nameof(ArtistFilter)); Changed(nameof(AlbumFilter)); }
        Section = section; Changed(nameof(BrowseQuery)); Changed(nameof(CanSortAlbums)); Changed(nameof(IsSearch)); Results.Clear(); Library.Clear(); HasMore = false; IsBrowsing = true; Status = "正在加载…";
        try { await FetchPageAsync(false, generation, _browseCts.Token); }
        catch (Exception ex) when (ex is not OperationCanceledException) { if (generation == _browseGeneration) BrowseFailed = true; throw; }
        finally { if (generation == _browseGeneration) { IsBrowsing = false; BrowseArrived?.Invoke(new()); Run(CompleteFilterAsync); } }
        if (generation == _browseGeneration && IsNavidromeAlbums && HasMore) await LoadMoreAsync();
    }
    private BrowseState CaptureBrowseState()
    {
        BrowseLeaving?.Invoke();
        return new(Section, _browseQuery, _browseItem, Navigation, FormatFilter, ArtistFilter,
            AlbumFilter, SearchCategory, AlbumSort, Results.ToArray(), Library.ToArray(),
            _songOffset, _albumOffset, _artistOffset, HasMore,
            (IsBrowsing || BrowseFailed) && Results.Count == 0 && Library.Count == 0, BrowseViewport, _browseLocalView,
            CollectionViewSource.GetDefaultView(Results).SortDescriptions.ToArray(), SearchScope);
    }
    public async Task NavigateSectionAsync(string section)
    {
        if (_browseItem == null && Section == section) return;
        _browseForward.Clear(); Changed(nameof(CanGoForward));
        var previous = _browseHistory.FirstOrDefault(s => s.Section == section && s.Item == null && s.Sort == AlbumSort);
        if (previous == null) { await BrowseAsync(section); return; }
        while (_browseHistory.TryPop(out var state)) if (ReferenceEquals(state, previous)) break;
        Changed(nameof(CanGoBack)); await RestoreBrowseAsync(previous);
    }
    private async Task RestoreBrowseAsync(BrowseState state)
    {
        Settings.LocalView = _browseLocalView = state.LocalView; Changed(nameof(LocalView));
        if (state.Section == "搜索" && state.Item == null)
        {
            // A restored page and subsequent pagination must use the source that
            // supplied its results, even if another page changed the scope.
            if (SearchScope != state.SearchScope) SearchScope = state.SearchScope;
            _beforeSearch = _browseHistory.FirstOrDefault(s => s.Section != "搜索" || s.Item != null);
        }
        else _beforeSearch = null;
        if (state.Item == null && state.Section != "搜索") Settings.LastSection = state.Section;
        if (state.WasLoading || state.Sort != AlbumSort || state.Item == null && state.Section is "收藏" or "我喜欢的音乐" or "每日推荐")
        {
            int generation = _browseGeneration + 1;
            Navigation = state.Navigation;
            await BrowseAsync(state.Section, state.Query, state.Item, remember: false);
            if (generation != _browseGeneration) return;
            RestoreFilters(state.Format, state.Artist, state.Album, state.Category);
            RestoreTrackSort(state);
            BrowseArrived?.Invoke(state.Viewport); return;
        }
        BrowseLeaving?.Invoke();
        _browseCts.Cancel(); _browseCts.Dispose(); _browseCts = new(); ++_browseGeneration;
        foreach (var album in Library) album.Cover = null;
        BrowseFailed = false; _browseItem = state.Item; Changed(nameof(AlbumLeadArtist)); _browseQuery = state.Query;
        _songOffset = state.SongOffset; _albumOffset = state.AlbumOffset; _artistOffset = state.ArtistOffset;
        Navigation = state.Navigation; Section = state.Section;
        Results.Clear(); Library.Clear();
        foreach (var song in state.Songs) Results.Add(song);
        _library.Append(state.Albums);
        HasMore = state.HasMore; IsBrowsing = false;
        RestoreFilters(state.Format, state.Artist, state.Album, state.Category);
        RestoreTrackSort(state);
        Changed(nameof(BrowseQuery)); Changed(nameof(CanSortAlbums)); Changed(nameof(IsSearch));
        Status = $"{Section} · {Results.Count} 首歌曲，{Library.Count} 个项目";
        BrowseArrived?.Invoke(state.Viewport);
        if (IsNavidromeAlbums && HasMore) await LoadMoreAsync();
    }
    private void RestoreTrackSort(BrowseState state)
    {
        var view = CollectionViewSource.GetDefaultView(Results);
        using (view.DeferRefresh()) { view.SortDescriptions.Clear(); foreach (var sort in state.TrackSort ?? []) view.SortDescriptions.Add(sort); }
    }
    public async Task LoadMoreAsync()
    {
        if (!HasMore || IsBrowsing) return; BrowseFailed = false; IsBrowsing = true; int generation = _browseGeneration;
        try { await FetchPageAsync(true, generation, _browseCts.Token); }
        catch (Exception ex) when (ex is not OperationCanceledException) { if (generation == _browseGeneration) BrowseFailed = true; throw; }
        finally { if (generation == _browseGeneration) IsBrowsing = false; }
    }
    private (string Server, string User, DateTime Day, List<Track> Tracks)? _dayMix;
    internal async Task<List<Track>> NavWallSongsAsync(string name, CancellationToken ct)
    {
        if (name == "我喜欢的音乐")
            return NavidromeApiClient.Tracks(await Api.CallSourceAsync("navidrome", "getStarred2", ct), "starred2");
        string server = Settings.Server, user = Settings.Username;
        var day = DateTime.Today;
        if (_dayMix is { } mix && mix.Server == server && mix.User == user && mix.Day == day) return mix.Tracks;
        var songs = NavidromeApiClient.Tracks(await Api.CallSourceAsync("navidrome", "getRandomSongs", ct, ("size", "40")), "randomSongs");
        ct.ThrowIfCancellationRequested();
        _dayMix = (server, user, day, songs);
        return songs;
    }

    private async Task FetchPageAsync(bool append, int generation, CancellationToken ct)
    {
        if (append && IsNavidromeAlbums)
        {
            var ids = Library.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var remaining = await ReadRemainingAlbumsAsync(AlbumSort, _albumOffset, ids, ct);
            if (ct.IsCancellationRequested || generation != _browseGeneration) return;
            _library.Append(remaining);
            HasMore = false;
            Status = $"专辑 · {Library.Count}";
            Changed(nameof(BrowseSummary));
            return;
        }
        List<Track> tracks = []; List<LibraryItem> items = []; bool more = false;
        if (HasDiscovery && Section == "发现音乐" && _browseItem == null) { }
        else if (FetchLocalPage(tracks, items, out more)) { }
        else if (IsSearch && (SearchScope != "当前来源" || IsLocalCatalog)) more = await FetchScopedSearchAsync(tracks, items, ct);
        else if (Section == "本地音乐" && _browseItem == null)
        {
            var source = _localTracks.OrderBy(t => t.Album).ThenBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ThenBy(t => t.Title).ToList();
            tracks.AddRange(source.Skip(_songOffset).Take(PageSize));
            _songOffset += tracks.Count; more = _songOffset < source.Count;
        }
        else if (_browseItem == null && Section == "离线音乐")
        {
            var all = Offline.Entries.Select(e => e.Track).Where(t => IsLocalCatalog || t.IsNetease == IsNeteaseCatalog).ToList(); tracks.AddRange(all.Skip(_songOffset).Take(PageSize)); _songOffset += tracks.Count; more = _songOffset < all.Count;
        }
        else if (Section == "歌单" && _browseItem == null)
        {
            items.AddRange(Playlists.Local.Select(p => new LibraryItem(p.Id, p.Name, $"{p.Tracks.Count} 首歌曲 · 本地歌单", "local-playlist") { LocalCoverPath = p.CoverPath }));
            if (!IsLocalCatalog && Api.Configured && (!IsNeteaseCatalog || Api.Netease.LoggedIn)) { var root = await Api.CallAsync("getPlaylists", ct); if (root.TryGetProperty("playlists", out var lists)) Rows(lists, "playlist", "playlist", items); }
        }
        else if (_browseItem?.Kind == "local-playlist") tracks.AddRange(Playlists.Local.FirstOrDefault(p => p.Id == _browseItem.Id)?.Tracks ?? []);
        else if (_browseItem == null && Section == "最近播放" && IsNeteaseCatalog) tracks.AddRange(await Api.Netease.RecentSongsAsync(ct));
        else if (!IsNeteaseCatalog && !IsLocalCatalog && _browseItem == null && Section is "每日推荐" or "我喜欢的音乐") tracks.AddRange(await NavWallSongsAsync(Section, ct));
        else if (_browseItem == null && Section == "每日推荐") tracks.AddRange(NavidromeApiClient.Tracks(await Api.CallAsync("getDailyRecommendations", ct), "randomSongs"));
        else if (IsNeteaseCatalog && _browseItem == null && Section == "私人 FM")
        {
            tracks.AddRange(NavidromeApiClient.Tracks(await Api.CallAsync("cloudRadio", ct), "radio"));
            more = tracks.Count > 0;
        }
        else if (IsNeteaseCatalog && _browseItem == null && Section == "收藏专辑")
        {
            var saved = await Api.CallAsync("cloudAlbums", ct, ("size", PageSize.ToString()), ("offset", _albumOffset.ToString()));
            Rows(saved, "album", "album", items);
            _albumOffset += items.Count;
            more = items.Count == PageSize;
        }
        else if (IsNeteaseCatalog && _browseItem == null && Section == "音乐云盘")
        {
            var drive = await Api.CallAsync("cloudDrive", ct, ("size", PageSize.ToString()), ("offset", _songOffset.ToString()));
            tracks.AddRange(NavidromeApiClient.Tracks(drive, "drive"));
            int scanned = drive.GetProperty("scanned").GetInt32();
            _songOffset += scanned;
            more = scanned == PageSize;
        }
        else if (IsNeteaseCatalog && _browseItem == null && Section is "推荐歌单" or "排行榜" or "精品歌单")
        {
            var root = await Api.CallAsync(Section == "排行榜" ? "cloudCharts" : Section == "精品歌单" ? "cloudQuality" : "cloudPicks", ct);
            Rows(root, "playlist", "playlist", items);
        }
        else if (_browseItem == null && IsNeteaseCatalog && Section is "我喜欢的音乐" or "收藏")
            tracks.AddRange(NavidromeApiClient.Tracks(await Api.CallAsync("getStarred2", ct), "starred2"));
        else if (_browseItem == null && Section == "收藏") tracks.AddRange(Api.Configured ? await Api.StarredAsync() : []);
        else if (_browseItem == null && Section == "随机") tracks.AddRange(Api.Configured ? await Api.RandomAsync() : _localTracks.OrderBy(_ => Random.Shared.Next()));
        else if (Api.Configured || _browseItem?.Id.StartsWith("ncm:") == true)
        {
            bool allSongs = _browseItem == null && Section == "所有歌曲";
            string endpoint = Section == "搜索" || allSongs ? "search3" : Section == "歌手" ? "getArtists" : "getAlbumList2";
            var args = new List<(string Key, string Value)>();
            if (_browseItem != null) { endpoint = _browseItem.Kind switch { "artist" => "getArtist", "playlist" => "getPlaylist", _ => "getAlbum" }; args.Add(("id", _browseItem.Id)); }
            else if (endpoint == "search3") { args.Add(("query", allSongs ? "" : _browseQuery)); args.Add(("songCount", PageSize.ToString())); args.Add(("albumCount", allSongs ? "0" : "30")); args.Add(("artistCount", allSongs ? "0" : "30")); args.Add(("songOffset", _songOffset.ToString())); args.Add(("albumOffset", _albumOffset.ToString())); args.Add(("artistOffset", _artistOffset.ToString())); }
            else if (endpoint == "getAlbumList2") { args.Add(("type", Section == "最近播放" ? "recent" : Section == "最近添加" ? "newest" : Settings.AlbumSort)); args.Add(("size", PageSize.ToString())); args.Add(("offset", _albumOffset.ToString())); }
            if (endpoint == "search3" && IsNeteaseCatalog && !allSongs)
            {
                args.Add(("playlistCount", "30"));
                args.Add(("playlistOffset", (Library.Count(i => i.Kind == "playlist")).ToString()));
            }
            if (endpoint == "getArtist" && _browseItem!.Id.StartsWith("ncm:"))
            {
                args.Add(("offset", _albumOffset.ToString()));
                args.Add(("size", PageSize.ToString()));
            }
            var root = await Api.CallAsync(endpoint, ct, args.ToArray());
            if (ct.IsCancellationRequested || generation != _browseGeneration) return;
            if (endpoint == "search3" && root.TryGetProperty("searchResult3", out var search))
            {
                tracks.AddRange(NavidromeApiClient.Tracks(root, "searchResult3")); Rows(search, "album", "album", items); Rows(search, "artist", "artist", items); Rows(search, "playlist", "playlist", items);
                int albumCount = items.Count(i => i.Kind == "album"), artistCount = items.Count(i => i.Kind == "artist"); _songOffset += tracks.Count; _albumOffset += albumCount; _artistOffset += artistCount;
                if (!allSongs && !IsNeteaseCatalog && !append) await SearchServerPlaylistsAsync(items,ct);
                more = tracks.Count == PageSize || !allSongs && (albumCount == 30 || artistCount == 30 || items.Count(i => i.Kind == "playlist") == 30);
            }
            if (endpoint == "getAlbum") tracks.AddRange(NavidromeApiClient.Tracks(root, "album").OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber));
            if (endpoint == "getPlaylist") tracks.AddRange(NavidromeApiClient.Tracks(root, "playlist", "entry"));
            if (endpoint == "getArtist" && root.TryGetProperty("artist", out var artist))
            {
                Rows(artist, "album", "album", items);
                if (_browseItem!.Id.StartsWith("ncm:"))
                {
                    tracks.AddRange(NavidromeApiClient.Tracks(root, "artist"));
                    _albumOffset += items.Count;
                    more = items.Count == PageSize;
                }
            }
            if (endpoint == "getAlbumList2" && root.TryGetProperty("albumList2", out var albums))
            {
                Rows(albums, "album", "album", items);
                _albumOffset += items.Count;
                more = IsNavidromeAlbums ? items.Count > 0 || AlbumSort is "recent" or "frequent" : items.Count == PageSize;
            }
            if (endpoint == "getArtists" && root.TryGetProperty("artists", out var artists) && artists.TryGetProperty("index", out var indexes)) foreach (var group in indexes.EnumerateArray()) Rows(group, "artist", "artist", items);
        }
        if (ct.IsCancellationRequested || generation != _browseGeneration) return;
        int previousCount = Results.Count + Library.Count;
        var songIds = Results.Select(t => t.Id).ToHashSet(); foreach (var track in tracks) if (songIds.Add(track.Id)) Results.Add(track);
        var itemIds = Library.Select(i => i.Kind + ":" + i.Id).ToHashSet(); foreach (var item in items) if (itemIds.Add(item.Kind + ":" + item.Id)) Library.Add(item);
        HasMore = more && (!append || tracks.Count + items.Count > 0 && (Results.Count + Library.Count > previousCount)); ApplyResultFilter(); Status = $"{Section} · {Results.Count} 首歌曲，{Library.Count} 个项目";
        if (!append && Application.Current.Windows.Cast<Window>().OfType<MainWindow>().Any(w => w.IsVisible)) Run(() => LoadVisibleCoversAsync(0, 20));
    }
    private async Task<List<LibraryItem>> ReadRemainingAlbumsAsync(string sort, int offset, HashSet<string> ids, CancellationToken ct)
    {
        // Some servers cap the page size. Advance by the raw rows returned, not
        // the requested size or the number of unique cards. No artwork is fetched here.
        List<LibraryItem> remaining = [];
        async Task ReadAsync(string order, int start, HashSet<string> seen)
        {
            while (true)
            {
                var root = await Api.CallAsync("getAlbumList2", ct, ("type", order), ("size", "500"),
                    ("offset", start.ToString())).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                List<LibraryItem> page = [];
                if (root.TryGetProperty("albumList2", out var albums)) Rows(albums, "album", "album", page);
                if (page.Count == 0) return;
                int before = seen.Count;
                foreach (var album in page)
                    if (seen.Add(album.Id) && ids.Add(album.Id)) remaining.Add(album);
                if (seen.Count == before) throw new ApiException("服务器重复返回相同的专辑页，请重试。");
                start += page.Count;
            }
        }
        if (offset > 0) await ReadAsync(sort, offset, new(ids, StringComparer.Ordinal)).ConfigureAwait(false);
        // Play-history sorts can omit unplayed albums. Keep their ranking and
        // append the missing titles in name order.
        if (sort is "recent" or "frequent")
            await ReadAsync("alphabeticalByName", 0, new(StringComparer.Ordinal)).ConfigureAwait(false);
        return remaining;
    }
    private static void Rows(System.Text.Json.JsonElement parent, string key, string kind, List<LibraryItem> items)
    {
        if (parent.TryGetProperty(key, out var rows)) foreach (var row in rows.EnumerateArray()) items.Add(new(NavidromeApiClient.Text(row, "id"), NavidromeApiClient.Text(row, "name"), NavidromeApiClient.Text(row, "artist", kind == "playlist" ? "歌单" : kind == "artist" ? "歌手" : "专辑"), kind, NavidromeApiClient.Text(row, "coverArt")));
    }
    private static bool Contains(string text, string value) => SearchText.Matches(text, value);
    public void ApplyResultFilter()
    {
        CollectionViewSource.GetDefaultView(Results).Filter = row => row is Track t && ShowSongs && MatchesTrackFilter(t);
        CollectionViewSource.GetDefaultView(Library).Filter = row =>
        {
            if (row is not LibraryItem item) return false;
            if (IsSearch && SearchCategory != "全部" && !(SearchCategory switch
            {
                "专辑" => item.Kind is "album" or "local-album",
                "歌手" => item.Kind is "artist" or "local-artist",
                "歌单" => item.Kind is "playlist" or "local-playlist",
                _ => false
            })) return false;
            if (FormatFilter == "全部格式" && ArtistFilter.Length == 0 && AlbumFilter.Length == 0) return true;
            // A local card summarizes tracks. Filtering the subtitle (often just
            // a track count) cannot tell which artists or formats are present.
            bool artist = item.Kind is "artist" or "local-artist";
            if (artist && !Contains(item.Title, ArtistFilter)) return false;
            if (item.GroupTracks != null) return item.GroupTracks.Any(MatchesTrackFilter);
            if (item.Kind == "local-playlist")
                return Playlists.Local.FirstOrDefault(p => p.Id == item.Id)?.Tracks.Any(MatchesTrackFilter) == true;
            return (artist || Contains(item.Subtitle, ArtistFilter)) && Contains(item.Title, AlbumFilter);
        };
        Changed(nameof(ShowSongs)); Changed(nameof(ShowAlbums)); Changed(nameof(BrowseSummary)); Changed(nameof(AlbumDetail)); Run(CompleteFilterAsync);
    }
    public async Task LoadVisibleCoversAsync(int first, int count)
    {
        int generation = _browseGeneration, viewport = ++_coverViewportGeneration; var token = _browseCts.Token;
        var visible = CollectionViewSource.GetDefaultView(Library).Cast<LibraryItem>().Skip(Math.Max(0, first - 4)).Take(Math.Min(60, count + 8)).ToArray();
        var keep = visible.ToHashSet(); foreach (var item in Library.Where(i => i.Cover != null && !keep.Contains(i))) item.Cover = null;
        await Task.WhenAll(visible.Where(i => i.Cover == null && (!string.IsNullOrEmpty(i.CoverArt) || i.LocalCoverPath != null)).Select(async item =>
        {
            try { var image = item.LocalCoverPath != null ? await Task.Run(() => CoverCacheService.Load(item.LocalCoverPath, 160), token) : await Covers.GetThumbnailAsync(item.CoverArt, Settings.CoverCacheMb, token); if (generation == _browseGeneration && viewport == _coverViewportGeneration && !token.IsCancellationRequested) item.Cover = image; }
            catch (OperationCanceledException) { } catch (ApiException) { }
        }));
    }
    public void ReleaseBrowseImages() { _coverViewportGeneration++; foreach (var item in Library) item.Cover = null; Covers.ClearDecoded(); }
    public async Task ClearSearchAsync()
    {
        if (!IsSearch) return;
        _browseForward.Push(CaptureBrowseState()); Changed(nameof(CanGoForward));
        var previous = _beforeSearch; _beforeSearch = null;
        if (previous != null)
        {
            if (_browseHistory.Contains(previous))
                while (_browseHistory.TryPop(out var state)) if (ReferenceEquals(state, previous)) break;
            Changed(nameof(CanGoBack)); await RestoreBrowseAsync(previous);
        }
        else await BrowseAsync(Navigation, remember: false);
    }
    private void RestoreFilters(string format, string artist, string album, string category)
    {
        _formatFilter = format; _artistFilter = artist; _albumFilter = album; _searchCategory = category;
        Changed(nameof(FormatFilter)); Changed(nameof(ArtistFilter)); Changed(nameof(AlbumFilter)); Changed(nameof(SearchCategory)); ApplyResultFilter();
    }
    public async Task GoBackAsync()
    {
        if (!_browseHistory.TryPop(out var previous)) return;
        _browseForward.Push(CaptureBrowseState()); Changed(nameof(CanGoForward));
        Changed(nameof(CanGoBack)); await RestoreBrowseAsync(previous);
    }
    public async Task GoForwardAsync()
    {
        if (!_browseForward.TryPop(out var next)) return;
        _browseHistory.Push(CaptureBrowseState()); Changed(nameof(CanGoBack)); Changed(nameof(CanGoForward));
        await RestoreBrowseAsync(next);
    }
    public Task PlayBrowseTrackAsync(Track track) => PlayCompleteBrowseAsync(track);
    public async Task PlayLibraryAsync(LibraryItem item, bool enqueue = false)
    {
        List<Track> tracks;
        if (item.Kind == "local-folder")
        {
            string prefix = FolderPrefix(item.Title);
            tracks = _localTracks.Where(t => t.LocalPath?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
                .OrderBy(t => Path.GetDirectoryName(t.LocalPath)).ThenBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ThenBy(t => t.Title).ToList();
        }
        else if (item.Kind.StartsWith("local-") && item.Kind != "local-playlist") tracks = LocalItemTracks(item).OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ThenBy(t => t.Title).ToList();
        else if (item.Kind == "local-playlist") tracks = Playlists.Local.FirstOrDefault(p => p.Id == item.Id)?.Tracks.ToList() ?? [];
        else if (item.Kind == "artist" && item.Id.StartsWith("ncm:"))
            tracks = NavidromeApiClient.Tracks(await Api.CallAsync("getArtist", default, ("id", item.Id)), "artist");
        else if (item.Kind is "album" or "playlist") { var root = await Api.CallAsync(item.Kind == "album" ? "getAlbum" : "getPlaylist", default, ("id", item.Id)); tracks = NavidromeApiClient.Tracks(root, item.Kind == "album" ? "album" : "playlist", item.Kind == "album" ? "song" : "entry"); if (item.Kind == "album") tracks = tracks.OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ToList(); }
        else { await BrowseAsync(item.Title, item: item); return; }
        if (tracks.Count == 0) { Status = "没有可播放的歌曲"; return; }
        if (enqueue) AddRange(tracks, false); else await PlayFromListAsync(tracks[0], tracks);
    }
    private void OnLibraryProgress(string message) => _dispatcher.BeginInvoke(() => Status = message);
    private void OnLocalLibraryUpdated(IReadOnlyList<Track> tracks)
    {
        void Apply()
        {
            if (_disposed) return;
            _localTracks.Clear(); _localTracks.AddRange(tracks);
            foreach (var old in Queue.Where(t => t.IsLocal).ToArray()) { var fresh = _localTracks.FirstOrDefault(t => t.Id == old.Id); if (fresh != null) { old.LocalPath = fresh.LocalPath; old.Missing = fresh.Missing; old.Title = fresh.Title; old.Artist = fresh.Artist; old.Album = fresh.Album; old.EmbeddedCoverPath = fresh.EmbeddedCoverPath; old.EmbeddedLyrics = fresh.EmbeddedLyrics; old.NotifyMetadata(); } }
            // A library scan can finish in the tray, before the first page is opened.
            // Refreshing the placeholder page here would overwrite the saved section.
            if (_browseGeneration > 0 && (Navigation == "本地音乐" || IsLocalCatalog ||
                _browseItem?.Kind.StartsWith("local-", StringComparison.Ordinal) == true)) Run(RefreshLocalBrowseAsync);
        }
        if (_dispatcher.CheckAccess()) Apply(); else _dispatcher.BeginInvoke(Apply);
    }
    private async Task RefreshLocalBrowseAsync()
    {
        var state = CaptureBrowseState(); var item = state.Item;
        if (item?.Kind == "local-album" && !LocalItemTracks(item).Any())
        {
            var fresh = _localTracks.FirstOrDefault(t => state.Songs.Any(s => s.Id == t.Id));
            if (fresh != null) item = new(LocalAlbumId(fresh), fresh.Album, fresh.AlbumArtist.Length > 0 ? fresh.AlbumArtist : fresh.Artist, "local-album") { LocalCoverPath = fresh.EmbeddedCoverPath };
        }
        int generation = _browseGeneration + 1;
        await BrowseAsync(item?.Title ?? state.Section, state.Query, item, remember: false);
        if (generation != _browseGeneration) return;
        RestoreFilters(state.Format, state.Artist, state.Album, state.Category);
        while (HasMore && Results.Count + Library.Count < state.Songs.Length + state.Albums.Length)
        {
            int count = Results.Count + Library.Count; await LoadMoreAsync();
            if (generation != _browseGeneration || count == Results.Count + Library.Count) break;
        }
        if (generation != _browseGeneration) return;
        BrowseArrived?.Invoke(state.Viewport with { SelectedSongs = (state.Viewport.SelectedSongs ?? []).Select(s => Results.FirstOrDefault(t => t.Id == s.Id)).OfType<Track>().ToArray(), SelectedAlbum = Library.FirstOrDefault(a => a.Id == state.Viewport.SelectedAlbum?.Id) });
    }
    public async Task AddFolderAsync(string path) { await LocalLibrary.AddFolderAsync(path); await BrowseAsync("本地音乐"); }
    public async Task DownloadSelectionAsync(IEnumerable<Track> tracks) => await Offline.DownloadAsync(tracks);
    public async Task DownloadAlbumAsync(LibraryItem album)
    {
        if (album.Kind is not ("album" or "playlist")) throw new ApiException("请选择专辑或歌单。");
        bool list = album.Kind == "playlist";
        var root = await Api.CallAsync(list ? "getPlaylist" : "getAlbum", default, ("id", album.Id));
        await Offline.DownloadAsync(NavidromeApiClient.Tracks(root, album.Kind, list ? "entry" : "song"));
    }
    public async Task AddToPlaylistAsync(string id, bool server, IEnumerable<Track> tracks)
    {
        var selected = tracks.ToList();
        if (server) { if (selected.Any(t => t.IsLocal || t.IsNetease != id.StartsWith("ncm:", StringComparison.Ordinal))) throw new ApiException("歌单只能添加相同音乐来源的歌曲。"); await Api.UpdatePlaylistAsync(id, add: selected.Select(t => t.Id)); }
        else { var playlist = Playlists.Local.First(p => p.Id == id); int before = playlist.Tracks.Count; var known = playlist.Tracks.Select(t => t.Id).ToHashSet(); playlist.Tracks.AddRange(selected.Where(t => known.Add(t.Id))); Playlists.Save(); Status = $"已添加 {playlist.Tracks.Count - before} 首，重复歌曲已跳过"; NotifyPlaylists(); return; }
        NotifyPlaylists(); Status = "已添加到歌单";
    }
}
