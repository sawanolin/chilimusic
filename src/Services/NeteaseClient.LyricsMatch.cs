using System.Text.RegularExpressions;

namespace ChiliMusic;

public sealed partial class NeteaseClient
{
    public async Task<List<Track>> SearchLyricsAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 120) return [];
        var root = await RequestAsync("/api/cloudsearch/pc", new() { ["s"] = query, ["type"] = 1, ["limit"] = 30, ["offset"] = 0, ["total"] = true }, ct);
        return root.TryGetProperty("result", out var result) ? Rows(result, "songs").Select(Song).ToList() : [];
    }
    private static string Normal(string value) => Regex.Replace(value.Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
    private static string[] Artists(string value) =>
        Regex.Split(value, @"\s*[/、;；&，,]\s*").Select(Normal).Where(a => a.Length > 0).Distinct().Order().ToArray();

    private static (string Title, string Artist) SearchTerms(Track track)
    {
        string artist = track.Artist.Trim();
        if (Normal(artist) is "" or "本地音乐" or "未知歌手" or "未知艺术家" or "unknown" or "unknownartist")
            artist = "";
        string title = track.Title.Trim();
        if (track.IsLocal && Normal(title) == Normal(Path.GetFileNameWithoutExtension(track.LocalPath!)))
        {
            title = Regex.Replace(title, @"^\d{1,3}(?:\s*[._-]\s*|\s+(?=.+\s-\s))(?=\S)", "");
            var parts = Regex.Split(title, @"\s+[-–—]\s+");
            if (parts.Length == 2 && artist.Length > 0)
            {
                if (Normal(parts[0]) == Normal(artist)) title = parts[1];
                else if (Normal(parts[1]) == Normal(artist)) title = parts[0];
            }
        }
        return (title, artist);
    }

    internal static string LyricsQuery(Track track)
    {
        var (title, artist) = SearchTerms(track);
        var query = (title + " " + artist).Trim();
        return query[..Math.Min(120, query.Length)];
    }

    private static List<Track> RankedMatches(Track original, IEnumerable<Track> candidates)
    {
        var (title, artist) = SearchTerms(original);
        string name = Normal(title), album = Normal(original.Album);
        if (name.Length == 0) return [];
        var artists = Artists(artist);
        var fileParts = Regex.Split(title, @"\s+[-–—]\s+").Select(Normal).ToArray();
        bool Matches(Track track)
        {
            if (original.Duration > 0 && (track.Duration <= 0 || Math.Abs(track.Duration - original.Duration) > 5)) return false;
            var credits = Artists(track.Artist);
            string song = Normal(track.Title);
            if (artists.Length != 0) return song == name && artists.All(credits.Contains);
            // Untagged local filenames often use either "artist - title" or the reverse.
            if (fileParts.Length == 2 && ((song == fileParts[0] && credits.Contains(fileParts[1])) ||
                                         (song == fileParts[1] && credits.Contains(fileParts[0])))) return true;
            return song == name && credits.Length > 0 && original.Duration > 0 && Math.Abs(track.Duration - original.Duration) <= 2;
        }

        var ranked = candidates.Where(t => (!original.IsNetease || t.Id != original.Id) && Matches(t))
            .OrderByDescending(t => album.Length > 0 && Normal(t.Album) == album)
            .ThenByDescending(t => Artists(t.Artist).SequenceEqual(artists))
            .ThenBy(t => original.Duration > 0 ? Math.Abs(t.Duration - original.Duration) : 0).ToList();
        if (ranked.Count == 0) return [];
        var best = ranked[0];
        var bestArtists = Artists(best.Artist);
        bool exactAlbum = album.Length > 0 && Normal(best.Album) == album;
        if (artists.Length == 0 && ranked.Any(t => !Artists(t.Artist).SequenceEqual(bestArtists))) return [];
        if (!exactAlbum && !bestArtists.SequenceEqual(artists) && ranked.Any(t => !Artists(t.Artist).SequenceEqual(bestArtists))) return [];
        // Other releases of the same recording can supply lyrics if the first result is blank.
        return ranked.Where(t => Normal(t.Title) == Normal(best.Title) && Artists(t.Artist).SequenceEqual(bestArtists)
                && (t == best || Math.Abs(t.Duration - best.Duration) <= 2))
            .DistinctBy(t => t.Id).Take(3).ToList();
    }

    internal static Track? ChooseLyricsMatch(Track original, IEnumerable<Track> candidates) =>
        RankedMatches(original, candidates).FirstOrDefault();

    internal async Task<List<Track>> FindLyricVersionsAsync(Track track, CancellationToken ct)
    {
        var query = LyricsQuery(track);
        if (query.Length == 0) return [];
        var matches = RankedMatches(track, await SearchLyricsAsync(query, ct));
        var (title, _) = SearchTerms(track);
        var simple = title.Replace(" - ", " ").Trim();
        if (matches.Count == 0 && simple != query && simple.Length is > 0 and <= 120)
            matches = RankedMatches(track, await SearchLyricsAsync(simple, ct));
        return matches;
    }

    public async Task<Track?> MatchLyricsAsync(Track track, CancellationToken ct) =>
        (await FindLyricVersionsAsync(track, ct)).FirstOrDefault();
}
