using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChiliMusic;

internal static class RemoteVerification
{
    internal static async Task RunAsync(App app, TaskbarService taskbar)
    {
        FeatureVerification.RequireIsolatedProfile(); var vm = app.Vm; var report = new Dictionary<string, object>();
        void Record(string name, object value) { report[name] = value; Store.Write("remote-verification.json", report); }
        void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); }
        try
        {
            var wave = Path.Combine(Store.Root, "phone.wav");
            using (var file = File.Create(wave)) using (var writer = new BinaryWriter(file)) { const int size = 44100 * 2 * 40; writer.Write("RIFF"u8.ToArray()); writer.Write(size + 36); writer.Write("WAVEfmt "u8.ToArray()); writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(44100); writer.Write(88200); writer.Write((short)2); writer.Write((short)16); writer.Write("data"u8.ToArray()); writer.Write(size); for (int i = 0; i < 44100 * 40; i++) writer.Write((short)(Math.Sin(i * 2 * Math.PI * 440 / 44100) * 600)); }
            if (!vm.Settings.Mute) vm.ToggleMute(); vm.Volume=0; vm.Settings.Mode = PlayMode.Sequential;
            await vm.LocalLibrary.InitializeAsync(); await vm.LocalLibrary.ImportAsync([wave]);
            var local = vm.LocalLibrary.Snapshot.First(t => t.LocalPath == wave); local.Title = "夜晚散步 · 一个很长的中文歌名与英文 Mixed Title"; local.Artist = "chilimusic"; local.Album = "本地音乐";
            vm.ReplaceQueue([local, new Track { Id = "qa2", Title = "第二首 <script>alert(1)</script>", Artist = "中文歌手与英文 Artist", Album = "手机播放验证", LocalPath = wave, Suffix = "wav", Duration = 40 }]); await vm.PlayAsync(0); await Task.Delay(1200); vm.PausePlayback();
            Check(NeteaseClient.FavoriteOrder(["6","8","2","4","2"],["4","2","1","2","6"]).SequenceEqual(["4","2","6","8"]),
                "liked playlist order, duplicates, missing or removed entries");
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_QA_GAIN") == "1")
            {
                vm.Volume=68; vm.Tune("exclusive",1);
                Check(vm.Volume<=10 && vm.Player.Get("audio-exclusive")=="yes","first exclusive output");
                foreach(double gain in new double[]{0,37.5,100,42})
                {
                    vm.Volume=gain;
                    Check(Math.Abs(vm.Player.Volume-gain)<.01,"exclusive software gain");
                }
                vm.Tune("exclusive",0); Check(vm.Volume==68,"shared volume restored");
                vm.Tune("exclusive",1); Check(vm.Volume==42,"exclusive volume restored");
                vm.Tune("exclusive",0); vm.Volume=0;
                Record("exclusiveGain","PASS");
            }
            var shared = IPAddress.Parse("100.64.0.10");
            Check(LanNetworks.SameSharedSubnet(shared, IPAddress.Parse("100.64.1.1"), 23) &&
                !LanNetworks.SameSharedSubnet(shared, IPAddress.Parse("100.64.2.1"), 23) &&
                !LanNetworks.SameSharedSubnet(shared, IPAddress.Parse("100.64.0.2"), 10), "shared Wi-Fi subnet scope");
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_QA_EXPECT_RESUME") == "1")
                Check(app.Remote.ResumeOnLaunch && app.Remote.Devices > 0, "restore remote on player restart");
            app.Remote.Start(47833,true); var origin = "http://127.0.0.1:" + app.Remote.Port;
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_QA_ANDROID") == "1")
            {
                var folder=Path.Combine(Store.Root,"formats");
                await vm.LocalLibrary.ImportAsync(Directory.GetFiles(folder));
                var music=vm.LocalLibrary.Snapshot.Where(t=>Path.GetDirectoryName(t.LocalPath)==folder).OrderBy(t=>t.LocalPath).ToArray();
                Check(music.Length>=4,"test tracks");
                vm.ReplaceQueue(music); await vm.PlayAsync(0); await Task.Delay(650); vm.PausePlayback();
                File.WriteAllText(Path.Combine(Store.Root,"test-pair.txt"),app.Remote.PairCode);
                for (int i=0;i<1200 && !File.Exists(Path.Combine(Store.Root,"finished"));i++) await Task.Delay(1000);
                return;
            }
            var cookie = new CookieContainer(); using var http = new HttpClient(new HttpClientHandler { UseProxy = false, CookieContainer = cookie }) { BaseAddress = new Uri(origin), Timeout = TimeSpan.FromSeconds(20) };
            string token = "";
            async Task<HttpResponseMessage> Send(string path, object? body = null, bool auth = true, string? requestOrigin = null)
            {
                var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
                if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                if (auth && token.Length > 0) request.Headers.Add("X-Chili-Token", token); request.Headers.Add("Origin", requestOrigin ?? origin);
                var response = await http.SendAsync(request); request.Dispose(); return response;
            }
            using (var unauth = await Send("/api/state", auth: false)) Check(unauth.StatusCode == HttpStatusCode.Unauthorized, "unpaired control");
            using (var wrong = await Send("/api/pair", new { code = "000000" }, false)) Check(wrong.StatusCode == HttpStatusCode.Unauthorized, "bad pairing");
            using (var foreign = await Send("/api/pair", new { code = app.Remote.PairCode }, false, "http://evil.invalid")) Check(foreign.StatusCode == HttpStatusCode.Forbidden, "cross-origin pairing");
            using (var paired = await Send("/api/pair", new { code = app.Remote.PairCode }, false)) { Check(paired.IsSuccessStatusCode, "pairing"); using var json = JsonDocument.Parse(await paired.Content.ReadAsStringAsync()); token = json.RootElement.GetProperty("token").GetString()!; Check(paired.Headers.GetValues("Set-Cookie").Single().Contains("HttpOnly; SameSite=Strict"), "audio cookie protection"); }
            JsonElement snapshot;
            using (var response = await Send("/api/state")) { using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); snapshot = json.RootElement.Clone(); }
            string text = snapshot.ToString(); foreach (string sensitive in new[] { vm.Settings.Server, vm.Settings.Username, vm.Password, wave }.Where(s => s.Length >= 5)) Check(!text.Contains(sensitive), "private information in remote state");
            string key = snapshot.GetProperty("current").GetProperty("key").GetString()!;
            using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/audio?key=" + key)) { request.Headers.Range = new(0, 63); using var response = await http.SendAsync(request); Check(response.StatusCode == HttpStatusCode.PartialContent && (await response.Content.ReadAsByteArrayAsync()).Length == 64, "audio byte ranges"); }
            async Task<JsonElement> Command(object value) { using var response = await Send("/api/command", value); Check(response.IsSuccessStatusCode, "command " + JsonSerializer.Serialize(value)); using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()); return json.RootElement.Clone(); }
            snapshot = await Command(new { action = "output-phone" }); Check(vm.MobileOutput && vm.Player.IsIdle, "desktop must be silent for phone output");
            await Command(new { action = "play" }); Check(vm.MobilePlaying, "phone play"); await Command(new { action = "phone-position", key, value = 7.5 }); Check(Math.Abs(vm.Position - 7.5) < .1, "phone position");
            await Command(new { action = "pause" }); Check(!vm.MobilePlaying, "phone pause"); await Command(new { action = "seek", value = 12.0 }); Check(Math.Abs(vm.Position - 12) < .1, "phone seek");
            await Command(new { action = "output-computer", value = 12.0 }); await Task.Delay(900); Check(!vm.MobileOutput && vm.Player.IsPaused && vm.Player.Position > 10, "resume computer position while paused");
            await Command(new { action = "volume", value = 14.0 }); Check(vm.Volume == 14, "volume"); await Command(new { action = "mode" }); Check(vm.Settings.Mode == PlayMode.RepeatAll, "play mode");
            int revision = snapshot.GetProperty("revision").GetInt32(); await Command(new { action = "queue-move", revision, index = 0, to = 1 });
            using (var stale = await Send("/api/command", new { action = "queue-remove", revision, index = 0 })) Check(stale.StatusCode == HttpStatusCode.Conflict, "stale queue guard");
            using (var localResults = await Send("/api/library?source=local&query=%E5%A4%9C%E6%99%9A")) Check(localResults.IsSuccessStatusCode && !(await localResults.Content.ReadAsStringAsync()).Contains(wave), "local library privacy");
            await Command(new { action = "favorite-track", key, value = true });
            await Command(new { action = "favorite-track", key, value = true });
            Check(local.Starred != null, "idempotent favorite");
            await Command(new { action = "favorite-track", key, value = false });
            Check(local.Starred == null, "remove favorite");
            using (var invalid = await Send("/api/command", new { action = "playlist-add", key, playlist = "unknown" }))
                Check(invalid.StatusCode == HttpStatusCode.BadRequest, "invalid playlist blocked");
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_QA_PUBLIC_CATALOG") == "1" && !vm.Api.Netease.LoggedIn)
            {
                async Task<JsonElement> ReadPage(string path)
                {
                    using var resp = await Send(path);
                    Check(resp.IsSuccessStatusCode, "catalog " + resp.StatusCode);
                    using var page = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    return page.RootElement.Clone();
                }
                var search = await ReadPage("/api/library?source=netease&query=Altair&kind=song");
                Check(search.GetProperty("tracks").GetArrayLength() > 0, "public song search");
                var picks = (await ReadPage("/api/library?source=netease&view=picks")).GetProperty("albums");
                var detail = await ReadPage("/api/album?key=" + picks[0].GetProperty("key").GetString());
                Check(detail.GetProperty("tracks").GetArrayLength() > 0, "playlist detail");
                Record("publicCatalog", new { Search = search.GetProperty("tracks").GetArrayLength(),
                    Covers = search.GetProperty("tracks").EnumerateArray().Count(t => t.GetProperty("cover").GetBoolean()),
                    Picks = picks.GetArrayLength(), Songs = detail.GetProperty("total").GetInt32() });
            }
            await Command(new { action = "output-phone" }); await Command(new { action = "play" }); vm.SetSleep(0, true);
            snapshot = await Command(new { action = "phone-ended", key }); Check(!vm.MobilePlaying, "phone sleep after current");
            await Command(new { action = "play" }); int beforeNext = vm.Index;
            await Command(new { action = "phone-ended", key }); Check(vm.Index != beforeNext, "phone automatic next");
            int afterNext = vm.Index; await Command(new { action = "phone-ended", key }); Check(vm.Index == afterNext, "ignore stale phone ended");
            await Command(new { action = "output-computer" }); await Command(new { action = "pause" });
            foreach (string path in new[] { "/", "/app.js", "/style.css" }) using (var asset = await Send(path, auth: false)) Check(asset.IsSuccessStatusCode && asset.Headers.Contains("Content-Security-Policy"), "embedded web assets");
            foreach (string invalid in new[] { "GET /api/state HTTP/1.1\r\nHost: evil.invalid\r\n\r\n", "POST /api/pair HTTP/1.1\r\nHost: 127.0.0.1:" + app.Remote.Port + "\r\nContent-Length: 9000\r\n\r\n", "POST /api/pair HTTP/1.1\r\nHost: 127.0.0.1:" + app.Remote.Port + "\r\nContent-Length: 0\r\nContent-Length: 0\r\n\r\n", "POST /api/pair HTTP/1.1\r\nHost: 127.0.0.1:" + app.Remote.Port + "\r\nTransfer-Encoding: chunked\r\n\r\n" })
            {
                using var client = new TcpClient(); await client.ConnectAsync(IPAddress.Loopback, app.Remote.Port); var stream = client.GetStream(); await stream.WriteAsync(Encoding.ASCII.GetBytes(invalid)); byte[] bytes = new byte[512]; int count = await stream.ReadAsync(bytes); string response = Encoding.ASCII.GetString(bytes, 0, count); Check(response.StartsWith("HTTP/1.1 400") || response.StartsWith("HTTP/1.1 403"), "invalid HTTP request rejected");
            }
            for (int attempt = 0; attempt < 6; attempt++) using (var bad = await Send("/api/pair", new { code = "000000" }, false)) { if (attempt == 5) Check(bad.StatusCode == (HttpStatusCode)429, "pairing attempt limit"); }
            app.Remote.ResetPairing(); using (var revoked = await Send("/api/state")) Check(revoked.StatusCode == HttpStatusCode.Unauthorized, "revoke devices");
            async Task PairBrowser()
            {
                using var paired = await Send("/api/pair", new { code = app.Remote.PairCode, browser = true }, false);
                using var json = JsonDocument.Parse(await paired.Content.ReadAsStringAsync());
                token = json.RootElement.GetProperty("token").GetString()!;
                string header = paired.Headers.GetValues("Set-Cookie").Single();
                Check(token == "browser" && header.Contains("HttpOnly; SameSite=Strict; Max-Age=31536000"), "remembered browser");
            }
            await PairBrowser();
            using (var bare = await Send("/api/state", auth:false)) Check(bare.StatusCode == HttpStatusCode.Unauthorized, "cookie alone cannot control");
            using (var restored = await Send("/api/state")) Check(restored.IsSuccessStatusCode && app.Remote.Devices == 1, "restore browser");
            using (var loggedOut = await Send("/api/logout", new { })) Check(loggedOut.Headers.GetValues("Set-Cookie").Single().Contains("Max-Age=0"), "forget browser cookie");
            using (var afterLogout = await Send("/api/state")) Check(afterLogout.StatusCode == HttpStatusCode.Unauthorized && app.Remote.Devices == 0, "browser logout");
            await PairBrowser();
            string appToken;
            using (var paired = await Send("/api/pair", new { code = app.Remote.PairCode }, false))
            {
                using var data = JsonDocument.Parse(await paired.Content.ReadAsStringAsync());
                appToken = data.RootElement.GetProperty("token").GetString()!;
            }
            Check(app.Remote.Devices == 2 && app.Remote.ResumeOnLaunch, "remember app and web");
            Check(!File.ReadAllText(Path.Combine(Store.Root,"remote-pairings.json")).Contains(appToken), "no plaintext device token");
            app.Remote.Stop();
            Check(!app.Remote.ResumeOnLaunch && app.Remote.Devices == 2, "manual stop retains both devices");
            using (var saved = new RemoteControlService(vm))
                Check(!saved.ResumeOnLaunch && saved.Devices == 2, "manual stop stays off after reload");
            app.Remote.Start(47833, true);
            using (var saved = new RemoteControlService(vm))
                Check(saved.ResumeOnLaunch && saved.Devices == 2, "manual enable resumes on launch");
            using (var web = await Send("/api/state")) Check(web.IsSuccessStatusCode, "browser after stop/start");
            token = appToken;
            using (var native = await Send("/api/state")) Check(native.IsSuccessStatusCode, "app after stop/start");
            using (var logout = await Send("/api/logout", new { })) Check(logout.IsSuccessStatusCode, "app logout");
            using (var native = await Send("/api/state")) Check(native.StatusCode == HttpStatusCode.Unauthorized, "app revoked");
            token = "browser";
            using (var web = await Send("/api/state")) Check(web.IsSuccessStatusCode && app.Remote.Devices == 1, "app logout preserves web");
            app.Remote.ResetPairing();
            using (var afterReset = await Send("/api/state")) Check(afterReset.StatusCode == HttpStatusCode.Unauthorized, "browser pairing reset");
            using (var saved = new RemoteControlService(vm))
                Check(!saved.ResumeOnLaunch && saved.Devices == 0, "reset persists");
            Record("devicePersistence", "PASS");
            Record("browserPairing", "PASS");
            Record("remoteProtocol", "PASS");
            if (Environment.GetEnvironmentVariable("CHILIMUSIC_QA_PROTOCOL_ONLY") == "1") return;
            if (vm.Api.Configured)
            {
                var songs = await vm.Api.RandomAsync(); var serverTrack = songs.FirstOrDefault(t => t.Suffix == "flac") ?? songs.FirstOrDefault();
                if (serverTrack != null) { vm.ReplaceQueue([serverTrack, local]); await vm.PlayAsync(0); await Task.Delay(1800); vm.PausePlayback(); Record("serverPlayback", "PASS"); }
            }
            var palettes = new List<object>(); app.ShowMain(); var main = Application.Current.Windows.Cast<Window>().OfType<MainWindow>().First();
            void Capture(FrameworkElement element, string name) => UiVerification.Capture(element, Path.Combine(Store.Root, name + ".png"));
            void WindowCheck(Window window, string name)
            {
                if (window is MiniPlayerWindow small)
                {
                    Check(small.Frame.Clip is RectangleGeometry c && c.RadiusX==small.FrameEdge.CornerRadius.TopLeft,"mini corner clip");
                }
                else if (window is DesktopLyricsWindow)
                {
                    Check(window.AllowsTransparency && window.Background is SolidColorBrush { Color.A: 0 } &&
                        window.Content is Grid { ActualWidth: > 0, ActualHeight: > 0 } lyrics && lyrics.RowDefinitions.Count == 3,
                        "transparent desktop lyric surface " + name);
                }
                else
                {
                    Check(window.Content is Border, "window surface " + name);
                    var surface=(Border)window.Content;
                    const double radius = 10;
                    Check(surface.CornerRadius.TopLeft==radius && surface.CornerRadius.BottomRight==radius,"window radius "+name);
                    Check(surface.Child is FrameworkElement content && content.Clip is RectangleGeometry clip &&
                        clip.RadiusX==radius-surface.BorderThickness.Left && Math.Abs(clip.Rect.Width-content.ActualWidth)<1,"window inner clipping "+name);
                }
                foreach(var button in UiVerification.FindAll<Button>(window).Where(b=>b.IsVisible && b.Content is string && b.ActualWidth>0))
                    Check(button.ActualHeight>=Math.Min(24,double.IsNaN(button.Height)?24:button.Height)-1,"button height "+name+" "+button.Content);
                Capture(window, name);
            }
            if (Environment.GetCommandLineArgs().Contains("--qa-link"))
            {
                using (var paired = await Send("/api/pair", new { code = app.Remote.PairCode }, false)) { Check(paired.IsSuccessStatusCode, "pairing"); using var json = JsonDocument.Parse(await paired.Content.ReadAsStringAsync()); token = json.RootElement.GetProperty("token").GetString()!; Check(paired.Headers.GetValues("Set-Cookie").Single().Contains("HttpOnly; SameSite=Strict"), "audio cookie protection"); }
                vm.Stop(); await Task.Delay(250);
                using(var s=File.Create(Path.Combine(Store.Root,"reference.wav"))) PlayerViewModel.WriteProbe(s);
                vm.Volume=85; vm.Tune("exclusive",1); Check(vm.Volume==10 && vm.Player.Volume<=10,"exclusive limit");
                vm.Volume=75.5; Check(vm.Volume==75.5,"manual exclusive volume");
                vm.Tune("exclusive",0); vm.Volume=0;
                var desk=new ListeningWindow(vm) { Owner=main }; desk.Show();
                async Task Tune(string operation,int index=0,double value=0,double gain=0,double q=1)
                    => await Command(new { action="tune",operation,index,value,gain,q,revision=vm.TuningRevision });
                await Tune("seat",1); await Tune("correct",1,2.5,3.5); await Task.Delay(420);
                Capture(desk,"speaker"); Check(vm.Player.Get("af").Contains("FL") && vm.Player.Get("af").Contains("FR"),"L/R");
                using(var test=new MpvPlayerService(new AppSettings{Volume=0},true))
                {
                    test.Set("af",vm.Player.Get("af")); test.Load(Path.Combine(Store.Root,"reference.wav")); await Task.Delay(600);
                    Check(!test.IsIdle && test.Position>0 && test.Get("af").Contains("FR"),"stereo probe playback");
                }
                await Tune("seat",2); await Tune("curve",1); await Tune("band",6,5500,2.5,.8); await Task.Delay(460);
                Capture(desk,"phones"); Check(vm.Player.Get("af").Contains("5500") && vm.Room.Phones.Headroom==2.5,"parametric EQ");
                await Tune("undo"); Check(vm.Room.Phones.Headroom==0,"undo"); await Tune("band",6,5600,-.5,1.1); await Tune("copy");
                await Tune("curve",0); Check(vm.Room.Phones.A[6].Gain==-.5,"copy curve");
                await Tune("bypass"); Check(vm.Player.Get("af").Length==0,"bypass"); await Tune("reset");
                await Tune("seat",0); Check(vm.Room.Speaker.Left==null,"independent seats");
                desk.Close(); Record("listening","PASS");
                var fixtures=new List<Track>();
                for(int i=0;i<6;i++)
                {
                    string title=new[]{"暮色","月光","海岸","松林","远山","岛屿"}[i];
                    var cover=AppearanceVerification.Artwork(i,title);
                    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(cover));
                    string path=Path.Combine(Store.Root,"wall-"+i+".png");
                    using(var file=File.Create(path)) png.Save(file);
                    fixtures.Add(new Track { Id="w"+i, LocalPath=wave, EmbeddedCoverPath=path, Title=title,Artist="chilimusic",Duration=40 });
                }
                vm.ReplaceQueue(fixtures); await vm.PlayAsync(0); await Task.Delay(850);
                var lyricFile=Path.Combine(Store.Root,"stage.lrc");
                await File.WriteAllTextAsync(lyricFile,"[00:00.00]山影落在水面上\n[00:10.00]我等一盏灯慢慢亮起来\n[00:20.00]暮色穿过河岸");
                await vm.ImportLyricsAsync(lyricFile);
                double startAngle=main.RecordSpin.Angle; await Task.Delay(600);
                Check(!SystemParameters.ClientAreaAnimation || Math.Abs(main.RecordSpin.Angle-startAngle)>0.1,"record rotates");
                vm.PausePlayback(); await Task.Delay(450);
                double paused=main.RecordSpin.Angle; await Task.Delay(380);
                Check(Math.Abs(main.RecordSpin.Angle-paused)<.05,"rotation paused");
                Check(UiVerification.FindAll<TextBlock>(main.StageLyrics).Count(t=>t.Text.Length>0)==2,"lyric pair");
                vm.Cover=AppearanceVerification.Artwork(0,"暮色");
                Check(main.StageActive,"automatic remote stage"); await Command(new {action="wall-open"}); await Task.Delay(500);
                var mirror=(await Command(new {action="wall-pause"})).GetProperty("wall");
                if (!SystemParameters.HighContrast)
                    Check(mirror.GetProperty("tones").GetArrayLength()==4,"wall colours shared with phone");
                int generation=mirror.GetProperty("generation").GetInt32();
                await Command(new {action="wall-pan",value=1.375,generation});
                Check(Math.Abs(main.WallPosition/(main.StageWall.ActualWidth*1.5)-1.375)<.001,"remote drag");
                using(var slice=await Send("/api/wall?panel=1")) Check(slice.IsSuccessStatusCode && !(await slice.Content.ReadAsStringAsync()).Contains(wave),"wall slice");
                Record("wall","PASS"); await Task.Delay(500); Capture(main,"wall");
                if (Environment.GetCommandLineArgs().Contains("--qa-stage"))
                {
                    Theme.Apply("sonora_dark"); await Task.Delay(350); Capture(main,"wall-dark");
                    vm.Cover=AppearanceVerification.Artwork(4,"远山");
                    await Task.Delay(1100); Capture(main,"wall-warm");
                    // Isolate the cover from the background and check its opacity towards the edge.
                    Capture(main.StageArtwork,"artwork");
                    using var pixels=new System.Drawing.Bitmap(Path.Combine(Store.Root,"artwork.png"));
                    int cx=pixels.Width/2, cy=pixels.Height/2;
                    foreach (var (dx,dy) in new[]{(1,0),(-1,0),(0,1),(0,-1)})
                    {
                        int Alpha(int r)=>pixels.GetPixel(cx+dx*r,cy+dy*r).A;
                        int radius=Math.Min(cx,cy)-1;
                        Check(Alpha(0)>245 && Alpha(radius)<4,"cover fades to transparent");
                        Check(Alpha(radius*4/5) is >75 and <180,"cover feather width");
                        for(int r=radius/2;r<radius;r++)
                            Check(Math.Abs(Alpha(r)-Alpha(r+1))<=6,"no sharp edge in cover fade");
                    }
                    Record("coverFade","PASS");
                    Check(PlaybackSeekSlider.PreviewAt(vm,14).SequenceEqual(new[]{"0:14","山影落在水面上","我等一盏灯慢慢亮起来","暮色穿过河岸"}),"seek preview");
                    using (var waveResponse=await Send("/api/wave"))
                    {
                        var data=JsonDocument.Parse(await waveResponse.Content.ReadAsStringAsync()).RootElement;
                        Check(data.GetProperty("peaks").GetArrayLength()==128,"real waveform");
                    }
                    Record("preview","PASS");
                    await Command(new {action="wall-locate"});
                    Check(Math.Abs(main.WallPosition+main.StageWall.ActualHeight/2-main.StageWall.ActualWidth/2)<1,"locate");
                    await Command(new {action="quick-seat",index=1,revision=vm.TuningRevision});
                    Check(vm.Room.Seat==1 && vm.Player.Get("af").Contains("FL"),"quick seat");
                    await Command(new {action="quick-seat",index=0,revision=vm.TuningRevision});
                    Record("locateAndSeats","PASS");
                    if (Environment.GetCommandLineArgs().Contains("--qa-pool"))
                    {
                        var wide=main.Width;
                        var tall=main.Height;
                        var longLyrics=Path.Combine(Store.Root,"long-stage.lrc");
                        string firstLine="越过灯火渐渐熄灭的街道，我们沿着星光和海岸线，一直走到黎明升起的地方";
                        string secondLine="Through the slowly fading city lights, we followed the shoreline until the sky turned gold again";
                        await File.WriteAllTextAsync(longLyrics,$"[00:00.00]{firstLine}\n[00:12.00]{secondLine}");
                        await vm.ImportLyricsAsync(longLyrics);
                        await Task.Delay(850);
                        foreach(var (w,h) in new[]{(900,610),(1200,800)})
                        {
                            main.Width=w; main.Height=h; await Task.Delay(450);
                            main.UpdateLayout();
                            Capture(main,"stage-wrap-"+w);
                            var rows=UiVerification.FindAll<TextBlock>(main.StageLyrics).ToArray();
                            Check(rows.Length==2 && rows[0].Text==firstLine && rows[1].Text==secondLine,"both full sentences");
                            foreach(var row in rows)
                            {
                                var bounds=row.TransformToAncestor(main.StageLyrics).TransformBounds(new Rect(row.RenderSize));
                                Check(row.TextWrapping==TextWrapping.Wrap && row.TextTrimming==TextTrimming.None &&
                                    bounds.Width>0 && bounds.Height>0 && bounds.Top>=-1 && bounds.Bottom<=main.StageLyrics.ActualHeight+1 &&
                                    bounds.Left>=-1 && bounds.Right<=main.StageLyrics.ActualWidth+1,"lyrics fully visible "+w);
                            }
                        }
                        Record("longLyrics","PASS");
                        main.Width=wide; main.Height=tall;
                        await vm.ImportLyricsAsync(lyricFile);
                        await Task.Delay(740);
                        main.Activate();
                        var start=vm.Position;
                        var pool=(await Command(new {action="pool-open"})).GetProperty("wall").GetProperty("pool");
                        int gen=pool.GetProperty("generation").GetInt32();
                        for(int n=0;n<200 && main.PoolActive && main.PoolBrowser==null;n++) await Task.Delay(150);
                        var web=main.PoolBrowser??throw new Exception("pool did not initialize");
                        async Task Snapshot(string name)
                        {
                            using var stream=File.Create(Path.Combine(Store.Root,name+".png"));
                            await web.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,stream);
                        }
                        await Task.Delay(1200);
                        async Task<string> SceneStatus() => await web.ExecuteScriptAsync(
                            "[document.visibilityState,innerWidth,innerHeight,document.querySelector('.display').width,document.querySelector('.depth input').value]");
                        Record("poolStart",await SceneStatus());
                        await Snapshot("pool-table"); Capture(main,"pool-shell");
                        using(var art=await Send("/api/pool-art?index=0&generation="+gen))
                            Check(art.IsSuccessStatusCode && (await art.Content.ReadAsStringAsync()).Contains("data:image/jpeg"),"pool sleeve");
                        await Command(new {action="pool-frame",generation=gen,x=0,y=0,z=1,anchor=0,key="0,0",level=1,slow=false,still=false,sender=1});
                        await Task.Delay(1380);await Snapshot("pool-rise");
                        for(int n=0;n<55 && await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber")!="1000";n++) await Task.Delay(160);
                        Record("poolEnd",await SceneStatus());
                        await Snapshot("pool-surface");
                        Check(await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber")=="1000","pool surface");
                        Check(await web.ExecuteScriptAsync("document.querySelector('.song').textContent.length")=="2","pool title");
                        Check(await web.ExecuteScriptAsync("document.querySelectorAll('#tidal-room button').length>0 && [...document.querySelectorAll('#tidal-room button')].filter(b=>b.offsetWidth).length===5")=="true","minimal pool controls");
                        async Task ClickDisc()
                        {
                            var center=JsonDocument.Parse(await web.ExecuteScriptAsync("[innerWidth/2,innerHeight/2-52]")).RootElement;
                            foreach (var type in new[]{"mousePressed","mouseReleased"})
                                await web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",JsonSerializer.Serialize(new {
                                    type,x=center[0].GetDouble(),y=center[1].GetDouble(),button="left",clickCount=1 }));
                        }
                        await ClickDisc();
                        await Task.Delay(1150); await Snapshot("pool-sink");
                        for(int n=0;n<55 && await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber")!="0";n++) await Task.Delay(160);
                        Check(await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber")=="0","pool sink");
                        main.WindowState=WindowState.Minimized;
                        await Task.Delay(650);
                        main.WindowState=WindowState.Normal;
                        main.Activate();
                        await Task.Delay(650);
                        await ClickDisc();
                        for(int n=0;n<50 && await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber")=="0";n++) await Task.Delay(150);
                        Check(await web.ExecuteScriptAsync("document.querySelector('.depth input').valueAsNumber>0")=="true","pool restored after minimize");
                        Record("poolRestore","PASS");
                        Check(vm.Index==0 && vm.Player.IsPaused && Math.Abs(start-vm.Position)<.1,"preserve playback");
                        await Command(new {action="pool-close"}); await Task.Delay(400);
                        Check(main.WallActive,"back to wall");
                        vm.BindSeat(new AudioDevice("","保持当前设备"),3);
                        vm.QuickSeat(0);
                        Check(main.PoolActive,"seat view");
                        vm.BindSeat(new AudioDevice("","保持当前设备"),2);
                        vm.QuickSeat(0);
                        Check(!main.PoolActive && main.StageActive,"seat restores stage");
                        vm.BindSeat(new AudioDevice("","保持当前设备"),0);
                        Record("pool","PASS");
                    }
                    app.Remote.ResetPairing();
                    Check(!main.StageActive, "pairing stop restores library");
                    long queueCount=vm.Queue.Count;
                    var song=vm.Current;
                    var position=vm.Position;
                    main.Width=940; main.Height=640;
                    Theme.Apply("sonora_light");
                    await Task.Delay(260); Capture(main,"library");
                    main.StageSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(main.StageActive && !main.StageFromPhone,"local wall entry");
                    app.Remote.Stop();
                    Check(main.StageActive && !app.Remote.Running, "local wall independent of remote");
                    var images=Directory.GetFiles(Store.Root,"reference-*.img").Order().ToArray();
                    if (Environment.GetCommandLineArgs().Contains("--qa-wall-cost") && images.Length>0)
                    {
                        var covers=images.Select(file=>CoverCacheService.Load(file)!).ToArray();
                        main.Width=1200; main.Height=800;
                        vm.Cover=covers[^1];
                        await Task.Delay(1450);
                        using var proc=System.Diagnostics.Process.GetCurrentProcess();
                        async Task Measure(string key, Func<Task> action)
                        {
                            var cpu=proc.TotalProcessorTime;
                            long allocated=GC.GetTotalAllocatedBytes(true);
                            var timer=System.Diagnostics.Stopwatch.StartNew();
                            await action();
                            timer.Stop();
                            Record(key,new { ms=timer.ElapsedMilliseconds, cpuMs=(int)(proc.TotalProcessorTime-cpu).TotalMilliseconds,
                                allocatedKB=(GC.GetTotalAllocatedBytes(true)-allocated)/1024 });
                        }
                        if (SystemParameters.ClientAreaAnimation) main.PauseAlbumWall();
                        await Measure("idle",()=>Task.Delay(2300));
                        await vm.ToggleAsync();
                        await Task.Delay(300);
                        await Measure("rotation",()=>Task.Delay(2300));
                        vm.PausePlayback();
                        if (SystemParameters.ClientAreaAnimation) main.PauseAlbumWall();
                        await Measure("drift",()=>Task.Delay(2300));
                        if (SystemParameters.ClientAreaAnimation) main.PauseAlbumWall();
                        await Measure("covers",async () =>
                        {
                            foreach(var cover in covers)
                            {
                                vm.Cover=cover;
                                await main.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                                await Task.Delay(85);
                            }
                        });
                        await Task.Delay(1200);
                        Record("performance","PASS");
                        app.Exit(); return;
                    }
                    if (images.Length>0) vm.Cover=CoverCacheService.Load(images[0]);
                    await Task.Delay(1100); Capture(main,"local-compact");
                    main.SetStageActive(false);
                    app.ShowImmersive();
                    var lyricsWindow=Application.Current.Windows.OfType<ImmersiveWindow>().Single();
                    await Task.Delay(600); Capture(lyricsWindow,"lyrics-light");
                    Theme.Apply("sonora_dark");
                    await Task.Delay(350); Capture(lyricsWindow,"lyrics-dark");
                    lyricsWindow.StageSwitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(main.StageActive && !main.StageFromPhone && main.IsVisible,"lyrics to wall");
                    Check(vm.Queue.Count==queueCount && vm.Current==song && vm.Player.IsPaused && Math.Abs(vm.Position-position)<.1, "view switch preserves playback");
                    main.Width=1200; main.Height=800;
                    for(int i=0;i<images.Length;i++)
                    {
                        Theme.Apply(i%2==0 ? "sonora_dark" : "sonora_light");
                        vm.Cover=CoverCacheService.Load(images[i]);
                        await Task.Delay(1100); Capture(main,"sample-"+i);
                    }
                    if (!SystemParameters.HighContrast)
                    {
                        Theme.Apply("sonora_light");
                        vm.Cover=AppearanceVerification.Artwork(0,"海");
                        await Task.Delay(1250);
                        var first=main.StageBase.StageColors!;
                        vm.Cover=null;
                        await Task.Delay(75);
                        Check(main.StageBase.StageColors!.SequenceEqual(first), "no default-colour flash while decoding");
                        vm.Cover=AppearanceVerification.Artwork(4,"山");
                        await Task.Delay(480);
                        var second=main.StageBase.StageColors!;
                        Check(!second.SequenceEqual(first), "cover-dependent wall tint");
                        Capture(main,"transition");
                        vm.Cover=AppearanceVerification.Artwork(1,"月");
                        await Task.Delay(40);
                        vm.Cover=AppearanceVerification.Artwork(0,"海");
                        await Task.Delay(1400);
                        Check(main.StageBase.StageColors!.SequenceEqual(first), "latest artwork wins");
                        var gray=StagePalette.Create(default,Colors.Red,true);
                        Check(gray.Top.R==gray.Top.B && gray.Top.G==gray.Top.R,"neutral monochrome artwork");
                        Record("wallTints","PASS");
                    }
                    vm.Cover=null;
                    await Task.Delay(1450); Capture(main,"empty-art");
                    main.SetStageActive(false); Check(main.LibraryShell.IsVisible, "back to library");
                    Record("localStage","PASS"); app.Exit(); return;
                }
                var sample = File.ReadAllBytes(Path.Combine(Store.Root,"reference.wav"));
                for(int i=0;i<48000*5;i++)
                {
                    int tone=(int)Math.Floor((double)i/48000-.5);
                    if(tone is not (1 or 3)) continue;
                    int index=44+i*4+(tone==1?0:2);
                    short value=(short)(BitConverter.ToInt16(sample,index)*(tone==1?1.41254:1.99526));
                    BitConverter.TryWriteBytes(sample.AsSpan(index,2),value);
                }
                File.WriteAllBytes(Path.Combine(Store.Root,"asymmetric.wav"),sample);
                app.Remote.ResetPairing(); Check(!main.StageActive,"restore library");
                Store.Write("remote-qa-access.json", new { Port = app.Remote.Port, Code = app.Remote.PairCode });
                for(int i=0;i<600&&!File.Exists(Path.Combine(Store.Root,"done"));i++) await Task.Delay(500);
                Record("complete","PASS");app.Exit(); return;
            }
            foreach (var theme in ThemeCatalog.All)
            {
                Theme.SetCoverAccent(null, false); Theme.Apply(theme.Id); await Task.Delay(70); vm.Settings.Theme = theme.Id;
                Color BrushColor(string name) => ((SolidColorBrush)Application.Current.Resources[name]).Color;
                foreach (string background in new[] { "BackgroundBrush", "SurfaceBrush", "SelectedBrush" }) foreach (string foreground in new[] { "TextBrush", "MutedBrush", "AccentBrush" }) Check(Theme.Contrast(BrushColor(background), BrushColor(foreground)) >= 4.5, "theme text contrast " + theme.Id);
                foreach (string fill in new[] { "AccentFillBrush", "AccentHoverBrush", "AccentPressedBrush" }) Check(Theme.Contrast(BrushColor(fill), BrushColor("AccentForegroundBrush")) >= 4.5, "theme button contrast " + theme.Id);
                palettes.Add(new { theme.Id, theme.Name, theme.Dark, Colors = Theme.WebColors() });
                main.Width = 900; main.Height = 610; await Task.Delay(80); WindowCheck(main, "main-" + theme.Id);
                var settings = new SettingsWindow(vm); settings.Show(); await Task.Delay(80);
                for (int page = 0; page < 9; page++) { settings.SelectPage(page); settings.Width = 640; settings.Height = 480; await Task.Delay(55); var scroll = UiVerification.FindAll<ScrollViewer>(settings).First(); scroll.ScrollToTop(); await Task.Delay(40); WindowCheck(settings, $"settings-{theme.Id}-{page}"); scroll.ScrollToBottom(); await Task.Delay(40); Capture(settings, $"settings-bottom-{theme.Id}-{page}"); }
                settings.Close();
                foreach (string tab in new[] { "歌词", "歌单", "离线", "定时" }) { var tools = new MusicToolsWindow(vm, tab) { Width = 600, Height = 460 }; tools.Show(); await Task.Delay(70); WindowCheck(tools, $"tools-{theme.Id}-{tab}"); tools.Close(); }
                var info = new InfoWindow(vm); info.Show(); await Task.Delay(60); WindowCheck(info, "info-" + theme.Id); info.Close();
                var remote = new RemoteControlWindow(app.Remote) { Width = 520, Height = 540 }; remote.Show(); await Task.Delay(70); WindowCheck(remote, "remote-" + theme.Id); remote.Close();
                app.ShowMini(); await Task.Delay(60); var mini = Application.Current.Windows.Cast<Window>().OfType<MiniPlayerWindow>().First(); WindowCheck(mini, "mini-" + theme.Id); mini.Hide();
                app.ToggleDesktopLyrics(); await Task.Delay(60); var desktop = Application.Current.Windows.Cast<Window>().OfType<DesktopLyricsWindow>().First(); WindowCheck(desktop, "desktop-" + theme.Id); desktop.Close();
                foreach (var items in new[] { main.FindName("TracksList"), main.FindName("LibraryList"), main.FindName("QueueList") }.OfType<ListBox>()) { var menu = items.ContextMenu!; menu.PlacementTarget = items; menu.IsOpen = true; await Task.Delay(45); Capture(menu, "menu-" + items.Name + "-" + theme.Id); menu.IsOpen = false; }
                app.CaptureTrayMenu(Path.Combine(Store.Root, "tray-" + theme.Id + ".png"));
                Record("themesCompleted", palettes.Count);
            }
            Record("themePalettes", palettes); Record("themeWindows", "PASS");
            Theme.Apply("moon_white"); vm.Settings.Theme = "moon_white"; main.Width = 1040; main.Height = 720; main.Show(); await Task.Delay(100);
            app.Remote.ResetPairing(); Store.Write("remote-qa-access.json", new { Port = app.Remote.Port, Code = app.Remote.PairCode });
            Record("complete", DateTime.UtcNow.ToString("O"));
        }
        catch (Exception error) { Record("failure", error.ToString()); if (Environment.GetCommandLineArgs().Contains("--qa-link")) app.Exit(); Store.Log("ERROR", "手机遥控验证失败 " + error.GetType().Name); }
        finally { if (Environment.GetCommandLineArgs().Contains("--qa-remote-check")) app.Exit(); }
    }
}
