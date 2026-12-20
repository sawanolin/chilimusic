using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static ChiliMusic.UiFactory;

namespace ChiliMusic;

internal sealed class ListeningWindow : DialogShell
{
    private readonly PlayerViewModel _vm;
    private readonly StackPanel _stack = new();
    private readonly ScrollViewer _scroll;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Slider _volume = RangeSlider(0,100,.5,0);
    private readonly TextBlock _level = Text("",15);
    private readonly Button _mute;
    private readonly TextBlock _message = Text("",12);
    private int _revision=-1, _band=6;
    private bool _sync;

    public ListeningWindow(PlayerViewModel vm) : base("听音空间 · 调音",660,Math.Min(820,SystemParameters.WorkArea.Height-34))
    {
        _vm=vm;
        _scroll = new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Content=_stack };
        Body.Children.Add(_scroll);
        _mute=Button("静音",vm.ToggleMute);
        _volume.ValueChanged+=(_,_)=>{ if (!_sync) vm.Volume=_volume.Value; Refresh(); };
        _timer.Tick+=(_,_)=>Refresh();
        Loaded+=(_,_)=>_timer.Start();
        Closed+=(_,_)=>_timer.Stop();
        Refresh();
    }

    private static Slider RangeSlider(double min,double max,double step,double value) => new()
    {
        Minimum=min,Maximum=max,TickFrequency=step,SmallChange=step,Value=value,
        IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,Margin=new Thickness(0,6,0,10)
    };
    private static TextBlock Hint(string text)
    {
        var tip=Text(text,12); tip.SetResourceReference(ForegroundProperty,"MutedBrush"); return tip;
    }
    private void Change(string action,double value=0,string? name=null,double gain=0,double q=1,int index=0)
    {
        try
        {
            _vm.Tune(action,value,name,gain,q,index);
            _message.Text=action switch { "copy"=>"已复制到另一组", "band"=>"已应用这一段", "undo"=>"已撤销", _=>"" };
        }
        catch(Exception e) when (e is ArgumentException or InvalidOperationException or System.IO.IOException) { _message.Text=e.Message; }
        Refresh();
    }
    private void Refresh()
    {
        if (_sync) return;
        _sync=true;
        try
        {
            var room=_vm.Room;
            string name=room.Seat switch { 0=>"电脑前",1=>"沙发",_=>room.Phones.Name };
            _level.Text=$"{name}    ·    {_vm.Volume:0.#}%"+(_vm.MobileOutput ? "    ·    调音仅作用于电脑输出" : "");
            _mute.Content=_vm.Settings.Mute ? "取消静音" : "静音";
            _volume.Value=_vm.Volume;
            if (_revision==_vm.TuningRevision) return;
            _revision=_vm.TuningRevision;
            foreach (var element in new FrameworkElement[] { _level,_volume,_mute })
                if (element.Parent is System.Windows.Controls.Panel panel) panel.Children.Remove(element);
            _stack.Children.Clear();
            var exclusive=Check("WASAPI 独占输出",_vm.Settings.Exclusive);
            exclusive.Click+=(_,_)=>Change("exclusive",exclusive.IsChecked==true ? 1 : 0);
            Button Seat(string text,int i)=>Button(text,()=>Change("seat",index:i),room.Seat==i);
            var buttons=Buttons(Button("− 0.5",()=>_vm.Volume-=.5), Button("+ 0.5",()=>_vm.Volume+=.5), _mute,
                Seat("电脑前",0),Seat("沙发",1),Seat("耳机",2));
            _stack.Children.Add(Card("播放输出",_level,_volume,buttons,exclusive,Hint("独占与共享模式分别记住音量。独占模式由播放器直接调节 0–100%，首次使用或切换设备从 10% 以内开始。")));
            _stack.Children.Add(room.Seat==2 ? Headphones(room) : Speaker(room.Speaker));
            var preset=room.Presets[room.Seat];
            var devices=_vm.Player.AudioDevices().Prepend(new AudioDevice("","保持当前设备")).ToList();
            if (devices.All(d=>d.Name!=preset.Device)) devices.Add(new(preset.Device,preset.DeviceLabel+"（未连接）"));
            var device=Combo(devices.Select(d=>d.Description),devices.FindIndex(d=>d.Name==preset.Device));
            var view=Combo(PlayerViewModel.SeatViews,preset.View);
            _stack.Children.Add(Card(PlayerViewModel.SeatNames[room.Seat]+" · 快捷切换",
                Hint("输出设备"),device,Hint("播放界面"),view,
                Button("保存位置偏好",()=>{
                    _vm.BindSeat(devices[device.SelectedIndex],view.SelectedIndex);
                    _message.Text="已保存，下次使用快捷切换时生效。";Refresh();
                }),Hint("切换设备将恢复当前播放进度。耳机沿用所选档案和曲线。")));
            _stack.Children.Add(_message);
        }
        finally { _sync=false; }
    }
    private Border Speaker(SpeakerCorrection s)
    {
        static string Cut(double? v)=>v.HasValue ? $"削减 {v:0.##} dB" : "未测量";
        var stop=Button("停止测量",()=>Change("stop")); stop.IsEnabled=_vm.Measuring;
        var start=Button("播放测量音",()=>Change("measure")); start.IsEnabled=!_vm.Measuring;
        return Card("音箱 · 低频校正",Text(_vm.Measuring ? "正在测量…" : s.Bypass ? "已旁路" : "校正开启"),
            Row("左声道",Text(Cut(s.Left))),Row("右声道",Text(Cut(s.Right))),
            Buttons(Button(s.Bypass ? "启用校正" : "旁路校正",()=>Change("bypass")),start,stop),
            Hint("手机打开「调音」，选同一位置，在耳朵高度测量并保存。测量会暂停音乐，依次播放左右声道的参考音和低频音。"));
    }
    private Border Headphones(ListeningRoom room)
    {
        var p=room.Phones;
        var profiles=Combo(room.Profiles.Select(x=>x.Name),room.Profile);
        profiles.SelectionChanged+=(_,_)=>{ if (!_sync && profiles.SelectedIndex>=0) Change("profile",index:profiles.SelectedIndex); };
        var name=Input("",160); name.MaxLength=32;
        var bands=Combo(p.Active.Select((b,i)=>$"{i+1}     {ListeningRoom.Labels[i]}      {b.Hz:0.##} Hz      {b.Gain:0.##} dB"),_band);
        var hz=Input("",90); var gain=RangeSlider(-12,12,.25,0); var q=RangeSlider(.1,10,.1,1);
        var values=Text(""); var tip=Hint("");
        void ValueLabel()=>values.Text=$"      增益 {gain.Value:0.##} dB     ·     Q {q.Value:0.0}";
        void Select()
        {
            var b=p.Active[_band]; hz.Text=b.Hz.ToString("0.##"); gain.Value=b.Gain; q.Value=b.Q;
            tip.Text=ListeningRoom.Tips[_band]; ValueLabel();
        }
        bands.SelectionChanged+=(_,_)=>{ if (bands.SelectedIndex>=0) { _band=bands.SelectedIndex; Select(); } };
        gain.ValueChanged+=(_,_)=>ValueLabel(); q.ValueChanged+=(_,_)=>ValueLabel(); Select();
        void Apply()
        {
            if (!double.TryParse(hz.Text,out double value) || !double.IsFinite(value) || value<20 || value>20000) { _message.Text="中心频率应在 20 到 20000 Hz 之间"; return; }
            Change("band",value,gain:gain.Value,q:q.Value,index:_band);
        }
        var undo=Button("撤销",()=>Change("undo")); undo.IsEnabled=_vm.CanUndo;
        var sliders=new System.Windows.Controls.Primitives.UniformGrid { Columns=2,Children={ Row("增益",gain),Row("     Q",q) } };
        return Card("耳机 · 参数均衡器",profiles,
            new WrapPanel { Children={ Text("新档案名称    "),name,Button("新建耳机",()=>Change("create",name:name.Text)) } },
            Buttons(Button("曲线 A",()=>Change("curve"),!p.UseB && !p.Bypass),Button("曲线 B",()=>Change("curve",index:1),p.UseB && !p.Bypass),
                Button(p.Bypass ? "恢复曲线" : "旁路对比",()=>Change("bypass"),p.Bypass)),
            Hint($"曲线 {(p.UseB ? "B" : "A")}   ·   {(p.Bypass ? "已旁路" : "已选择")}   ·   共用预衰减 −{p.Headroom:0.##} dB"),bands,
            new WrapPanel { Children={ Text("中心频率  Hz    "),hz,values } },sliders,tip,
            Buttons(Button("应用这一段",Apply,true),undo,Button("曲线归零",()=>Change("reset")),Button("复制到另一组",()=>Change("copy"))),
            Hint("可先保留 A 原声，B 每次只调一段，建议 0.25–0.5 dB。Q 越小影响范围越宽，初次可用 1。"));
    }
}
