namespace ChiliMusic;
internal static class GlassVerification
{
    internal static async Task RunAsync(App app, TaskbarService taskbar)
    {
        FeatureVerification.RequireIsolatedProfile();
        var results = new Dictionary<string, string>();
        try
        {
            int writes = 0, reads = 0;
            Task Write() { writes++; return Task.CompletedTask; }
            await NeteaseClient.VerifyLikeAsync(Write, () => Task.FromResult(++reads == 2), true, default);
            results["delayedLike"] = (writes==1 && reads==2).ToString();
            await NeteaseClient.VerifyLikeAsync(Write, () => Task.FromResult(false), false, default);
            results["unlike"] = (writes==2).ToString();
            try { await NeteaseClient.VerifyLikeAsync(Write, () => Task.FromResult(false), true, default); results["rejectUnconfirmed"]="False"; }
            catch (ApiException) { results["rejectUnconfirmed"]=(writes==3).ToString(); }
            var vm = app.Vm;
            vm.Settings.CatalogSource = "netease";
            app.ShowMain();
            var main = Application.Current.Windows.OfType<MainWindow>().First();
            await Task.Delay(700);
            results["home"] = $"{vm.Section}, {main.CloudHome.IsVisible}, {main.CloudHome.Children.Count - 1}";
            results["buttons"] = main.TaskbarItemInfo.ThumbButtonInfos.Count(b => b.Command != null).ToString();
            vm.Settings.GlassTransparency = 0;
            main.ApplyGlass();
            results["opaque"] = (1 - main.GlassBase.Transparency / 100d).ToString();
            vm.Settings.GlassTransparency = 40;
            main.ApplyGlass();
            results["glass"] = (1 - main.GlassBase.Transparency / 100d).ToString();
            for (int n = 0; n < 100 && vm.IsBrowsing; n++) await Task.Delay(150);
            results["wall"] = (main.CloudHome.Children.Count-1).ToString();
            await Task.Delay(4500);
            UiVerification.Capture(main, Path.Combine(Store.Root, "cloud.png"));
            // Exercise the artwork view with public tracks, without touching a user's account.
            var charts = await vm.Api.Netease.SubsonicAsync("cloudCharts", [], default);
            var chartId = charts.GetProperty("playlist")[0].GetProperty("id").GetString()!;
            var sample = await vm.Api.Netease.SubsonicAsync("getPlaylist", [("id",chartId),("size","30")],default);
            var songs = NavidromeApiClient.Tracks(sample,"playlist","entry");
            await vm.BrowseAsync("发现音乐");
            foreach(var t in songs) vm.Results.Add(t);
            vm.Section = "每日推荐";
            await Task.Delay(4200);
            results["tide"] = main.WallButtons.Count().ToString();
            UiVerification.Capture(main,Path.Combine(Store.Root,"tide.png"));
            var surface = (GlassSurface)main.TidePause.Template.FindName("Bd",main.TidePause);
            byte[] ButtonPixels()
            {
                int w=(int)surface.ActualWidth, h=(int)surface.ActualHeight;
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(surface);
                var pixels = new byte[w*h*4];
                bitmap.CopyPixels(pixels,w*4,0);
                return pixels;
            }
            var rest = ButtonPixels();
            results["borderless"] = (surface.BorderThickness == new System.Windows.Thickness(0)).ToString();
            surface.Illuminate(new(.27,.4));
            await Task.Delay(165);
            var gleam = ButtonPixels();
            UiVerification.Capture(main,Path.Combine(Store.Root,"hover.png"));
            await Task.Delay(100);
            results["reflection"] = (!rest.SequenceEqual(gleam) && !gleam.SequenceEqual(ButtonPixels())).ToString();
            surface.Extinguish();
            await Task.Delay(330);
            results["fadeOut"] = rest.SequenceEqual(ButtonPixels()).ToString();
            if (main.Sea.Children.Count > 0)
            {
                results["aligned"] = (main.Sea.Children.Count == main.SeaMist.Children.Count &&
                    main.Sea.Children.Cast<System.Windows.Controls.Canvas>().All(panel =>
                    {
                        var tiles = panel.Children.OfType<Button>().ToList();
                        return Math.Abs(tiles.Sum(b=>b.Width*b.Height)-panel.Width*panel.Height)<.01 &&
                            tiles.All(b=>b.Content is System.Windows.Controls.Grid g && g.Width==b.Width && g.Height==b.Height);
                    })).ToString();
                var start = main.WallPosition;
                await Task.Delay(650);
                results["motion"] = (start != main.WallPosition).ToString();
                main.TideNext.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(350);
                results["slide"] = (main.WallPosition > start+100).ToString();
                main.TidePause.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(200);
                var first = main.WallButtons.First();
                var paused = main.WallPosition;
                await Task.Delay(400);
                results["paused"] = (paused == main.WallPosition).ToString();
                main.BeginPan(500); main.PanTo(280,false); main.EndPan();
                results["dragLeft"]=(Math.Abs(main.WallPosition-paused-220)<.01 && vm.Current == null).ToString();
                main.BeginPan(280); main.PanTo(500,false); main.EndPan();
                results["dragRight"]=(Math.Abs(main.WallPosition-paused)<.01 && vm.Current == null).ToString();
                first=main.WallButtons.First();
                await vm.SetMobileOutputAsync(true);
                first.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(350);
                results["clicked"] = (vm.Current?.Id == ((Track)first.Tag).Id).ToString();
                vm.Stop();
            }
            foreach (var section in new[] { "推荐歌单", "排行榜", "精品歌单" })
            {
                try
                {
                    await vm.BrowseAsync(section);
                    results[section] = $"{vm.Library.Count} {vm.Status}";
                    if (vm.Library.FirstOrDefault() is LibraryItem list)
                    {
                        await vm.BrowseAsync(list.Title, item: list);
                        results[section + "详情"] = vm.Results.Count.ToString();
                    }
                }
                catch (Exception ex) { results[section] = ex.Message; }
            }
            if (Environment.GetEnvironmentVariable("CHILI_TEST_NAV") == "1")
            {
                vm.Settings.Server="http://127.0.0.1:38476"; vm.Settings.Username="fixture";
                vm.Api.Configure(vm.Settings,"fixture");
                vm.CatalogSource="navidrome";
                await Task.Delay(1600);
                results["navHome"] = main.WallDate.Text;
                UiVerification.Capture(main,Path.Combine(Store.Root,"nav.png"));
                await vm.BrowseAsync("每日推荐");
                await Task.Delay(500);
                results["navDaily"]=vm.Results.Count.ToString();
                await vm.BrowseAsync("我喜欢的音乐");
                await Task.Delay(450);
                results["navLiked"]=vm.Results.Count.ToString();
                results["navTide"]=main.WallButtons.Count().ToString();
            }
        }
        catch (Exception ex) { results["error"] = ex.ToString(); }
        finally { Store.Write("glass-report.json", results); app.Exit(); }
    }
}
