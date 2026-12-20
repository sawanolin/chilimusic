using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ChiliMusic;

public partial class MainWindow
{
    private double _offset;
    private Track[]? _manualWall;
    private IReadOnlyList<Track> TideTracks => StageActive ? Vm.Queue : _manualWall != null ? _manualWall : Vm.Results;
    private int _wallGeneration;
    private bool DefaultTide => Vm.HasDiscovery && Vm.BrowseItem == null && Vm.Section is "每日推荐" or "我喜欢的音乐";
    private void AlbumWallClick(object sender, RoutedEventArgs e)
    {
        if (!OpenAlbumWall()) Vm.Status="先打开歌曲列表或加入播放队列，再查看专辑墙";
    }
    internal bool OpenAlbumWall()
    {
        if (Tide.IsVisible) return true;
        IEnumerable<Track> tracks=Vm.Results.Count>0 ? Vm.Results : Vm.Queue.Count>0 ? Vm.Queue :
            Vm.IsLocalCatalog ? Vm.LocalLibrary.Snapshot : Array.Empty<Track>();
        var snapshot=tracks.ToArray();
        if (snapshot.Length==0) return false;
        _manualWall=snapshot; _offset=0; _listMode=false;
        RefreshTide(); return true;
    }
    private bool _listMode, _paused = !SystemParameters.ClientAreaAnimation;

    private readonly DispatcherTimer _layoutDelay = new() { Interval = TimeSpan.FromMilliseconds(95) };

    private void RefreshTide()
    {
        if (Tide == null || StageActive) return;
        bool page = _manualWall!=null || DefaultTide;
        bool available = page && (_manualWall!=null || !Vm.IsBrowsing) && TideTracks.Count > 0;
        bool visible = available && !_listMode;
        ShowTide.Visibility = available && _listMode ? Visibility.Visible : Visibility.Collapsed;
        TideHeading.Text=_manualWall==null ? Vm.Section : "专辑墙";
        if (WallScroll!=null) { WallScroll.Opacity=visible ? 0 : 1; WallScroll.IsHitTestVisible=!visible; }
        Tide.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BrowseSurface.Visibility = visible || Vm.HasDiscovery && Vm.Section == "发现音乐" && Vm.BrowseItem == null
            ? Visibility.Collapsed : Visibility.Visible;
        _layoutDelay.Stop();
        _layoutDelay.Tick -= BuildTide;
        if (!visible || !IsVisible) { ClearSea(); return; }
        _layoutDelay.Tick += BuildTide;
        _layoutDelay.Start();
    }

    private bool _pressed, _dragging, _rendering;
    private double _pan, _downX, _downPan, _velocity, _lastX, _phase, _remaining;
    private long _sample, _resume;
    private TimeSpan _previousFrame;
    private readonly Dictionary<int,(Canvas Surface, Canvas Diffuse, CancellationTokenSource Lifetime)> _panels = [];
    private int _firstPanel = int.MinValue, _lastPanel;
    private int _perPanel;
    private double _stride;
    internal double WallPosition => _pan;
    internal IEnumerable<Button> WallButtons => _panels.Values.SelectMany(p => p.Surface.Children.OfType<Button>());

    private bool _drifting;
    private void UpdateDrift()
    {
        bool needed = _rendering && IsVisible && WindowState != WindowState.Minimized &&
            (!_paused || Math.Abs(_remaining) > .2 || Math.Abs(_velocity) > 2);
        if (_drifting == needed) return;
        _drifting = needed;
        _previousFrame = default;
        if (needed) CompositionTarget.Rendering += Drift;
        else CompositionTarget.Rendering -= Drift;
    }
    private void ClearSea()
    {
        _rendering = false;
        StageLocate.Visibility=TideLocate.Visibility=Visibility.Collapsed;
        UpdateDrift();
        _pressed = _dragging = false;
        if (ActiveCanvas.IsMouseCaptured) ActiveCanvas.ReleaseMouseCapture();
        _previousFrame = default;
        _velocity = _remaining = 0;
        _firstPanel = int.MinValue;
        foreach (var item in _panels.Values) { item.Lifetime.Cancel(); item.Lifetime.Dispose(); }
        _panels.Clear();
        Sea.Children.Clear(); StageWall.Children.Clear(); StageMist.Children.Clear();
        SeaMist.Children.Clear();
    }

    private void SeaSized(object sender, SizeChangedEventArgs e)
    {
        TidePane.Clip = new RectangleGeometry(new Rect(e.NewSize), UiCorners.Radius, UiCorners.Radius);
        RefreshTide();
    }
    private void TideBack(object sender, RoutedEventArgs e) {
        if (_manualWall!=null) TideList(sender,e);
        else Vm.Run(() => Vm.NavigateSectionAsync("发现音乐"));
    }
    private void TideList(object sender, RoutedEventArgs e) { _manualWall=null; _listMode = !_listMode; RefreshTide(); }
    private void ToggleTide(object sender, RoutedEventArgs e)
    {
        _paused = !_paused;
        _velocity = _remaining = 0;
        UpdateDrift();
        TidePause.Content = _paused ? "继续流动" : "暂停流动";
    }
    private void TidePage(object sender, RoutedEventArgs e) => Slide(((string)((Button)sender).Tag=="1"?1:-1)*Sea.ActualWidth*.76);
    private void Slide(double distance)
    {
        _remaining = Math.Clamp(_remaining + distance,-2*ActiveCanvas.ActualWidth,2*ActiveCanvas.ActualWidth);
        _velocity = 0;
        _resume = Environment.TickCount64 + 1400;
        UpdateDrift();
    }
    private void TideWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled=true;
        Slide(-e.Delta * 1.35);
    }
    private void SeaDown(object sender, MouseButtonEventArgs e) => BeginPan(StageActive ? e.GetPosition(StageWall).Y : e.GetPosition(Sea).X);
    internal void BeginPan(double x)
    {
        _pressed=true; _dragging=false;
        _downPan=_pan;
        _downX=_lastX=x;
        _sample=Environment.TickCount64;
        _velocity=_remaining=0;
    }
    private void SeaMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pressed) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndPan(); return; }
        PanTo(StageActive ? e.GetPosition(StageWall).Y : e.GetPosition(Sea).X, true);
        if (_dragging) e.Handled=true;
    }
    internal void PanTo(double x, bool capture)
    {
        if (!_dragging && Math.Abs(x-_downX) < SystemParameters.MinimumHorizontalDragDistance) return;
        if (!_dragging)
        {
            _dragging=true;
            if (capture) Mouse.Capture(ActiveCanvas);
            ActiveCanvas.Cursor=StageActive ? System.Windows.Input.Cursors.ScrollNS : System.Windows.Input.Cursors.ScrollWE;
        }
        long now=Environment.TickCount64;
        double dt=Math.Max(8,now-_sample);
        _velocity=Math.Clamp(.55*_velocity+.45*(_lastX-x)*1000/dt,-1750,1750);
        _lastX=x; _sample=now;
        _pan=_downPan+_downX-x;
        PlacePanels();
    }
    private void SeaUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) e.Handled=true;
        EndPan();
    }
    internal void EndPan()
    {
        if (!_pressed) return;
        if (!_dragging || Environment.TickCount64-_sample>90 || _paused) _velocity=0;
        _pressed=_dragging=false;
        _resume=Environment.TickCount64+1150;
        ActiveCanvas.ClearValue(CursorProperty);
        if (ActiveCanvas.IsMouseCaptured) ActiveCanvas.ReleaseMouseCapture();
    }
    private void Drift(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame) return;
        var now=frame.RenderingTime;
        double dt = Math.Clamp((now-_previousFrame).TotalSeconds,0,.05);
        // Automatic drift is slow. Keep pointer, wheel and inertia at native refresh.
        if (!_pressed && Math.Abs(_remaining)<=.2 && Math.Abs(_velocity)<=2 && dt is >0 and <.028) return;
        _previousFrame=now;
        if (_pressed && Mouse.LeftButton != MouseButtonState.Pressed) EndPan();
        if (_pressed || !ActiveCanvas.IsVisible || WindowState==WindowState.Minimized || dt<=0) return;
        double delta=0;
        if (Math.Abs(_remaining)>.2)
        {
            delta=_remaining*(1-Math.Exp(-dt*8));
            _remaining-=delta;
        }
        else if (Math.Abs(_velocity)>2)
        {
            delta=_velocity*dt;
            _velocity*=Math.Exp(-dt*4.5);
        }
        else if (!_paused && Environment.TickCount64>_resume)
        {
            _phase+=dt*.32;
            // A long current and a shorter returning swell move the whole mosaic.
            delta=dt*(16+42*Math.Cos(_phase)+7*Math.Sin(_phase*2.1));
        }
        if (delta==0) { if (_paused) UpdateDrift(); return; }
        _pan+=delta;
        PlacePanels();
    }

    private void BuildTide(object? sender, EventArgs args)
    {
        _layoutDelay.Stop();
        ClearSea();
        if (!ActiveCanvas.IsVisible || ActiveCanvas.ActualWidth<80 || ActiveCanvas.ActualHeight<80 || TideTracks.Count==0) return;
        _wallGeneration++;
        _stride = StageActive ? StageWall.ActualWidth*1.5 : Sea.ActualHeight;
        _perPanel=StageActive ? 3 : TideTracks.Count>=8 && _stride>=440 ? 8 : TideTracks.Count>=6 ? 6 : TideTracks.Count>=4 ? 4 : 1;
        UpdateLocateIndex();
        _pan = _offset * _stride / _perPanel;
        TideCount.Text=$"{TideTracks.Count} 首    ·    拖动浏览，单击播放";
        TidePause.Content=_paused ? "继续流动" : "暂停流动";
        PlacePanels();
        _rendering=true;
        UpdateDrift();
    }

    // Every panel is a complete square tiling. Only a small buffer outside the viewport is kept.
    private static readonly (int X,int Y,int Side)[] Mosaic =
        [(0,0,3),(3,0,2),(0,3,2),(2,3,2),(3,2,1),(4,2,1),(4,3,1),(4,4,1)];
    private static readonly (int X,int Y,int Side)[] Compact =
        [(0,0,2),(2,0,1),(2,1,1),(0,2,1),(1,2,1),(2,2,1)];
    private static readonly (int X,int Y,int Side)[] Four = [(0,0,1),(1,0,1),(0,1,1),(1,1,1)];
    private static readonly (int X,int Y,int Side)[] Single = [(0,0,1)];

    private int _locateIndex=-1;
    private void UpdateLocateIndex()
    {
        _locateIndex=-1;
        if (StageActive || Vm.Current is not { } current) return;
        for (int i=0;i<TideTracks.Count;i++)
            if (TideTracks[i]==current || TideTracks[i].Id==current.Id) { _locateIndex=i; break; }
    }
    private double? CurrentCenter()
    {
        int index=StageActive ? Vm.Index : _locateIndex;
        if (_perPanel==0 || index<0 || index>=TideTracks.Count) return null;
        var cells=_perPanel switch { 3=>Triptych,8=>Mosaic,6=>Compact,4=>Four,_=>Single };
        int units=_perPanel switch { 3=>3,8=>5,6=>3,4=>2,_=>1 };
        var cell=cells[index%_perPanel];
        return (index/_perPanel+((StageActive ? cell.Y : cell.X)+cell.Side*.5)/units)*_stride;
    }
    private double WallExtent => StageActive ? StageWall.ActualHeight : Sea.ActualWidth;
    private void RefreshLocator()
    {
        var button=StageActive ? StageLocate : TideLocate;
        bool far=CurrentCenter() is double x && Math.Abs(x-_pan-WallExtent*.5)>WallExtent*.42;
        button.Visibility=far ? Visibility.Visible : Visibility.Collapsed;
    }
    private void LocateClick(object sender,RoutedEventArgs e)=>LocateCurrent();
    internal void LocateCurrent()
    {
        if (!_rendering || CurrentCenter() is not double x) return;
        _velocity=_remaining=0; _resume=Environment.TickCount64+4500;
        _pan=x-WallExtent*.5;
        PlacePanels();
    }

    private void PlacePanels()
    {
        int total=TideTracks.Count;
        if (total==0 || _stride<=0) return;
        int first=(int)Math.Floor(_pan/_stride-.24), last=(int)Math.Floor((_pan+(StageActive ? StageWall.ActualHeight : Sea.ActualWidth))/_stride+.24);
        if (first!=_firstPanel || last!=_lastPanel)
        {
            _firstPanel=first; _lastPanel=last;
            foreach (int old in _panels.Keys.Where(k=>k<first || k>last).ToArray())
            {
                var item=_panels[old];
                item.Lifetime.Cancel(); item.Lifetime.Dispose();
                ActiveCanvas.Children.Remove(item.Surface);
                ActiveMist.Children.Remove(item.Diffuse);
                _panels.Remove(old);
            }
            for(int i=first;i<=last;i++)
            {
                if (_panels.ContainsKey(i)) continue;
                var panel=new Canvas { Width=StageActive ? _stride*2/3 : _stride, Height=_stride, RenderTransform=new TranslateTransform(),
                    CacheMode=new BitmapCache() };
                var lifetime=new CancellationTokenSource();
                // Cache the low frequency layer once as artwork arrives. Both layers
                // share one transform, so even fractional pans preserve alignment.
                var diffuse = new Canvas
                {
                    Width = panel.Width, Height = _stride, RenderTransform = panel.RenderTransform,
                    CacheMode = new BitmapCache(.5),
                    Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 15 }
                };
                ActiveMist.Children.Add(diffuse);
                _panels.Add(i,(panel,diffuse,lifetime));
                ActiveCanvas.Children.Add(panel);
                var cells=_perPanel switch { 3=>Triptych,8=>Mosaic,6=>Compact,4=>Four,_=>Single };
                int units=_perPanel switch { 3=>3,8=>5,6=>3,4=>2,_=>1 };
                for(int j=0;j<cells.Length;j++)
                {
                    var (x,y,d)=cells[j];
                    if (!StageActive && (i & 1)!=0) y=units-y-d;
                    if ((i & (StageActive ? 1 : 2))!=0) x=(StageActive ? 2 : units)-x-d;
                    int index=((i*_perPanel+j)%total+total)%total;
                    var haze = new Border { Width=_stride*d/units, Height=_stride*d/units };
                    Canvas.SetLeft(haze,_stride*x/units);
                    Canvas.SetTop(haze,_stride*y/units);
                    diffuse.Children.Add(haze);
                    var tile=TideTile(TideTracks[index],_stride*d/units,haze,lifetime.Token);
                    Canvas.SetLeft(tile,_stride*x/units);
                    Canvas.SetTop(tile,_stride*y/units);
                    panel.Children.Add(tile);
                }
            }
        }
        foreach(var pair in _panels)
        {
            var transform=(TranslateTransform)pair.Value.Surface.RenderTransform;
            if (StageActive) transform.Y=pair.Key*_stride-_pan;
            else transform.X=pair.Key*_stride-_pan;
        }
        _offset=_pan*_perPanel/_stride;
        RefreshLocator();
    }


    // The clear print fades into the blurred mosaic along both axes. Neighbours
    // contribute colour even across the boundary between two recycled panels.
    private static LinearGradientBrush Feather(double size, bool vertical)
    {
        double band = Math.Min(.20, 14 / size);
        var mask = new LinearGradientBrush { EndPoint = vertical ? new(0,1) : new(1,0) };
        mask.GradientStops.Add(new(Colors.Transparent,0));
        mask.GradientStops.Add(new(Color.FromArgb(40,0,0,0),band*.25));
        mask.GradientStops.Add(new(Color.FromArgb(215,0,0,0),band*.75));
        mask.GradientStops.Add(new(Colors.Black,band));
        mask.GradientStops.Add(new(Colors.Black,1-band));
        mask.GradientStops.Add(new(Color.FromArgb(215,0,0,0),1-band*.75));
        mask.GradientStops.Add(new(Color.FromArgb(40,0,0,0),1-band*.25));
        mask.GradientStops.Add(new(Colors.Transparent,1));
        mask.Freeze();
        return mask;
    }

    private Button TideTile(Track song, double size, Border haze, CancellationToken ct)
    {
        var title = song.Title + " · " + song.Artist;
        var button = new Button { Width=size, Height=size, Style=(Style)FindResource("SeaTile"),
            Margin=new Thickness(0), Tag=song, ToolTip=title };
        System.Windows.Automation.AutomationProperties.SetName(button, "播放 " + title);
        var layers = new Grid { Width=size, Height=size, IsHitTestVisible=false };
        button.Content=layers;
        var art = new Border { Background=(Brush)FindResource("SelectedBrush"), OpacityMask=Feather(size,false), Opacity=.94 };
        haze.SetBinding(Border.BackgroundProperty, new Binding("Background") { Source=art });
        if (StageActive)
        {
            var note=new CenteredGlyph { Text="♪", FontSize=32, Foreground=(Brush)FindResource("MutedBrush"), HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            layers.Children.Add(note);
            art.Background=Brushes.Transparent;
        }
        layers.Children.Add(new Border { Child=art, OpacityMask=Feather(size,true) });
        var caption = new StackPanel { VerticalAlignment=VerticalAlignment.Bottom, Margin=new Thickness(14,0,14,14) };
        var name = WallLabel(song.Title, Math.Clamp(size*.069,11,17));
        name.Foreground=Brushes.White;
        name.FontWeight=FontWeights.SemiBold;
        caption.Children.Add(name);
        if (size > 146)
        {
            var artist = WallLabel(song.Artist,12);
            artist.Foreground=Brushes.White;
            artist.Opacity=.86;
            caption.Children.Add(artist);
        }
        var shade = new LinearGradientBrush { EndPoint = new(0,1) };
        shade.GradientStops.Add(new(Color.FromArgb(0,8,18,36),0));
        shade.GradientStops.Add(new(Color.FromArgb(182,8,18,36),.74));
        shade.GradientStops.Add(new(Color.FromArgb(0,8,18,36),1));
        var info = new Border { Child=caption, Background=shade, OpacityMask=Feather(size,false), Height=Math.Min(96,size*.58),
            VerticalAlignment=VerticalAlignment.Bottom, Opacity=!StageActive && size>=166 ? 1 : 0 };
        layers.Children.Add(info);
        var glyph = new CenteredGlyph { Text="\uE768", FontSize=16 };
        glyph.SetResourceReference(CenteredGlyph.ForegroundProperty, "TextBrush");
        var play = new Border { CornerRadius=new(20), Width=38, Height=38, Child=glyph, Opacity=0 };
        play.SetResourceReference(Border.BackgroundProperty, "ButtonHoverBrush");
        layers.Children.Add(play);
        void FocusArt()
        {
            bool on = (button.IsMouseOver && !_dragging) || button.IsKeyboardFocused;
            play.Opacity=on ? 1 : 0;
            info.Opacity=on || !StageActive && size>=166 ? 1 : 0;
            art.Opacity=on ? 1 : .94;
        }
        button.MouseEnter += (_,_) => FocusArt();
        button.MouseLeave += (_,_) => FocusArt();
        button.IsKeyboardFocusedChanged += (_,_) => FocusArt();
        button.Click += (_,_) => { if (!_dragging) Vm.Run(() => StageActive ? PlayWallSongAsync(song) : Vm.PlayFromListAsync(song,TideTracks)); };
        if (song.IsLocal) _=LoadLocalArtAsync(art,song,ct);
        else _ = LoadWallArtAsync(art,song.CoverArt,ct,size>195 ? 560 : size>105 ? 384 : 192);
        return button;
    }

    private async Task LoadLocalArtAsync(Border frame,Track song,CancellationToken ct)
    {
        try
        {
            var cover=await Vm.Covers.LocalThumbnailAsync(song,ct);
            if (!ct.IsCancellationRequested && cover!=null) frame.Background=new ImageBrush(cover) { Stretch=Stretch.UniformToFill };
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Store.Log("WARNING","专辑墙封面 "+ex.GetType().Name); }
    }
}
