using System.Security.Cryptography;
using System.Text;

namespace ChiliMusic;

public sealed partial class PlayerViewModel
{
    internal static string LocalAlbumId(Track t) => "local-album:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t.AlbumKey)));
    private IEnumerable<Track> LocalItemTracks(LibraryItem item) => item.Kind switch
    {
        "local-album" => _localTracks.Where(t => LocalAlbumId(t) == item.Id || item.Id.Length != 76 && t.Album == item.Title),
        "local-artist" => _localTracks.Where(t => t.ArtistNames.Contains(item.Title, StringComparer.CurrentCultureIgnoreCase)),
        "local-genre" => _localTracks.Where(t => GenreName(t) == item.Title),
        "local-year" => _localTracks.Where(t => YearName(t) == item.Title),
        "local-folder" => _localTracks.Where(t => string.Equals(Path.GetDirectoryName(t.LocalPath), item.Title, StringComparison.OrdinalIgnoreCase)),
        _ => []
    };
    private static string YearName(Track track) => track.Year > 0 ? track.Year.ToString() : "未知年份";
    private static string GenreName(Track track) => string.IsNullOrWhiteSpace(track.Genre) ? "未知流派" : track.Genre;

    private static LibraryItem FolderItem(string path, string? subtitle = null, IEnumerable<Track>? songs = null) =>
        new("local:文件夹:" + path, path, subtitle ?? "文件夹", "local-folder")
        {
            GroupTracks = songs?.ToArray(),
            LocalCoverPath = songs?.FirstOrDefault(t => t.EmbeddedCoverPath != null)?.EmbeddedCoverPath
        };

    private static string FolderPrefix(string path) => Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;

    private IEnumerable<LibraryItem> ChildFolders(string folder)
    {
        // Derive immediate children solely from the music index. Never enumerate
        // unrelated files, including when the user clicks a drive or share root.
        string prefix = FolderPrefix(folder);
        return _localTracks.Where(t => t.LocalPath?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
            .Select(t => (Song: t, End: t.LocalPath!.IndexOf(Path.DirectorySeparatorChar, prefix.Length)))
            .Where(entry => entry.End > prefix.Length)
            .GroupBy(entry => entry.Song.LocalPath![..entry.End], entry => entry.Song, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key)
            .Select(g => FolderItem(g.Key, $"{g.Count()} 首歌曲", g));
    }

    private bool FetchLocalPage(List<Track> tracks, List<LibraryItem> items, out bool more)
    {
        more = false;
        if (_browseItem == null && Section == "本机历史")
        {
            var history = ListeningHistory.Where(h => h.Track.IsLocal || Api.CacheScopeAllowed(h.Scope)).Select(h => h.Track).DistinctBy(t => t.Id).ToList();
            tracks.AddRange(history.Skip(_songOffset).Take(PageSize)); _songOffset += tracks.Count; more = _songOffset < history.Count; return true;
        }
        bool detail = _browseItem?.Kind is "local-album" or "local-artist" or "local-genre" or "local-year" or "local-folder";
        bool local = IsLocalCatalog && Section is "所有歌曲" or "最近添加" or "专辑" or "歌手" or "流派" or "年份" or "文件夹" or "最近播放" or "收藏" or "随机" || Section == "本地音乐" && LocalView != "歌曲";
        if (!detail && (!local || _browseItem != null)) return false;
        if (detail)
        {
            var item = _browseItem!;
            var all = LocalItemTracks(item).OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber).ThenBy(t => t.Title).ToList();
            tracks.AddRange(item.Kind == "local-album" ? all : all.Skip(_songOffset).Take(PageSize));
            _songOffset += tracks.Count;
            more = _songOffset < all.Count;
            if (item.Kind == "local-folder")
            {
                var folders = ChildFolders(item.Title).ToList();
                items.AddRange(folders.Skip(_albumOffset).Take(PageSize));
                _albumOffset += items.Count;
                more |= _albumOffset < folders.Count;
            }
            return true;
        }
        string view = Section == "本地音乐" ? LocalView : Section;
        if (view is "最近播放") { tracks.AddRange(ListeningHistory.Where(h => h.Track.IsLocal).Select(h => h.Track).DistinctBy(t => t.Id)); return true; }
        var source = _localTracks.AsEnumerable();
        if (view == "收藏") source = source.Where(t => t.Starred != null);
        if (view is "专辑" or "歌手" or "流派" or "年份" or "文件夹")
        {
            var groups = view switch
            {
                "专辑" => source.GroupBy(t => LocalAlbumId(t)),
                "歌手" => source.SelectMany(t => t.ArtistNames.Select(a => (Name: a, Track: t))).GroupBy(p => p.Name, p => p.Track),
                "流派" => source.GroupBy(GenreName),
                "年份" => source.GroupBy(YearName),
                _ => source.GroupBy(t => Path.GetDirectoryName(t.LocalPath) ?? "", StringComparer.OrdinalIgnoreCase)
            };
            string kind = view switch
            {
                "专辑" => "local-album", "歌手" => "local-artist", "流派" => "local-genre",
                "年份" => "local-year", _ => "local-folder"
            };
            var all = groups.Select(g =>
            {
                if (view == "文件夹")
                    return FolderItem(g.Key, $"{g.Count()} 首歌曲 · {Path.GetDirectoryName(g.Key)}", g);
                var first = g.First();
                string title = view == "专辑" ? first.Album : g.Key;
                string id = view == "专辑" ? g.Key : "local:" + view + ":" + g.Key;
                string subtitle = view == "专辑"
                    ? string.Join(" · ", new[] { first.AlbumArtist.Length > 0 ? first.AlbumArtist : first.Artist,
                        first.Year > 0 ? first.Year.ToString() : "", $"{g.Count()} 首" }.Where(v => v.Length > 0))
                    : $"{g.Count()} 首歌曲";
                return new LibraryItem(id, title, subtitle, kind)
                {
                    GroupTracks = g.ToArray(),
                    LocalCoverPath = g.FirstOrDefault(t => t.EmbeddedCoverPath != null)?.EmbeddedCoverPath
                };
            }).OrderBy(i => i.Title).ToList();
            items.AddRange(all.Skip(_albumOffset).Take(PageSize)); _albumOffset += items.Count; more = _albumOffset < all.Count; return true;
        }
        var songs = (view == "最近添加" ? source.OrderByDescending(t => t.FileModifiedUtc) : view == "随机" ? source.OrderBy(t => t.Id) : source.OrderBy(t => t.Album).ThenBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber)).ToList();
        tracks.AddRange(songs.Skip(_songOffset).Take(PageSize)); _songOffset += tracks.Count; more = _songOffset < songs.Count; return true;
    }
    private async Task SearchServerPlaylistsAsync(List<LibraryItem> items, CancellationToken ct)
    {
        if (!Api.NavidromeConfigured) return;
        try
        {
            var root = await Api.CallSourceAsync("navidrome", "getPlaylists", ct);
            if (!root.TryGetProperty("playlists", out var lists)) return;
            var all = new List<LibraryItem>();
            Rows(lists, "playlist", "playlist", all);
            items.AddRange(all.Where(i => Contains(i.Title, _browseQuery)));
        }
        catch (ApiException) { Store.Log("WARNING", "此服务器暂不能搜索歌单"); }
    }
    private async Task<bool> FetchScopedSearchAsync(List<Track> tracks, List<LibraryItem> items, CancellationToken ct)
    {
        string scope = SearchScope, query = _browseQuery;
        int offset = _songOffset, albumOffset = _albumOffset, artistOffset = _artistOffset;
        bool more = false;
        if (scope is "本地音乐" or "全部来源" || scope == "当前来源" && IsLocalCatalog)
        {
            var all = _localTracks.Where(t => Contains($"{t.Title} {t.Artist} {t.Album}", query)).OrderBy(t => t.Title).ToList();
            tracks.AddRange(all.Skip(offset).Take(PageSize));
            more = all.Count > offset + PageSize;
            var albums = _localTracks.Where(t => t.Album.Length > 0 && Contains(t.Album,query))
                .GroupBy(LocalAlbumId).Select(g => new LibraryItem(g.Key,g.First().Album,
                    string.Join(" / ",g.Select(t => t.Artist).Distinct()),"local-album")
                    { GroupTracks = g.ToArray(), LocalCoverPath = g.FirstOrDefault(t => t.EmbeddedCoverPath != null)?.EmbeddedCoverPath }).ToList();
            var artists = _localTracks.SelectMany(t => t.ArtistNames.Select(name => (name,t)))
                .Where(pair => Contains(pair.name,query)).GroupBy(pair => pair.name)
                .Select(g => new LibraryItem("local:歌手:" + g.Key,g.Key,$"{g.Count()} 首歌曲","local-artist")
                    { GroupTracks = g.Select(p => p.t).ToArray(), LocalCoverPath = g.Select(p=>p.t.EmbeddedCoverPath).FirstOrDefault(path=>path!=null) }).ToList();
            items.AddRange(albums.Skip(albumOffset).Take(30));
            items.AddRange(artists.Skip(artistOffset).Take(30));
            more |= albums.Count > albumOffset + 30 || artists.Count > artistOffset + 30;
            if (offset == 0) items.AddRange(Playlists.Local.Where(p => Contains(p.Name,query))
                .Select(p => new LibraryItem(p.Id,p.Name,$"{p.Tracks.Count} 首歌曲 · 本地歌单","local-playlist") { LocalCoverPath = p.CoverPath }));
        }
        foreach (string source in new[] { "navidrome", "netease" })
        {
            if (!(scope == "全部来源" || scope == "Navidrome" && source == "navidrome" || scope == "网易云音乐" && source == "netease")) continue;
            if (source == "navidrome" && !Api.NavidromeConfigured) continue;
            try
            {
                var paging = new List<(string,string)> { ("query",query), ("songCount",PageSize.ToString()),
                    ("songOffset",offset.ToString()), ("albumCount","30"), ("albumOffset",albumOffset.ToString()),
                    ("artistCount","30"), ("artistOffset",artistOffset.ToString()) };
                if (source == "netease") { paging.Add(("playlistCount","30")); paging.Add(("playlistOffset",albumOffset.ToString())); }
                var root = await Api.CallSourceAsync(source, "search3", ct, paging.ToArray());
                ct.ThrowIfCancellationRequested();
                var songs = NavidromeApiClient.Tracks(root, "searchResult3");
                tracks.AddRange(songs); more |= songs.Count == PageSize;
                if (root.TryGetProperty("searchResult3", out var search))
                {
                    int start = items.Count;
                    Rows(search, "album", "album", items); Rows(search, "artist", "artist", items); Rows(search,"playlist","playlist",items);
                    more |= items.Skip(start).GroupBy(i => i.Kind).Any(g => g.Count() == 30);
                }
                if (source == "navidrome" && offset == 0) await SearchServerPlaylistsAsync(items,ct);
            }
            catch (ApiException) when (scope == "全部来源") { Store.Log("WARNING", "跨来源搜索的一个来源暂时不可用"); }
        }
        ct.ThrowIfCancellationRequested();
        _songOffset += PageSize; _albumOffset += 30; _artistOffset += 30;
        return more;
    }
}
