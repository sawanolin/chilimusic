using System.Text.Json;

namespace ChiliMusic;

public sealed partial class NeteaseClient
{
    private sealed record RecentEntry(string UserId, DateTime PlayedUtc, Track Track);
    private readonly List<RecentEntry> _recent = Store.Read("netease-recent.json", new List<RecentEntry>()).Where(r => r.Track != null && !string.IsNullOrEmpty(r.UserId)).ToList();
    private HashSet<string>? _liked;
    private JsonElement[]? _newAlbums;
    private DateTime _albumsLoaded;
    public bool? IsLiked(string id) => _liked?.Contains(id);
    private async Task LoadLikesAsync(CancellationToken ct)
    {
        if (_liked != null || !LoggedIn || UserId.Length == 0) return;
        var root = await RequestAsync("/api/song/like/get", new() { ["uid"] = UserId }, ct); _liked = Rows(root, "ids").Select(id => "ncm:" + id).ToHashSet();
    }
    public static string RawId(string id) { string raw = id.StartsWith("ncm:", StringComparison.Ordinal) ? id[4..] : id; if (!long.TryParse(raw, out long number) || number <= 0) throw new ApiException("网易云歌曲编号无效。"); return raw; }
    private static string Text(JsonElement row, string key, string fallback = "") => NavidromeApiClient.Text(row, key, fallback);
    private static double Number(JsonElement row, string key) => row.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) ? n : 0;
    private static IEnumerable<JsonElement> Rows(JsonElement root, string key) => root.TryGetProperty(key, out var rows) && rows.ValueKind == JsonValueKind.Array ? rows.EnumerateArray() : [];
    private Track Song(JsonElement row)
    {
        var album = row.TryGetProperty("al", out var al) ? al : row.TryGetProperty("album", out al) ? al : default;
        string id = "ncm:" + Text(row, "id");
        var artists = Rows(row, row.TryGetProperty("ar", out _) ? "ar" : "artists")
            .Select(a => new ArtistLink("ncm:" + Text(a, "id"), Text(a, "name"))).Where(a => a.Name.Length > 0).ToArray();
        return new() { Id = id, Artists = artists, Title = Text(row, "name"), Artist = string.Join(" / ", artists.Select(a => a.Name)), AlbumId = album.ValueKind == JsonValueKind.Object ? "ncm:" + Text(album, "id") : "", Album = album.ValueKind == JsonValueKind.Object ? Text(album, "name") : "", CoverArt = album.ValueKind == JsonValueKind.Object && Text(album, "picUrl").Length > 0 ? "ncm-cover:" + Text(album, "picUrl") : null, Duration = (Number(row, "dt") > 0 ? Number(row, "dt") : Number(row, "duration")) / 1000, Suffix = "mp3", TrackNumber = (uint)Math.Max(0, Number(row, "no")), Starred = _liked?.Contains(id) == true ? "liked" : null };
    }
    private static object Item(JsonElement row, string kind) => new { id = "ncm:" + Text(row, "id"), name = Text(row, "name"), artist = row.TryGetProperty("artist", out var artist) && artist.ValueKind == JsonValueKind.Object ? Text(artist, "name") : kind == "playlist" ? PlaylistByline(row) : kind == "artist" ? "歌手" : "专辑", coverArt = Text(row, "picUrl", Text(row, "coverImgUrl")).Length > 0 ? "ncm-cover:" + Text(row, "picUrl", Text(row, "coverImgUrl")) : null };
    private static string PlaylistByline(JsonElement row)
    {
        string creator = row.TryGetProperty("creator", out var user) && user.ValueKind == JsonValueKind.Object
            ? Text(user, "nickname") : "";
        return (creator.Length > 0 ? creator : "网易云歌单") + (Number(row, "trackCount") > 0 ? $" · {Number(row,"trackCount")} 首" : "");
    }
    internal async Task<string[]> HotSearchAsync(CancellationToken ct)
    {
        var data = await RequestAsync("/api/search/hot", new() { ["type"] = 1111 }, ct);
        return data.TryGetProperty("result", out var result) ? Rows(result, "hots")
            .Select(r => Text(r, "first")).Where(s => s.Length > 0).Distinct().Take(10).ToArray() : [];
    }
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private async Task EnsureAccountAsync(CancellationToken ct) { if (!LoggedIn) throw new ApiException("请先扫码登录网易云音乐。"); if (UserId.Length == 0) await RefreshAccountAsync(ct); }
    private async Task<List<Track>> DetailsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var result = new List<Track>(); var list = ids.Select(RawId).Distinct().Take(10000).ToArray();
        foreach (var chunk in list.Chunk(200)) { var root = await RequestAsync("/api/v3/song/detail", new() { ["c"] = JsonSerializer.Serialize(chunk.Select(id => new { id = long.Parse(id) })) }, ct); result.AddRange(Rows(root, "songs").Select(Song)); }
        var positions = list.Select((id,index) => (id,index)).ToDictionary(pair => "ncm:" + pair.id, pair => pair.index);
        return result.OrderBy(song => positions.GetValueOrDefault(song.Id, int.MaxValue)).ToList();
    }
    // The like endpoint is a membership set. The account's special playlist
    // holds its actual display order, including manual reordering.
    internal static List<string> FavoriteOrder(IEnumerable<string> likes, IEnumerable<string> playlist)
    {
        var unique = likes.Distinct().ToList();
        var members = unique.ToHashSet();
        var ordered = playlist.Where(members.Remove).ToList();
        return ordered.Concat(unique.Where(members.Contains)).ToList();
    }

    private async Task<List<string>> OrderedLikesAsync(CancellationToken ct)
    {
        var likes = await LikeIdsAsync(ct);
        if (likes.Count < 2) return likes;
        var user = UserId;
        try
        {
            var lists = await RequestAsync("/api/user/playlist", new() {
                ["uid"] = user, ["limit"] = 100, ["offset"] = 0, ["includeVideo"] = false
            }, ct);
            var liked = Rows(lists, "playlist").FirstOrDefault(row =>
                Text(row, "userId") == user && Number(row, "specialType") == 5);
            if (liked.ValueKind != JsonValueKind.Object) return likes;
            var detail = await RequestAsync("/api/v6/playlist/detail", new() {
                ["id"] = RawId(Text(liked,"id")), ["n"] = 100000, ["s"] = 0
            }, ct);
            if (user != UserId || !LoggedIn) throw new OperationCanceledException();
            if (!detail.TryGetProperty("playlist", out var playlist) || playlist.ValueKind != JsonValueKind.Object) return likes;
            var ids = Rows(playlist, "trackIds").Select(t => Text(t,"id")).ToArray();
            return FavoriteOrder(likes, ids.Length == 0 ? Rows(playlist, "tracks").Select(t => Text(t,"id")) : ids);
        }
        catch (Exception e) when (e is ApiException or System.Net.Http.HttpRequestException)
        {
            ct.ThrowIfCancellationRequested();
            if (user != UserId || !LoggedIn) throw new OperationCanceledException();
            return likes;
        }
    }
    private async Task<List<string>> LikeIdsAsync(CancellationToken ct)
    {
        await EnsureAccountAsync(ct);
        var user = UserId;
        var root = await RequestAsync("/api/song/like/get", new() { ["uid"] = user, ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, ct);
        if (user != UserId || !LoggedIn) throw new OperationCanceledException();
        if (!root.TryGetProperty("ids", out var array) || array.ValueKind != JsonValueKind.Array)
            throw new ApiException("网易云未返回喜欢列表，请稍后刷新。");
        var ids = array.EnumerateArray().Select(x => x.ToString()).Distinct().ToList();
        _liked = ids.Select(x => "ncm:" + x).ToHashSet();

        return ids;
    }

    private async Task SetLikedAsync(string id, bool star, CancellationToken ct)
    {
        await EnsureAccountAsync(ct);
        var account = UserId;
        var raw = RawId(id);
        await VerifyLikeAsync(
            () => RequestAsync("/api/radio/like", new() { ["trackId"] = long.Parse(raw), ["like"] = star, ["alg"] = "itembased", ["time"] = 3 }, ct),
            async () =>
            {
                if (UserId != account) throw new OperationCanceledException();
                return (await LikeIdsAsync(ct)).Contains(raw);
            }, star, ct);

    }

    internal static async Task VerifyLikeAsync(Func<Task> write, Func<Task<bool>> read, bool expected, CancellationToken ct)
    {
        await write();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(350 * attempt, ct);
            if (await read() == expected) return;
        }
        throw new ApiException("网易云尚未确认红心状态，请刷新「我喜欢的音乐」核对。");
    }

    public async Task<List<Track>> WallSongsAsync(bool daily, CancellationToken ct)
    {
        await EnsureAccountAsync(ct);
        if (daily)
        {
            var root = await RequestAsync("/api/v3/discovery/recommend/songs", new(), ct);
            return Rows(root.GetProperty("data"), "dailySongs").Select(Song).ToList();
        }
        return await DetailsAsync((await OrderedLikesAsync(ct)).Take(60), ct);
    }
    private async Task<List<Track>> FavoritesAsync(CancellationToken ct)
    {
        return await DetailsAsync(await OrderedLikesAsync(ct), ct);
    }
    private async Task<List<Track>> PlaylistAsync(string id, int offset, int limit, CancellationToken ct)
    {
        var root = await RequestAsync("/api/v6/playlist/detail", new() { ["id"] = RawId(id), ["n"] = 100000, ["s"] = 0 }, ct);
        var playlist = root.GetProperty("playlist");
        var ids = Rows(playlist, "trackIds").Skip(offset).Take(limit).Select(t => Text(t, "id")).ToArray();
        if (ids.Length == 0) return Rows(playlist, "tracks").Skip(offset).Take(limit).Select(Song).ToList();
        var available = Rows(playlist, "tracks").DistinctBy(t => Text(t,"id")).ToDictionary(t => Text(t,"id"), Song);
        foreach (var song in await DetailsAsync(ids.Where(id => !available.ContainsKey(id)), ct))
            available[RawId(song.Id)] = song;
        return ids.Where(available.ContainsKey).Select(id => available[id]).ToList();
    }
    public async Task<List<LyricsDocument>> LyricsAsync(string id, CancellationToken ct)
    {
        var root = await RequestAsync("/api/song/lyric", new() { ["id"] = RawId(id), ["lv"] = -1, ["tv"] = -1, ["rv"] = -1, ["kv"] = -1 }, ct); var documents = new List<LyricsDocument>();
        foreach (var pair in new[] { ("lrc", "歌词"), ("tlyric", "翻译"), ("romalrc", "罗马音") }) if (root.TryGetProperty(pair.Item1, out var body) && Text(body, "lyric").Length > 0) { var parsed = LyricsService.Parse(Text(body, "lyric")); documents.Add(new(pair.Item2, parsed.Lines)); }
        return documents;
    }
    public void RecordRecent(Track track) { if (!LoggedIn) return; _recent.RemoveAll(t => t.UserId == UserId && t.Track.Id == track.Id); _recent.Insert(0, new(UserId, DateTime.UtcNow, track)); if (_recent.Count > 600) _recent.RemoveRange(600, _recent.Count - 600); Store.Write("netease-recent.json", _recent); }
    public async Task<List<Track>> RecentSongsAsync(CancellationToken ct)
    {
        await EnsureAccountAsync(ct);
        var root = await RequestAsync("/api/play-record/song/list", new() { ["limit"] = 300 }, ct);
        var cloud = Rows(root.GetProperty("data"), "list").Where(row => row.TryGetProperty("data", out var song) && song.ValueKind == JsonValueKind.Object).Select(row => new RecentEntry(UserId, DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Clamp(Number(row, "playTime"), 0, 253402300799999)).UtcDateTime, Song(row.GetProperty("data"))));
        return cloud.Concat(_recent.Where(r => r.UserId == UserId && r.Track != null)).OrderByDescending(r => r.PlayedUtc).DistinctBy(r => r.Track.Id).Take(300).Select(r => r.Track).ToList();
    }
    public async Task<JsonElement> SubsonicAsync(string endpoint, (string Key, string Value)[] args, CancellationToken ct)
    {
        string Arg(string name, string fallback = "") => args.LastOrDefault(p => p.Key == name).Value ?? fallback;
        int Int(string name, int fallback) => int.TryParse(Arg(name), out var n) ? Math.Clamp(n, 0, 100000) : fallback;
        switch (endpoint)
        {
            case "ping": return Json(new { status = "ok", type = "网易云音乐", version = "" });
            case "search3":
                async Task<JsonElement[]> Search(int type, string name, int fallback)
                {
                    int count = Math.Min(100, Int(name + "Count", fallback));
                    if (count == 0) return [];
                    var root = await RequestAsync("/api/cloudsearch/pc", new() {
                        ["s"] = Arg("query").Trim(), ["type"] = type, ["limit"] = count,
                        ["offset"] = Int(name + "Offset", 0), ["total"] = true }, ct);
                    return root.TryGetProperty("result", out var found) && found.ValueKind == JsonValueKind.Object
                        ? Rows(found, name + "s").ToArray() : [];
                }
                var pages = await Task.WhenAll(Search(1,"song",30), Search(10,"album",30),
                    Search(100,"artist",30), Search(1000,"playlist",0));
                return Json(new { searchResult3 = new {
                    song = pages[0].Select(Song), album = pages[1].Select(r => Item(r,"album")),
                    artist = pages[2].Select(r => Item(r,"artist")), playlist = pages[3].Select(r => Item(r,"playlist")) } });
            case "getAlbum":
                var albumRoot = await RequestAsync("/api/v1/album/" + RawId(Arg("id")), ct: ct); return Json(new { album = new { song = Rows(albumRoot, "songs").Select(Song).ToArray() } });
            case "getPlaylist": return Json(new { playlist = new { entry = await PlaylistAsync(Arg("id"), Int("offset", 0), Int("size", 10000), ct) } });
            case "cloudRadio":
                await EnsureAccountAsync(ct);
                var radio = await RequestAsync("/api/v1/radio/get", new(), ct);
                return Json(new { radio = new { song = Rows(radio, "data").Select(Song).ToArray() } });
            case "cloudAlbums":
                await EnsureAccountAsync(ct);
                var saved = await RequestAsync("/api/album/sublist", new() { ["limit"] = Int("size", 60), ["offset"] = Int("offset", 0), ["total"] = true }, ct);
                return Json(new { album = Rows(saved, "data").Select(row => Item(row, "album")).ToArray() });
            case "cloudDrive":
                await EnsureAccountAsync(ct);
                var drive = await RequestAsync("/api/v1/cloud/get", new() { ["limit"] = Int("size", 60), ["offset"] = Int("offset", 0) }, ct);
                var files = Rows(drive, "data").ToArray();
                var driveSongs = files.Where(file => file.TryGetProperty("simpleSong", out var song) && song.ValueKind == JsonValueKind.Object)
                    .Select(file => Song(file.GetProperty("simpleSong"))).ToArray();
                return Json(new { drive = new { song = driveSongs }, scanned = files.Length });
            case "cloudQuality":
                var quality = await RequestAsync("/api/playlist/highquality/list", new() { ["cat"] = "全部", ["limit"] = 50, ["lasttime"] = 0, ["total"] = true }, ct);
                return Json(new { playlist = Rows(quality, "playlists").Select(row => Item(row, "playlist")).ToArray() });
            case "cloudCharts":
                var charts = await RequestAsync("/api/toplist", new(), ct);
                return Json(new { playlist = Rows(charts, "list").Select(row => Item(row, "playlist")).ToArray() });
            case "cloudPicks":
                var picks = await RequestAsync("/api/personalized/playlist", new() { ["limit"] = 30, ["total"] = true, ["n"] = 1000 }, ct);
                return Json(new { playlist = Rows(picks, "result").Select(row => Item(row, "playlist")).ToArray() });
            case "getPlaylists":
                await EnsureAccountAsync(ct); var lists = new List<object>();
                for (int offset = 0; offset < 2000; offset += 100) { var root = await RequestAsync("/api/user/playlist", new() { ["uid"] = UserId, ["limit"] = 100, ["offset"] = offset, ["includeVideo"] = false }, ct); var page = Rows(root, "playlist").ToArray(); lists.AddRange(page.Where(row => Arg("owned") != "true" || (Text(row, "userId") == UserId && Number(row, "specialType") == 0)).Select(row => Item(row, "playlist"))); if (page.Length < 100) break; }
                return Json(new { playlists = new { playlist = lists } });
            case "getStarred2": return Json(new { starred2 = new { song = await FavoritesAsync(ct) } });
            case "star": case "unstar":
                await SetLikedAsync(Arg("id"), endpoint == "star", ct);
                return Json(new { status = "ok" });
            case "getDailyRecommendations":
                await EnsureAccountAsync(ct); var daily = await RequestAsync("/api/v3/discovery/recommend/songs", new(), ct); return Json(new { randomSongs = new { song = Rows(daily.GetProperty("data"), "dailySongs").Select(Song).ToArray() } });
            case "getRecentSongs": return Json(new { recentSongs = new { song = await RecentSongsAsync(ct) } });
            case "getRandomSongs":
                var choices = await RequestAsync("/api/personalized/playlist", new() { ["limit"] = 12, ["total"] = true, ["n"] = 1000 }, ct); var rows = Rows(choices, "result").ToArray(); if (rows.Length == 0) return Json(new { randomSongs = new { song = Array.Empty<Track>() } });
                var randomSongs = await PlaylistAsync("ncm:" + Text(rows[Random.Shared.Next(rows.Length)], "id"), 0, 100, ct); Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(randomSongs)); return Json(new { randomSongs = new { song = randomSongs } });
            case "getAlbumList2":
                if (Arg("type") == "recent") return Json(new { albumList2 = new { album = (await RecentSongsAsync(ct)).GroupBy(t => t.AlbumId).Where(g => g.Key.Length > 4).Skip(Int("offset", 0)).Take(Int("size", 60)).Select(g => new { id = g.Key, name = g.First().Album, artist = g.First().Artist, coverArt = g.First().CoverArt }).ToArray() } });
                if (_newAlbums == null || DateTime.UtcNow - _albumsLoaded > TimeSpan.FromMinutes(5))
                {
                    var fresh = await RequestAsync("/api/discovery/new/albums/area", new() { ["area"] = "ALL", ["limit"] = 100, ["offset"] = 0, ["type"] = "new", ["year"] = DateTime.Now.Year, ["month"] = DateTime.Now.Month, ["total"] = false, ["rcmd"] = true }, ct);
                    _newAlbums = Rows(fresh, "monthData").Concat(Rows(fresh, "weekData")).DistinctBy(row => Text(row, "id")).ToArray(); _albumsLoaded = DateTime.UtcNow;
                }
                return Json(new { albumList2 = new { album = _newAlbums.Skip(Int("offset", 0)).Take(Math.Min(100, Int("size", 60))).Select(row => Item(row, "album")).ToArray() } });
            case "getArtists":
                var top = await RequestAsync("/api/artist/top", new() { ["limit"] = 100, ["offset"] = 0, ["total"] = true }, ct); return Json(new { artists = new { index = new[] { new { artist = Rows(top, "artists").Select(row => Item(row, "artist")).ToArray() } } } });
            case "getArtist":
                string artistId = RawId(Arg("id"));
                int start = Int("offset", 0);
                var records = RequestAsync("/api/artist/albums/" + artistId, new() { ["limit"] = Int("size",100), ["offset"] = start, ["total"] = true }, ct);
                var popular = start == 0 ? RequestAsync("/api/v1/artist/" + artistId, ct: ct) : Task.FromResult(default(JsonElement));
                await Task.WhenAll(records, popular);
                var albums = Rows(await records, "hotAlbums").Select(row => Item(row, "album")).ToArray();
                var tracks = start == 0 ? Rows(await popular, "hotSongs").Select(Song).ToArray() : [];
                return Json(new { artist = new { album = albums, song = tracks } });
            case "scrobble":
                var recentTrack = _recent.FirstOrDefault(r => r.UserId == UserId && r.Track?.Id == Arg("id"))?.Track; string sourceId = recentTrack?.AlbumId.StartsWith("ncm:") == true ? RawId(recentTrack.AlbumId) : "0";
                if (LoggedIn && Arg("submission") != "true") await RequestAsync("/api/feedback/weblog", new() { ["logs"] = JsonSerializer.Serialize(new[] { new { action = "startplay", json = new { id = RawId(Arg("id")), type = "song", mainsite = "1", mainsiteWeb = "1", content = "id=" + sourceId } } }) }, ct, eapi: true);
                return Json(new { status = "ok" });
            case "createPlaylist":
                await EnsureAccountAsync(ct); var initial = args.Where(p => p.Key == "songId").Select(p => long.Parse(RawId(p.Value))).ToArray();
                var made = await RequestAsync("/api/playlist/create", new() { ["name"] = Arg("name"), ["privacy"] = 0, ["type"] = "NORMAL" }, ct); string madeId = Text(made, "id");
                if (initial.Length > 0) await RequestAsync("/api/playlist/manipulate/tracks", new() { ["op"] = "add", ["pid"] = madeId, ["trackIds"] = JsonSerializer.Serialize(initial), ["imme"] = true }, ct);
                return Json(new { playlist = new { id = "ncm:" + madeId } });
            case "updatePlaylist":
                await EnsureAccountAsync(ct); string playlistId = RawId(Arg("playlistId"));
                if (Arg("name").Length > 0) await RequestAsync("/api/playlist/update/name", new() { ["id"] = playlistId, ["name"] = Arg("name") }, ct);
                var additions = args.Where(p => p.Key == "songIdToAdd").Select(p => RawId(p.Value)).ToArray();
                var removals = args.Where(p => p.Key == "songIndexToRemove").Select(p => int.Parse(p.Value)).ToArray();
                if (additions.Length > 0) await RequestAsync("/api/playlist/manipulate/tracks", new() { ["op"] = "add", ["pid"] = playlistId, ["trackIds"] = JsonSerializer.Serialize(additions.Select(long.Parse)), ["imme"] = true }, ct);
                if (removals.Length > 0) { var full = await PlaylistAsync("ncm:" + playlistId, 0, 10000, ct); if (removals.Any(i => i < 0 || i >= full.Count)) throw new ApiException("歌单已变化，请刷新后重试。"); await RequestAsync("/api/playlist/manipulate/tracks", new() { ["op"] = "del", ["pid"] = playlistId, ["trackIds"] = JsonSerializer.Serialize(removals.Select(i => long.Parse(RawId(full[i].Id)))), ["imme"] = true }, ct); }
                return Json(new { status = "ok" });
            default: throw new ApiException("网易云暂不支持这项操作。");
        }
    }
}
