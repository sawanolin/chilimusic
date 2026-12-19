using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace ChiliMusic;

internal static class PlayerVerification
{
    public static async Task RunAsync(App app, TaskbarService taskbar)
    {
        FeatureVerification.RequireIsolatedProfile();
        var tests = new Dictionary<string,string>();
        void Check(bool ok, string name) { tests[name] = ok ? "PASS" : "FAIL"; Store.Write("player-report.json",tests); }
        async Task Test(string title, Func<Task> run)
        {
            try { await run(); Check(true, title); }
            catch (Exception ex) { tests[title] = ex.ToString(); Store.Write("player-report.json",tests); }
        }
        try
        {
            var vm = app.Vm;
            app.ShowMain();
            var main = Application.Current.Windows.OfType<MainWindow>().First();
            main.Width = 1000; main.Height = 680;
            await Task.Delay(700);
            await Test("desktop", async () =>
            {
                await AppearanceVerification.VerifyDesktopAsync(main, "normal",Check);
                main.WindowState = WindowState.Maximized;
                await Task.Delay(550);
                Check(((Border)main.Content).CornerRadius.TopLeft == 0, "maximized");
                main.WindowState = WindowState.Normal;
                await Task.Delay(550);
                await AppearanceVerification.VerifyDesktopAsync(main, "restored",Check);
            });
            Check(taskbar.Embedded, "embedded");
            Store.Write("hits.json",taskbar.HitDiagnostics());
            taskbar.CaptureDesktop(Path.Combine(Store.Root,"bar.png"));
            app.CaptureTrayMenu(Path.Combine(Store.Root,"tray-menu.png"));
            var tray=Application.Current.Windows.OfType<TrayMenuWindow>().Single();
            Check(!UiVerification.FindAll<CheckBox>(tray).Any(b=>b.Content as string=="任务栏播放器"),"no tray toggle");
            async Task SaveTaskbar(bool enabled)
            {
                app.ShowSettings();
                var window=Application.Current.Windows.OfType<SettingsWindow>().Single();
                window.SettingsTabs.SelectedItem=window.SettingsTabs.Items.OfType<TabItem>().Single(t=>t.Header as string=="任务栏");
                await Task.Delay(200);
                window.UpdateLayout();
                var toggle=UiVerification.FindAll<CheckBox>(window).Single(b=>b.Content as string=="启用任务栏播放器");
                Check(toggle.IsChecked==vm.Settings.TaskbarEnabled,"initial state before "+enabled);
                toggle.IsChecked=enabled;
                UiVerification.Capture(window,Path.Combine(Store.Root,enabled ? "taskbar-on.png" : "taskbar-off.png"));
                window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(350);
                Check(!window.IsVisible && taskbar.Embedded==enabled &&
                    Store.Read("config.json",new AppSettings()).TaskbarEnabled==enabled,enabled ? "enabled" : "disabled");
                app.ShowMain();
            }
            await SaveTaskbar(false);
            await SaveTaskbar(true);
            if (Environment.GetCommandLineArgs().Contains("--qa-taskbar-only")) return;
            await Test("download transfer", VerifyDownloadAsync);
            await Test("download queue", DownloadVerification.RunAsync);
            vm.CatalogSource = "netease";
            await Task.Delay(2400);
            void Capture(string name) { main.UpdateLayout(); UiVerification.Capture(main, Path.Combine(Store.Root,name+".png")); }
            Capture("discover");
            await Test("download endpoint",async () =>
            {
                var root = await vm.Api.Netease.RequestAsync("/api/song/enhance/download/url/v1",
                    new() { ["id"]="33894312", ["level"]="standard", ["encodeType"]="mp3" }, eapi:true);
                if (!root.TryGetProperty("data",out var row)) throw new InvalidOperationException("未返回下载信息");
                tests["download response"] = row.ValueKind == JsonValueKind.Object ?
                    string.Join(",",row.EnumerateObject().Select(p=>p.Name)) + " code=" + NavidromeApiClient.Text(row,"code") : row.ValueKind.ToString();
            });
            await Test("hot", async () => Check((await vm.Api.Netease.HotSearchAsync(default)).Length > 0, "hot words"));
            await Test("navigation", async () =>
            {
                await vm.BrowseAsync("搜索","晴天");
                var song = vm.Results.First(s => s.Artists.Any(a => long.TryParse(a.Id.AsSpan(4), out long id) && id > 0));
                tests["firstArtist"] = vm.Results.First().Artists.FirstOrDefault()?.Id ?? "unknown";
                Check(vm.Library.Any(i => i.Kind == "artist") && vm.Library.Any(i => i.Kind == "album") &&
                    vm.Library.Any(i => i.Kind == "playlist"), "four groups");
                await Task.Delay(1000);
                Capture("search");
                foreach (var tab in main.SearchTabs.Children.OfType<Button>().ToArray())
                {
                    tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(220);
                    Check((string)tab.Content == vm.SearchCategory && (vm.ShowSongs ? main.TracksList.Items.Count : main.LibraryList.Items.Count) > 0,"tab "+tab.Content);
                }
                await Task.Delay(1650); Capture("playlists");
                var list = vm.Library.First(i => i.Kind == "playlist");
                await vm.BrowseAsync(list.Title, item:list);
                Check(vm.Results.Count > 0, "playlist details");
                await vm.GoBackAsync();
                Check(vm.SearchCategory == "歌单" && vm.BrowseQuery == "晴天","back to search");
                vm.SearchCategory = "歌曲";
                var musician = song.Artists.First(a => long.TryParse(a.Id.AsSpan(4), out long id) && id > 0);
                await vm.BrowseAsync(musician.Name,item:new(musician.Id,musician.Name,"歌手","artist"));
                Check(vm.Results.Count > 0 && vm.Library.Count > 0, "artist songs & albums");
                await Task.Delay(800);
                Capture("artist");
                main.ArtistTabs.Children.OfType<Button>().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(500);
                Capture("artist-albums");
                var album = vm.Library.First();
                await vm.BrowseAsync(album.Title,item:album);
                Check(vm.Results.Count > 0,"album songs");
                await Task.Delay(750);
                Capture("album");
                await vm.GoBackAsync(); main.UpdateLayout();
                Check(main.LibraryList.IsVisible,"artist tab restored");
                await vm.GoForwardAsync();
                Check(vm.BrowseItem?.Id == album.Id,"forward");
                await vm.GoBackAsync(); await vm.GoBackAsync();
                await vm.ClearSearchAsync();
                Check(vm.Section == "发现音乐", "clear");
            });
            foreach (var name in new[]{"排行榜","精品歌单","推荐歌单","歌手","专辑"})
                await Test("open "+name, async () => { await vm.BrowseAsync(name); Check(vm.Library.Count>0,name+" data"); });
            await Test("signed out download", async () =>
            {
                await vm.Offline.DownloadAsync([new Track {Id="ncm:123",Title="测试"}]);
                Check(vm.Offline.Tasks.Last().State == "失败" && vm.Offline.Tasks.Last().Error.Contains("登录"), "requires account");
            });
            app.ShowTools("离线");
            await Task.Delay(350);
            UiVerification.Capture(Application.Current.Windows.OfType<MusicToolsWindow>().First(),Path.Combine(Store.Root,"downloads.png"));
        }
        catch (Exception ex) { tests["unexpected"] = ex.ToString(); }
        finally { Store.Write("player-report.json", tests); app.Exit(); }
    }

    private static async Task VerifyDownloadAsync()
    {
        byte[] data = new byte[64000]; Random.Shared.NextBytes(data);
        var checksum = Convert.ToHexString(MD5.HashData(data));
        var row = new { id=123, url="https://example.music.126.net/file.mp3", code=200, type="mp3", size=data.Length, md5=checksum };
        var info = NeteaseClient.ParseDownload(JsonSerializer.SerializeToElement(new { data = row }),"ncm:123",data.Length);
        foreach (var rejected in new object[] { row with { id=456 }, row with { code=403 }, row with { url="https://example.org/file" },
            row with { type="ncm" }, row with { size=999999 }, row with { md5="" } })
        {
            try { NeteaseClient.ParseDownload(JsonSerializer.SerializeToElement(new { data=rejected }),"ncm:123",data.Length); }
            catch (ApiException) { continue; }
            throw new InvalidOperationException("下载响应校验未生效");
        }
        string path = Path.Combine(Store.Root,"fixture.bin");
        using var timeout = new CancellationTokenSource();
        await File.WriteAllBytesAsync(path,data[..1024]);
        await NeteaseClient.WriteDownloadAsync(info,new MemoryStream(data[1024..]),path,1024,null,timeout);
        if (!(await File.ReadAllBytesAsync(path)).SequenceEqual(data)) throw new InvalidOperationException("下载续传内容不一致");
        data[40] ^= 1;
        try { await NeteaseClient.WriteDownloadAsync(info,new MemoryStream(data),path,0,null,timeout); }
        catch (ApiException) { return; }
        throw new InvalidOperationException("错误内容未被拒绝");
    }
}
