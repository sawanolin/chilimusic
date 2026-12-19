using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ChiliMusic;

public partial class MainWindow
{
    private WebView2CompositionControl? _pool;
    private CancellationTokenSource? _poolLifetime;
    private int _poolGeneration, _poolSerial;
    private object? _poolFrame;
    private string? _lastPoolState;
    private bool _poolReady;
    internal bool PoolActive => _pool != null;
    internal CoreWebView2? PoolBrowser => _poolReady ? _pool?.CoreWebView2 : null;
    internal object? PoolSnapshot => !PoolActive ? null : new
    {
        generation=_poolGeneration, serial=_poolSerial, frame=_poolFrame,
        count=Vm.Queue.Count, index=Vm.Index, playing=Vm.IsProgressMoving, title=Vm.Current?.Title, artist=Vm.Current?.Artist,
        idle=!Vm.MobileOutput && Vm.Player.IsIdle, lyric=Vm.LyricLines.Count>0 ? Vm.LyricText : ""
    };

    private async void EnterPool(object sender,RoutedEventArgs e) => await OpenPoolAsync();

    internal async Task OpenPoolAsync()
    {
        if (PoolActive) return;
        if (!StageActive) SetStageActive(true);
        if (Vm.Queue.Count==0) { StageHeading.Text="唱片池 · 请先添加歌曲"; return; }
        var lifetime=new CancellationTokenSource();
        var token=lifetime.Token;
        _poolLifetime=lifetime;
        try
        {
            var view=new WebView2CompositionControl { DefaultBackgroundColor=System.Drawing.Color.FromArgb(6,29,43) };
            _pool=view;
            ResetPoolFrame();
            _recordClock?.Controller?.Pause();
            _layoutDelay.Stop(); ClearSea();
            Stage.Visibility=Visibility.Collapsed;
            PoolHost.Visibility=Visibility.Visible;
            PoolCanvas.Children.Add(view);
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Store.Root,"cache","pool-runtime"));
            if (token.IsCancellationRequested) return;
            await view.EnsureCoreWebView2Async(env);
            if (token.IsCancellationRequested) return;
            var web=view.CoreWebView2;
            web.Settings.AreDevToolsEnabled=false;
            web.Settings.AreDefaultContextMenusEnabled=false;
            web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.Settings.IsZoomControlEnabled=false;
            web.Settings.IsPinchZoomEnabled=false;
            web.Settings.IsStatusBarEnabled=false;
            web.Settings.AreHostObjectsAllowed=false;
            const string origin="https://pool.chilimusic.invalid/";
            web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=origin;
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            var html=System.Text.Encoding.UTF8.GetBytes(Asset("pool.html").Replace("/*STYLE*/",Asset("pool.css")).Replace("/*ENGINE*/",Asset("pool.js")));
            web.WebResourceRequested+=(_,e)=>{
                e.Response=e.Request.Uri==origin
                    ? env.CreateWebResourceResponse(new MemoryStream(html,false),200,"OK","Content-Type: text/html; charset=utf-8")
                    : env.CreateWebResourceResponse(null,404,"Not Found","");
            };
            web.NavigationCompleted+=(_,e)=>{
                if (!e.IsSuccess) Store.Log("WARN","唱片池导航 "+e.WebErrorStatus);
            };
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.ProcessFailed+=(_,e)=>{
                if (!token.IsCancellationRequested && e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                    _ = Dispatcher.InvokeAsync(()=>{ if (!token.IsCancellationRequested) FailPool(); });
            };
            web.WebMessageReceived+=(_,e)=>{
                if (token.IsCancellationRequested || e.Source!=origin) return;
                using var doc=JsonDocument.Parse(e.WebMessageAsJson);
                HandlePoolMessage(doc.RootElement.Clone(),token);
            };
            static string Asset(string name)
            {
                using var reader=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("ChiliMusic.RemoteWeb."+name)!);
                return reader.ReadToEnd();
            }
            web.Navigate(origin);
            await Task.Delay(10000,token);
            if (!_poolReady) FailPool();
        }
        catch (Exception ex) when (!token.IsCancellationRequested) { Store.Log("WARN","唱片池初始化 "+ex.GetType().Name); FailPool(); }
        catch (Exception) when (token.IsCancellationRequested) { }
    }
    private void FailPool()
    {
        ClosePool();
        Vm.Status="唱片池暂不可用，请检查 Edge WebView2 运行时。";
        StageHeading.Text="唱片池加载失败 · 请检查 WebView2";
    }
    private void ResetPoolFrame()
    {
        _poolGeneration++; _poolSerial++; _poolFrame=null; _lastPoolState=null;
    }
    internal void ClosePool(bool resume=true)
    {
        _poolLifetime?.Cancel(); _poolLifetime?.Dispose(); _poolLifetime=null;
        if (_pool is not { } view) return;
        _poolReady=false; _pool=null;
        PoolCanvas.Children.Clear(); view.Dispose();
        PoolHost.Visibility=Visibility.Collapsed;
        if (resume)
        {
            Stage.Visibility=Visibility.Visible;
            StageHeading.Text=StageFromPhone ? "远程播放" : "专辑墙播放";
            StagePlayback(null,EventArgs.Empty);
            ScheduleWall();
        }
    }
    private void UpdatePool()
    {
        if (Vm.Queue.Count==0) { ClosePool(); return; }
        if (PoolBrowser is not { } browser) return;
        var json=JsonSerializer.Serialize(new { state=PoolSnapshot, visible=IsVisible && WindowState!=WindowState.Minimized });
        if (_lastPoolState==json) return;
        try { browser.PostWebMessageAsJson(json); _lastPoolState=json; }
        catch (InvalidOperationException) { FailPool(); }
    }
    private async void HandlePoolMessage(JsonElement msg,CancellationToken token)
    {
        try
        {
            switch(msg.GetProperty("action").GetString())
            {
                case "error": Store.Log("WARN","唱片池脚本行 "+msg.GetProperty("line").GetInt32()); return;
                case "ready": _poolReady=true; UpdatePool(); return;
                case "wall": _ = Dispatcher.InvokeAsync(()=>{ if (!token.IsCancellationRequested) ClosePool(); }); return;
                case "library": _ = Dispatcher.InvokeAsync(()=>{ if (!token.IsCancellationRequested) SetStageActive(false); }); return;
                case "toggle": Vm.ToggleCommand.Execute(null); return;
                case "previous": Vm.PreviousCommand.Execute(null); return;
                case "next": Vm.NextCommand.Execute(null); return;
                case "pool-select": await SelectPoolAsync(msg); return;
                case "pool-frame": MovePool(msg); return;
                case "art":
                    int index=msg.GetProperty("index").GetInt32(), generation=msg.GetProperty("generation").GetInt32();
                    var art=await PoolArtAsync(index,generation,token);
                    if (!token.IsCancellationRequested) PoolBrowser?.PostWebMessageAsJson(JsonSerializer.Serialize(new { art,index,generation }));
                    return;
            }
        }
        catch(Exception ex) when (ex is OperationCanceledException or ArgumentException || token.IsCancellationRequested) { }
        catch(Exception ex) { Store.Log("WARN","唱片池交互 "+ex.GetType().Name); }
    }
    internal void MovePool(JsonElement msg)
    {
        if (!PoolActive || msg.GetProperty("generation").GetInt32()!=_poolGeneration) throw new ArgumentException();
        double Number(string name,double min,double max)=>ListeningRoom.Range(msg.GetProperty(name).GetDouble(),min,max);
        string key=msg.GetProperty("key").GetString() ?? "";
        if (key.Length>40 || key.Any(c=>c!=',' && c!='-' && !char.IsAsciiDigit(c))) throw new ArgumentException();
        var anchor=msg.GetProperty("anchor").GetInt32();
        if (anchor<0 || anchor>=Vm.Queue.Count) throw new ArgumentException();
        _poolFrame=new { x=Number("x",-1000000,1000000),y=Number("y",-1000000,1000000),z=Number("z",.54,1.72),
            anchor,key,level=Number("level",0,1),slow=msg.GetProperty("slow").GetBoolean(),still=msg.GetProperty("still").GetBoolean(),
            sender=msg.GetProperty("sender").GetInt32() };
        _poolSerial++; UpdatePool();
    }
    internal Task SelectPoolAsync(JsonElement msg)
    {
        var index=msg.GetProperty("index").GetInt32();
        if (!PoolActive || msg.GetProperty("generation").GetInt32()!=_poolGeneration || index<0 || index>=Vm.Queue.Count) throw new ArgumentException();
        return index==Vm.Index && (Vm.MobileOutput || !Vm.Player.IsIdle) ? Task.CompletedTask : Vm.PlayAsync(index);
    }
    private readonly SemaphoreSlim _poolLoads=new(5);
    internal async Task<object> PoolArtAsync(int index,int generation,CancellationToken ct)
    {
        if (!PoolActive || generation!=_poolGeneration || index<0 || index>=Vm.Queue.Count) throw new ArgumentException();
        var song=Vm.Queue[index];
        string? src=null;
        await _poolLoads.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (generation!=_poolGeneration || !PoolActive) throw new OperationCanceledException();
            BitmapSource? img=song.IsLocal ? await Vm.Covers.LocalThumbnailAsync(song,ct)
                : await Vm.Covers.GetThumbnailAsync(song.CoverArt,Vm.Settings.CoverCacheMb,ct,480);
            if (img==null && song==Vm.Current) img=Vm.Cover as BitmapSource;
            if (img!=null)
            {
                if (!img.IsFrozen) img=(BitmapSource)img.GetAsFrozen();
                src=await Task.Run(()=>{
                    using var stream=new MemoryStream();
                    if (Math.Max(img.PixelWidth,img.PixelHeight)>600)
                    {
                        double factor=600d/Math.Max(img.PixelWidth,img.PixelHeight);
                        img=new TransformedBitmap(img,new System.Windows.Media.ScaleTransform(factor,factor));
                    }
                    var jpeg=new JpegBitmapEncoder { QualityLevel=89 };
                    jpeg.Frames.Add(BitmapFrame.Create(img)); jpeg.Save(stream);
                    return "data:image/jpeg;base64,"+Convert.ToBase64String(stream.GetBuffer(),0,(int)stream.Length);
                },ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { /* The labelled sleeve remains usable without artwork. */ }
        finally { _poolLoads.Release(); }
        return new { title=song.Title,artist=song.Artist,album=song.Album,src };
    }
}
