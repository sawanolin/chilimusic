using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ChiliMusic;

public partial class MainWindow
{
    private static readonly (int X,int Y,int Side)[] Triptych=[(0,0,2),(0,2,1),(1,2,1)];
    private Canvas ActiveCanvas => StageActive ? StageWall : Sea;
    private Canvas ActiveMist => StageActive ? StageMist : SeaMist;
    internal bool StageActive => Stage?.Visibility==Visibility.Visible || PoolActive;
    internal bool WallActive => StageActive && StageWall.IsVisible && _rendering && Vm.Queue.Count>0;
    private double _savedOffset;
    private bool _savedPaused;
    private int _lastQueueIndex=-1;
    private readonly DispatcherTimer _stageClock=new(){ Interval=TimeSpan.FromMilliseconds(200) };
    private readonly DoubleAnimation _spin=new(0,360,TimeSpan.FromSeconds(68)){RepeatBehavior=RepeatBehavior.Forever};
    private AnimationClock? _recordClock;
    private (string Current, string Next)? _lastLines;
    internal bool StageFromPhone { get; private set; }
    private void EnterStage(object sender, RoutedEventArgs e) => SetStageActive(true);
    private void StageToLyrics(object sender, RoutedEventArgs e)
    {
        SetStageActive(false);
        Host.ShowImmersive();
    }
    private void LeaveStage(object sender,RoutedEventArgs e)=>SetStageActive(false);
    private void StageSize(object sender, SizeChangedEventArgs e)
    {
        if (StageActive) ScheduleWall();
    }
    private void ScheduleWall()
    {
        _layoutDelay.Stop(); _layoutDelay.Tick-=BuildTide; _layoutDelay.Tick+=BuildTide;
        _layoutDelay.Start();
    }
    private void StageQueueChanged(object? sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (Vm.Queue.Count>0) StageHeading.Text=StageFromPhone ? "远程播放" : "专辑墙播放";
        _wallGeneration++; StageEmpty.Visibility=Vm.Queue.Count>0 ? Visibility.Collapsed : Visibility.Visible;
        _lastQueueIndex=-1;
        if (PoolActive) { ResetPoolFrame(); return; }
        ClearSea(); ScheduleWall();
    }
    internal void SetStageActive(bool enabled, bool fromPhone=false)
    {
        if (enabled==StageActive) return;
        if (!enabled) ClosePool(false);
        StageFromPhone=enabled && fromPhone;
        _layoutDelay.Stop(); ClearSea();
        if (enabled)
        {
            StageArtwork.OpacityMask = GlassArtwork.Feather;
            RecordDetail.OpacityMask = GlassArtwork.Detail;
            RecordLight.Background = GlassArtwork.Reflection;
            StageHeading.Text=fromPhone ? "远程播放" : "专辑墙播放";
            _suggestions.IsOpen=false; FilterPopup.IsOpen=false;
            _savedOffset=_offset; _savedPaused=_paused; _paused=!SystemParameters.ClientAreaAnimation;
            _lastQueueIndex=Vm.Index; _offset=Math.Max(0,Vm.Index/3*3);
            LibraryShell.Visibility=Visibility.Collapsed; Stage.Visibility=Visibility.Visible;
            StageEmpty.Visibility=Vm.Queue.Count>0 ? Visibility.Collapsed : Visibility.Visible;
            Vm.Queue.CollectionChanged+=StageQueueChanged;
            Timeline.SetDesiredFrameRate(_spin, 30);
            _recordClock=_spin.CreateClock(); RecordSpin.ApplyAnimationClock(RotateTransform.AngleProperty,_recordClock);
            _stageClock.Tick+=StagePlayback; _stageClock.Start(); StagePlayback(null,EventArgs.Empty);
            UpdateLayout(); BuildTide(null,EventArgs.Empty);
        }
        else
        {
            Vm.Queue.CollectionChanged-=StageQueueChanged;
            _stageClock.Stop(); _stageClock.Tick-=StagePlayback;
            _recordClock?.Controller?.Stop(); _recordClock=null;
            RecordSpin.ApplyAnimationClock(RotateTransform.AngleProperty,null);
            StageLyrics.Children.Clear(); _lastLines=null;
            Stage.Visibility=Visibility.Collapsed; LibraryShell.Visibility=Visibility.Visible;
            _offset=_savedOffset; _paused=_savedPaused; RefreshTide();
        }
    }
    private void StagePlayback(object? sender,EventArgs e)
    {
        if (!StageActive) return;
        if (PoolActive) { UpdatePool(); return; }
        if (_lastQueueIndex!=Vm.Index)
        {
            _lastQueueIndex=Vm.Index;
            if (_rendering) RefreshLocator();
            if (!_rendering) _offset=Math.Max(0,Vm.Index/3*3);
        }
        bool playing=Vm.MobileOutput ? Vm.MobilePlaying : !Vm.Player.IsIdle && !Vm.Player.IsPaused;
        var controller=_recordClock?.Controller;
        if (playing && IsVisible && WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation)
            controller?.Resume();
        else controller?.Pause();
        string line=Vm.LyricText,next=Vm.NextLyricText;
        if (Vm.Current==null) { line=Vm.Queue.Count>0 ? "轻点左侧封面播放" : "暂无播放队列"; next=""; }
        if (_lastLines == (line,next)) return;
        _lastLines=(line,next);
        var length=TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 460 : 1);
        foreach (Viewbox old in StageLyrics.Children.OfType<Viewbox>().ToArray())
        {
            var fade=new DoubleAnimation(0,length);
            fade.Completed+=(_,_)=>StageLyrics.Children.Remove(old);
            old.BeginAnimation(OpacityProperty,fade);
            old.RenderTransform.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(-9,length));
        }
        TextBlock Lyric(string text,double size,double opacity)=>new()
        {
            Text=text,FontSize=size,FontWeight=FontWeights.Medium,Opacity=opacity,
            TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,
            LineHeight=size*1.44,LineStackingStrategy=LineStackingStrategy.BlockLineHeight,
            ToolTip=text
        };
        // Wrap both sentences at the available width first. Only scale the pair
        // down if the wrapped text would exceed the reserved lyric area.
        var currentLine=Lyric(line,23,1);
        var followingLine=Lyric(next,18,.72);
        followingLine.Margin=new Thickness(0,10,0,0);
        followingLine.Visibility=string.IsNullOrWhiteSpace(next) ? Visibility.Collapsed : Visibility.Visible;
        var lines=new StackPanel { Children={ new BalancedLyric { Child=currentLine },new BalancedLyric { Child=followingLine } } };
        lines.SetBinding(WidthProperty,new Binding(nameof(ActualWidth)) { Source=StageLyrics });
        var pair=new Viewbox { Child=lines,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
            Margin=new Thickness(0,11,0,11),RenderTransform=new TranslateTransform() };
        StageLyrics.Children.Add(pair);
        pair.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,length));
        pair.RenderTransform.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(9,0,length)
            { EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } });
    }

    // Keep the number of lines, but share the words between them so the last
    // line does not consist of just one or two characters on a large display.
    private sealed class BalancedLyric : Decorator
    {
        private double _width;
        protected override System.Windows.Size MeasureOverride(System.Windows.Size available)
        {
            Child.Measure(available);
            var original=Child.DesiredSize;
            _width=available.Width;
            if (!double.IsFinite(_width) || Child is not TextBlock text || original.Height<=text.LineHeight+text.Margin.Top+1)
                return original;
            double low=0;
            for(int i=0;i<8 && _width-low>4;i++)
            {
                double test=(low+_width)*.5;
                Child.Measure(new System.Windows.Size(test,available.Height));
                if (Child.DesiredSize.Height>original.Height+.5) low=test;
                else _width=test;
            }
            Child.Measure(new System.Windows.Size(_width,available.Height));
            return original;
        }
        protected override System.Windows.Size ArrangeOverride(System.Windows.Size size)
        {
            double width=Math.Min(_width,size.Width);
            Child.Arrange(new Rect((size.Width-width)/2,0,width,size.Height));
            return size;
        }
    }

    internal object MirroredWall=>new { pool=PoolSnapshot, active=WallActive, tones=StageBase.StageColors, generation=_wallGeneration, offset=_offset, paused=_paused, count=Vm.Queue.Count,cells=3 };
    internal object WallSlice(int panel,Func<Track,object> song)
    {
        if (!WallActive || Math.Abs((double)panel)>1000000) throw new ArgumentException();
        int n=Vm.Queue.Count;
        return new { position=MirroredWall, units=3, cells=Triptych.Select(c=>new[]{c.X,c.Y,c.Side}).ToArray(), first=panel-2,
            tracks=Enumerable.Range((panel-2)*3,18).Select(i=>song(Vm.Queue[(i%n+n)%n])).ToArray() };
    }
    internal void MoveAlbumWall(double position,int generation)
    {
        if (generation!=_wallGeneration || !WallActive || !double.IsFinite(position) || Math.Abs(position)>1000000) throw new ArgumentException();
        _velocity=_remaining=0; _resume=Environment.TickCount64+3000;
        _pan=position*_stride; PlacePanels();
    }
    internal void PauseAlbumWall() { if(StageActive) ToggleTide(this,new RoutedEventArgs()); }
    internal Task PlayWallSongAsync(Track song)
    {
        int index=Vm.Queue.IndexOf(song);
        if (!WallActive || index<0) throw new ArgumentException();
        return Vm.PlayAsync(index);
    }
}
