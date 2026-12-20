namespace ChiliMusic;

// Keep a reference to the original page where possible. Titles are neither unique
// nor safe to split on separators (artist names and album titles may contain them).
internal sealed record BrowseCrumb(string Label, string Section, BrowseState? Page = null,
    LibraryItem? Item = null, string? LocalView = null);

public sealed partial class PlayerViewModel
{
    internal IReadOnlyList<BrowseCrumb> BrowsePath()
    {
        string home = IsLocalCatalog ? "本地音乐" : "发现音乐";
        var root = new BrowseCrumb(CatalogName, home, LocalView: IsLocalCatalog ? "歌曲" : null);
        var path = new List<BrowseCrumb> { root };
        string SectionName(string section, string view) => section switch
        {
            "本地音乐" => view,
            "收藏" when IsNeteaseCatalog => "我喜欢的音乐",
            _ => section
        };
        if (_browseItem == null)
        {
            if (Section != home || IsLocalCatalog)
                path.Add(new(IsSearch ? $"搜索“{BrowseQuery}”" : SectionName(Section, LocalView), Section));
            return path;
        }

        // Follow the actual drill-down (including search and artist -> album), never a
        // chain of unrelated pages from the back stack or a different sidebar playlist.
        var parents = new List<BrowseState>();
        BrowseState? list = null;
        var child = _browseItem;
        foreach (var page in _browseHistory)
        {
            if (page.Item == null) { list = page; break; }
            if (child.Kind is "playlist" or "local-playlist" or "local-folder" ||
                page.Item.Kind == "local-folder" || page.Item.Kind == child.Kind) break;
            if (page.Item.Id == _browseItem.Id && page.Item.Kind == _browseItem.Kind) break;
            parents.Add(page);
            child = page.Item;
        }

        string category = child.Kind switch
        {
            "artist" or "local-artist" => "歌手",
            "playlist" or "local-playlist" => "歌单",
            "local-genre" => "流派",
            "local-year" => "年份",
            "local-folder" => "文件夹",
            _ => "专辑"
        };
        if (list?.Section == "搜索" && (list.Songs.Length > 0 || list.Albums.Any(a => a.Id == child.Id && a.Kind == child.Kind)))
        {
            path.Add(new($"搜索“{list.Query}”", "搜索", list));
            path.Add(new(category, category));
        }
        else if (list != null && (SectionName(list.Section, list.LocalView) == category ||
            list.Albums.Any(a => a.Id == child.Id && a.Kind == child.Kind)))
        {
            if (list.Section != home || IsLocalCatalog)
                path.Add(new(SectionName(list.Section, list.LocalView), list.Section, list));
        }
        else if (child.Kind.StartsWith("local-", StringComparison.Ordinal) && category is "流派" or "年份" or "文件夹")
            path.Add(new(category, "本地音乐", LocalView: category));
        else
            path.Add(new(category, category));

        foreach (var page in parents.AsEnumerable().Reverse())
            path.Add(new(page.Item!.DisplayTitle, page.Section, page, page.Item));

        if (_browseItem.Kind == "local-folder" && Path.IsPathFullyQualified(_browseItem.Title))
        {
            var directories = new Stack<DirectoryInfo>();
            for (var dir = new DirectoryInfo(_browseItem.Title).Parent; dir != null; dir = dir.Parent)
                directories.Push(dir);
            foreach (var dir in directories)
            {
                var folder = FolderItem(dir.FullName);
                path.Add(new(folder.DisplayTitle, folder.Title, Item: folder));
            }
        }
        path.Add(new(_browseItem.DisplayTitle, Section, Item: _browseItem));
        return path;
    }

    internal async Task OpenCrumbAsync(BrowseCrumb crumb)
    {
        bool Matches(BrowseState page) => crumb.Page != null ? ReferenceEquals(page, crumb.Page)
            : crumb.Item != null ? page.Item?.Kind == crumb.Item.Kind && page.Item.Id == crumb.Item.Id
            : page.Item == null && page.Section == crumb.Section &&
              (crumb.LocalView == null || page.LocalView == crumb.LocalView);
        var target = _browseHistory.FirstOrDefault(Matches);
        if (target != null)
        {
            // A jump is equivalent to walking back one level at a time. Forward must
            // still visit every skipped level in order, including its scroll position.
            _browseForward.Push(CaptureBrowseState());
            while (_browseHistory.TryPop(out var previous) && !ReferenceEquals(previous, target))
                _browseForward.Push(previous);
            Changed(nameof(CanGoBack));
            Changed(nameof(CanGoForward));
            await RestoreBrowseAsync(target);
            return;
        }
        if (crumb.LocalView != null)
        {
            Settings.LocalView = crumb.LocalView;
            Changed(nameof(LocalView));
        }
        await BrowseAsync(crumb.Section, item: crumb.Item);
    }
}
