using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace ChiliMusic;

// Animate presentation between authoritative engine samples. Seeking and lyric timing
// always use the real playback position, never this interpolated display value.
public sealed class PlaybackSeekSlider : Slider
{
    public static readonly DependencyProperty PlaybackPositionProperty = DependencyProperty.Register(nameof(PlaybackPosition), typeof(double), typeof(PlaybackSeekSlider), new PropertyMetadata(0d, SampleChanged));
    public static readonly DependencyProperty PlaybackActiveProperty = DependencyProperty.Register(nameof(PlaybackActive), typeof(bool), typeof(PlaybackSeekSlider), new PropertyMetadata(false, ActivityChanged));
    public double PlaybackPosition { get => (double)GetValue(PlaybackPositionProperty); set => SetValue(PlaybackPositionProperty, value); }
    public bool PlaybackActive { get => (bool)GetValue(PlaybackActiveProperty); set => SetValue(PlaybackActiveProperty, value); }
    private Popup? _tip;
    private readonly SeekWave _wave=new();
    private Task<int[]>? _analysis;
    private double _previewX;
    private async void WatchWave(Task<int[]> task)
    {
        _analysis=task;
        try { await task; }
        catch (OperationCanceledException) { return; }
        if (_analysis==task && _tip?.IsOpen==true) ShowPreview(_previewX);
    }
    private readonly TextBlock[] _lines=Enumerable.Range(0,4).Select(i=>new TextBlock {
        FontSize=i==2 ? 14 : 12, FontWeight=i is 0 or 2 ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground=i==0 ? Brushes.PaleTurquoise : Brushes.White,Opacity=i is 1 or 3 ? .65 : 1,
        TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,MaxWidth=314,
        Margin=new Thickness(0,2,0,2)
    }).ToArray();
    private long _sampleTime;
    private bool _rendering, _interacting, _dragging, _dragCommitted;
    public PlaybackSeekSlider()
    {
        Style = (Style)Application.Current.Resources[typeof(Slider)]; IsMoveToPointEnabled = true;
        SetBinding(MaximumProperty, new Binding("Duration")); SetBinding(PlaybackPositionProperty, new Binding("Position")); SetBinding(PlaybackActiveProperty, new Binding("IsProgressMoving"));
        var seekStyle = new Style(typeof(PlaybackSeekSlider), Style);
        var noDuration = new DataTrigger { Binding = new Binding("Duration"), Value = 0d };
        noDuration.Setters.Add(new Setter(VisibilityProperty, Visibility.Hidden));
        seekStyle.Triggers.Add(noDuration); Style = seekStyle;
        Loaded += (_, _) => { _sampleTime = Stopwatch.GetTimestamp(); Value = PlaybackPosition; UpdateRendering(); };
        Unloaded += (_, _) => { HidePreview(); StopRendering(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) HidePreview(); UpdateRendering(); };
        PreviewMouseMove += (_,e)=>ShowPreview(e.GetPosition(this).X);
        MouseLeave += (_,_)=>{ if (!_dragging) HidePreview(); };
        AddHandler(Thumb.DragDeltaEvent,new DragDeltaEventHandler((_,_)=>ShowPreview(Mouse.GetPosition(this).X)));
        AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((_,_)=>HidePreview()));
        AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => { _interacting = _dragging = true; _dragCommitted = false; }));
        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) => { _dragging = false; _dragCommitted = true; if (!e.Canceled) Commit(); else { _interacting = false; Value = PlaybackPosition; } }));
    }
    internal static string[] PreviewAt(PlayerViewModel vm,double time)
    {
        string clock=TimeSpan.FromSeconds(time).ToString(time>=3600 ? @"h\:mm\:ss" : @"m\:ss");
        var lines=vm.LyricLines;
        int index=lines.Count-1;
        while(index>=0 && !(lines[index].Time is double t && t<=time+vm.LyricOffset)) index--;
        string Row(int i)=>i>=0 && i<lines.Count && lines[i].Time!=null ? lines[i].Text : "";
        return [clock,Row(index-1),Row(index),Row(index+1)];
    }
    private void HidePreview() { if (_tip!=null) _tip.IsOpen=false; }
    internal void ShowPreview(double x)
    {
        if (DataContext is not PlayerViewModel vm || Maximum<=0 || !IsVisible || ActualWidth<=0 || vm.Current==null) { HidePreview(); return; }
        if (_tip==null)
        {
            var stack=new StackPanel();
            foreach(var line in _lines) stack.Children.Add(line);
            stack.Children.Insert(1,_wave);
            _tip=new Popup { PlacementTarget=this,Placement=PlacementMode.Relative,AllowsTransparency=true,
                Focusable=false,StaysOpen=true,IsHitTestVisible=false,
                Child=new Border { Background=new SolidColorBrush(Color.FromArgb(239,23,32,43)),CornerRadius=new CornerRadius(13),
                    Padding=new Thickness(15,8,15,8),Child=stack,IsHitTestVisible=false } };
        }
        var track=Template.FindName("PART_Track",this) as System.Windows.Controls.Primitives.Track;
        double point=track?.ValueFromPoint(TranslatePoint(new Point(x,0),track)) ?? x/ActualWidth*Maximum;
        double value=_dragging ? Value : double.IsFinite(point) ? Math.Clamp(point,Minimum,Maximum) : PlaybackPosition;
        _previewX=x;
        var task=vm.PreviewWaveAsync();
        if (!task.IsCompleted && task!=_analysis) WatchWave(task);
        _wave.Set(task.IsCompletedSuccessfully ? task.Result : [],value/Maximum);
        var text=PreviewAt(vm,value);
        for(int i=0;i<4;i++)
        {
            _lines[i].Text=text[i];
            _lines[i].Visibility=string.IsNullOrWhiteSpace(text[i]) ? Visibility.Collapsed : Visibility.Visible;
        }
        _tip.Child.Measure(new System.Windows.Size(350,200));
        _tip.HorizontalOffset=Math.Clamp(x,0,ActualWidth)-_tip.Child.DesiredSize.Width*.5;
        _tip.VerticalOffset=-_tip.Child.DesiredSize.Height-7;
        _tip.IsOpen=true;
    }
    private static void SampleChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var slider = (PlaybackSeekSlider)owner; slider._sampleTime = Stopwatch.GetTimestamp();
        if (!slider._interacting && (!slider.PlaybackActive || (double)args.NewValue < (double)args.OldValue - .1 || Math.Abs((double)args.NewValue - slider.Value) > .75)) slider.Value = (double)args.NewValue;
        slider.UpdateRendering();
    }
    private static void ActivityChanged(DependencyObject owner, DependencyPropertyChangedEventArgs args)
    {
        var slider = (PlaybackSeekSlider)owner; slider._sampleTime = Stopwatch.GetTimestamp();
        if (!slider._interacting) slider.Value = slider.PlaybackPosition;
        slider.UpdateRendering();
    }
    private void UpdateRendering()
    {
        bool active = IsLoaded && IsVisible && PlaybackActive;
        if (active && !_rendering) { CompositionTarget.Rendering += Render; _rendering = true; }
        else if (!active) StopRendering();
    }
    private void StopRendering() { if (!_rendering) return; CompositionTarget.Rendering -= Render; _rendering = false; }
    private void Render(object? sender, EventArgs args)
    {
        if (_interacting || !PlaybackActive) return;
        double elapsed = Math.Clamp((Stopwatch.GetTimestamp() - _sampleTime) / (double)Stopwatch.Frequency, 0, .3);
        double target = Math.Clamp(PlaybackPosition + elapsed, Minimum, Maximum);
        if (target >= Value || Math.Abs(target - Value) > .75) Value = target;
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e) { _interacting = true; _dragCommitted = false; base.OnPreviewMouseLeftButtonDown(e); }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e); HidePreview(); if (!_dragging && !_dragCommitted) Commit(); _dragCommitted = false;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (!_dragging) _interacting = false; }
    protected override void OnPreviewKeyDown(KeyEventArgs e) { if (e.Key==Key.Escape) HidePreview(); if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) _interacting = true; base.OnPreviewKeyDown(e); }
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e); if (_interacting && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) Commit();
    }
    private void Commit()
    {
        if (DataContext is PlayerViewModel vm) vm.Seek(Value);
        _interacting = false; _sampleTime = Stopwatch.GetTimestamp(); Value = PlaybackPosition;
    }
}
