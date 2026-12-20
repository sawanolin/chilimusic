using System.Text.Json;
using static ChiliMusic.NavidromeApiClient;

namespace ChiliMusic;

internal sealed partial class RemoteControlService
{
    private bool IsFavorite(Track track) => track.IsNetease
        ? _vm.Api.Netease.IsLiked(track.Id) ?? (track.Starred != null)
        : track.Starred != null;

    private object Card(LibraryItem item, bool editable = false)
    {
        if (_albums.Count >= 2400)
        {
            var stale = _albums.Keys.First();
            _albums.Remove(stale);
            _editable.Remove(stale);
        }
        string key = Guid.NewGuid().ToString("N");
        _albums[key] = item;
        if (editable) _editable[key] = _vm.Api.Netease.UserId;
        return new { key, title = item.Title, artist = item.Subtitle, kind = item.Kind, cover = !string.IsNullOrEmpty(item.CoverArt) };
    }

    private object[] Cards(JsonElement root, string kind, bool editable = false)
    {
        if (!root.TryGetProperty(kind, out var rows) || rows.ValueKind != JsonValueKind.Array) return [];
        return rows.EnumerateArray().Select(row => Card(new LibraryItem(Text(row,"id"), Text(row,"name"),
            Text(row,"artist"), kind, Text(row,"coverArt")), editable)).ToArray();
    }

    // A song collection is fetched once. Keep the full play order even when
    // the phone has only rendered the first screen.
    private object SongPage(List<Track> songs, int offset = 0, string? context = null) =>
        new { tracks = songs.Skip(offset).Take(50).Select(t => Song(t)).ToArray(), albums = Array.Empty<object>(),
            more = offset + 50 < songs.Count, offset, context = context ?? Context(songs), cached = true, total = songs.Count };

    private async Task<object> CloudLibraryAsync(Dictionary<string,string> query, string term, string view, int offset, CancellationToken ct)
    {
        Task<JsonElement> Cloud(string endpoint, params (string,string)[] args) =>
            _vm.Api.CallSourceAsync("netease", endpoint, ct, args);
        string? previous = offset > 0 ? query.GetValueOrDefault("context") : null;
        object Collections(object[] albums, bool paged = false) =>
            new { albums, tracks = Array.Empty<object>(), offset, more = paged && albums.Length == 50 };
        object Results(List<Track> songs, bool more) =>
            new { tracks = songs.Select(t => Song(t)).ToArray(), albums = Array.Empty<object>(), more, offset, context = Context(songs, previous) };

        if (term.Length > 0)
        {
            string kind = query.GetValueOrDefault("kind", "song");
            if (kind is not ("album" or "artist" or "playlist" or "song")) throw new ArgumentException();
            string Count(string type) => kind == type ? "50" : "0";
            var root = await Cloud("search3", ("query",term), ("songCount",Count("song")), ("artistCount",Count("artist")),
                ("albumCount",Count("album")), ("playlistCount",Count("playlist")), (kind+"Offset",offset.ToString()));
            if (kind != "song") return Collections(Cards(root.GetProperty("searchResult3"), kind), true);
            var songs = Tracks(root, "searchResult3");
            return Results(songs, songs.Count == 50);
        }
        switch (view)
        {
            case "recent": return SongPage(Tracks(await Cloud("getRecentSongs"), "recentSongs"));
            case "daily": return SongPage(Tracks(await Cloud("getDailyRecommendations"), "randomSongs"));
            case "favorites": return SongPage(Tracks(await Cloud("getStarred2"), "starred2"));
            case "radio": return SongPage(Tracks(await Cloud("cloudRadio"), "radio"));
            case "drive":
                var drive = await Cloud("cloudDrive", ("offset",offset.ToString()), ("size","50"));
                return Results(Tracks(drive,"drive"), drive.GetProperty("scanned").GetInt32() == 50);
            case "playlists": case "owned":
                var lists = await Cloud("getPlaylists", ("owned", view == "owned" ? "true" : "false"));
                return Collections(Cards(lists.GetProperty("playlists"), "playlist", view == "owned"));
            case "picks": case "charts": case "quality":
                var picks = await Cloud(view == "charts" ? "cloudCharts" : view == "quality" ? "cloudQuality" : "cloudPicks");
                return Collections(Cards(picks,"playlist"));
            case "saved":
                return Collections(Cards(await Cloud("cloudAlbums", ("offset",offset.ToString()), ("size","50")), "album"), true);
            case "artists":
                var artists = await Cloud("getArtists");
                return Collections(Cards(artists.GetProperty("artists").GetProperty("index")[0], "artist"));
            default:
                var fresh = await Cloud("getAlbumList2", ("type","newest"), ("offset",offset.ToString()), ("size","50"));
                return Collections(Cards(fresh.GetProperty("albumList2"), "album"), true);
        }
    }

    private async Task<object> OpenCollectionAsync(LibraryItem item, Dictionary<string,string> query, CancellationToken ct)
    {
        if (item.Kind == "artist")
        {
            int offset = Offset(query);
            var artist = await _vm.Api.CallAsync("getArtist", ct, ("id",item.Id), ("size","50"), ("offset",offset.ToString()));
            var songs = Tracks(artist,"artist");
            var albums = Cards(artist.GetProperty("artist"),"album");
            return new { title = item.Title, tracks = songs.Select(t => Song(t)).ToArray(), albums, offset,
                more = albums.Length == 50, context = offset == 0 ? Context(songs) : null };
        }
        bool playlist = item.Kind == "playlist";
        var root = await _vm.Api.CallAsync(playlist ? "getPlaylist" : "getAlbum", ct, ("id", item.Id));
        var tracks = playlist ? Tracks(root, "playlist", "entry") :
            Tracks(root, "album").OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ToList();
        return SongPage(tracks);
    }
}
