using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChiliMusic;

public sealed record ListeningBand(double Hz, double Gain, double Q);
public sealed class HeadphoneProfile
{
    public string Name { get; set; } = "EDXS";
    public ListeningBand[] A { get; set; } = Flat();
    public ListeningBand[] B { get; set; } = Flat();
    public bool UseB { get; set; }
    public bool Bypass { get; set; }
    [JsonIgnore] public ListeningBand[] Active => UseB ? B : A;
    public double Headroom => Math.Max(A.Sum(x => Math.Max(0,x.Gain)), B.Sum(x => Math.Max(0,x.Gain)));
    public static ListeningBand[] Flat() => new[] { 40, 90, 200, 500, 1500, 3200, 5500, 8500, 12000 }.Select(h => new ListeningBand(h,0,1)).ToArray();
}

public sealed class SpeakerCorrection
{
    public double? Left { get; set; }
    public double? Right { get; set; }
    public bool Bypass { get; set; }
}

public sealed class SeatPreset
{
    public string Device { get; set; } = "";
    public string DeviceLabel { get; set; } = "";
    public int View { get; set; }
}

public sealed class ListeningRoom
{
    public SeatPreset[] Presets { get; set; } = [new(),new(),new()];
    public int Seat { get; set; }
    public int Profile { get; set; }
    public List<HeadphoneProfile> Profiles { get; set; } = [new()];
    public SpeakerCorrection[] Speakers { get; set; } = [new(),new()];
    [JsonIgnore] public HeadphoneProfile Phones => Profiles[Profile];
    [JsonIgnore] public SpeakerCorrection Speaker => Speakers[Seat];
    internal static readonly string[] Labels = ["超低频","低频力度","低中频","中频厚度","人声","存在感","高频 · 齿音","明亮度","空气感"];
    internal static readonly string[] Tips = ["控制深沉的下潜感。","调整鼓点与低音的力度。","略减可缓解浑浊感。","调节人声和乐器的厚度。","小幅提升可拉近人声。","提升清晰度，过多易刺耳。","提亮擦音细节，略降可减轻齿音。","调整镲片与泛音亮度。","增加延伸感，建议小幅调整。"];
    internal static double Range(double n, double min, double max) =>
        double.IsFinite(n) && n >= min && n <= max ? n : throw new ArgumentException("参数超出范围");
    internal void Validate()
    {
        if (Presets is not { Length:3 } || Presets.Any(p=>p==null || p.View is <0 or >3 || p.Device==null))
            Presets=[new(),new(),new()];
        Range(Seat,0,2); Range(Profiles.Count,1,32); Range(Profile,0,Profiles.Count-1);
        if (Speakers.Length != 2) throw new ArgumentException();
        foreach (var s in Speakers) { Range(s.Left ?? 0,0,12); Range(s.Right ?? 0,0,12); }
        foreach (var p in Profiles)
        {
            if (string.IsNullOrWhiteSpace(p.Name) || p.Name.Length>32 || p.A.Length!=Labels.Length || p.B.Length!=Labels.Length) throw new ArgumentException();
            foreach (var b in p.A.Concat(p.B)) { Range(b.Hz,20,20000); Range(b.Q,.1,10); Range(b.Gain,-12,12); }
        }
    }

    internal IEnumerable<string> Filters()
    {
        if (Seat==2)
        {
            if (Phones.Bypass) yield break;
            if (Phones.Headroom>0) yield return FormattableString.Invariant($"volume=-{Phones.Headroom:0.###}dB");
            foreach (var b in Phones.Active.Where(x=>x.Gain!=0))
                yield return FormattableString.Invariant($"equalizer=f={b.Hz:0.##}:t=q:w={b.Q:0.###}:g={b.Gain:0.###}");
        }
        else if (!Speaker.Bypass)
        {
            if (Speaker.Left is > 0) yield return FormattableString.Invariant($"equalizer=f=80:t=q:w=0.8:g=-{Speaker.Left:0.##}:c=FL");
            if (Speaker.Right is > 0) yield return FormattableString.Invariant($"equalizer=f=80:t=q:w=0.8:g=-{Speaker.Right:0.##}:c=FR");
        }
    }
}

public sealed partial class PlayerViewModel
{
    public ListeningRoom Room => Settings.Listening;
    internal int TuningRevision { get; private set; }
    internal static readonly string[] SeatNames=["电脑前","沙发","耳机"];
    internal static readonly string[] SeatViews=["保持当前界面","曲库","专辑墙","唱片池"];
    internal string[] SeatTips => Enumerable.Range(0,3).Select(i=>{
        var p=Room.Presets[i];
        string audio=i==2 ? Room.Phones.Name+(Room.Phones.Bypass ? " · 旁路" : Room.Phones.UseB ? " · 曲线 B" : " · 曲线 A")
            : Room.Speakers[i].Bypass ? "校正旁路" : Room.Speakers[i].Left==null && Room.Speakers[i].Right==null ? "未测量"
            : $"低频削减 左 {Room.Speakers[i].Left??0:0.#} / 右 {Room.Speakers[i].Right??0:0.#} dB";
        string device=p.Device.Length==0 ? "保持当前设备" : p.DeviceLabel;
        return $"{SeatNames[i]} · {device} · {audio} · {SeatViews[p.View]}"+
            (Settings.Exclusive && p.Device.Length>0 && p.Device!=Settings.AudioDevice ? " · 独占切换最高 10%" : "");
    }).ToArray();
    internal void QuickSeat(int index)
    {
        ListeningRoom.Range(index,0,2);
        var device=Room.Presets[index].Device;
        if (device.Length>0 && device!=Settings.AudioDevice)
        {
            if (!Player.AudioDevices().Any(d=>d.Name==device))
                throw new ArgumentException("该位置的输出设备未连接，请在调音中重新绑定。");
            var updated=JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(Settings))!;
            updated.Listening.Seat=index;
            UpdateSettings(updated,Password);
        }
        else Tune("seat",index:index);
        if (Application.Current is App app) app.ApplySeatView(Room.Presets[index].View);
    }
    internal void BindSeat(AudioDevice device,int view)
    {
        ListeningRoom.Range(view,0,3);
        Room.Presets[Room.Seat]=new() { Device=device.Name, DeviceLabel=device.Description, View=view };
        TuningRevision++; SaveSettings(); Changed(nameof(Room));
    }
    internal bool Measuring => _probe != null;
    private MpvPlayerService? _probe;
    private (HeadphoneProfile Profile, bool B, ListeningBand[] Bands)? _undo;
    internal bool CanUndo => _undo is { } u && u.Profile == Room.Phones && u.B == Room.Phones.UseB;

    internal void Tune(string action, double value=0, string? name=null, double gain=0, double q=1, int index=0)
    {
        var room = Room;
        var phones = room.Phones;
        void Remember() => _undo=(phones,phones.UseB,phones.Active.ToArray());
        switch (action)
        {
            case "seat":
                ListeningRoom.Range(index,0,2);
                StopProbe(); room.Seat=index; break;
            case "exclusive":
                if (Settings.Exclusive == (value==1)) return;
                var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(Settings))!;
                copy.Exclusive = value==1; UpdateSettings(copy,Password); return;
            case "profile": ListeningRoom.Range(index,0,room.Profiles.Count-1); room.Profile=index; break;
            case "create":
                string label = name?.Trim() ?? "";
                if (label.Length is 0 or >32 || label.Any(char.IsControl) || room.Profiles.Count>=32 ||
                    room.Profiles.Any(x=>x.Name.Equals(label,StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException("请填写不重复的耳机名称，最多 32 个档案。");
                room.Profiles.Add(new() { Name=label }); room.Profile=room.Profiles.Count-1; break;
            case "curve": phones.UseB=index==1; phones.Bypass=false; break;
            case "bypass":
                if (room.Seat==2) phones.Bypass=!phones.Bypass; else room.Speaker.Bypass=!room.Speaker.Bypass;
                break;
            case "band":
                ListeningRoom.Range(index,0,phones.Active.Length-1);
                var band = new ListeningBand(ListeningRoom.Range(value,20,20000), ListeningRoom.Range(gain,-12,12), ListeningRoom.Range(q,.1,10));
                Remember(); phones.Active[index]=band; break;
            case "reset": Remember(); HeadphoneProfile.Flat().CopyTo(phones.Active,0); break;
            case "undo":
                if (!CanUndo) throw new ArgumentException("当前曲线没有可撤销的修改");
                _undo!.Value.Bands.CopyTo(phones.Active,0); _undo=null; break;
            case "copy": phones.Active.CopyTo(phones.UseB ? phones.A : phones.B,0); _undo=null; break;
            case "measure": StartProbe(); return;
            case "stop": StopProbe(); return;
            case "correct":
                if (room.Seat==2 || index!=room.Seat) throw new ArgumentException("请重新选择测量位置");
                ListeningRoom.Range(value,0,12); ListeningRoom.Range(gain,0,12); StopProbe();
                room.Speaker.Left=value; room.Speaker.Right=gain; room.Speaker.Bypass=false; break;
            default: throw new ArgumentException();
        }
        ApplyAudioProcessing(); TuningRevision++; SaveSettings(); Changed(nameof(Room));
    }

    internal static void WriteProbe(Stream stream)
    {
        const int rate=48000, frames=rate*5;
        using var w=new BinaryWriter(stream,System.Text.Encoding.ASCII,true);
        w.Write("RIFF"u8); w.Write(36+frames*4); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate*4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(frames*4);
        for (int i=0;i<frames;i++)
        {
            // Four separated, ramped tones. Compare each speaker's bass to its own reference.
            double t=(double)i/rate-.5;
            int slot=(int)Math.Floor(t);
            double u=t-slot;
            double envelope=Math.Clamp(Math.Min(u,.75-u)/.04,0,1);
            short sample=(short)(1036*envelope*Math.Sin(2*Math.PI*(slot%2==0 ? 500 : 80)*u));
            w.Write(slot is 0 or 1 ? sample : (short)0);
            w.Write(slot is 2 or 3 ? sample : (short)0);
        }
    }

    private void StartProbe()
    {
        if (MobileOutput || Room.Seat==2 || Settings.Mute || Volume<=0 || Measuring) throw new ArgumentException("请先切到电脑音箱播放并解除静音。");
        string file=Path.Combine(Store.Root,"speaker-check.wav");
        using (var stream=File.Create(file)) WriteProbe(stream);
        if (!Player.IsIdle) { double position=Position; Stop(); Position=_restorePosition=position; SaveQueue(); }
        var probe=new MpvPlayerService(new AppSettings { AudioDevice=Settings.AudioDevice, Exclusive=Settings.Exclusive, Volume=Math.Min(Volume,Settings.Exclusive ? 10 : 60) });
        _probe=probe; TuningRevision++;
        void Finish(int error) => _dispatcher.BeginInvoke(() =>
        {
            if (_probe!=probe) return;
            StopProbe(); if (error!=0) Status="测量音播放失败，请检查输出设备";
        });
        probe.Ended+=Finish;
        try { probe.Load(file); _=Task.Delay(8000).ContinueWith(_=>Finish(-1)); }
        catch { StopProbe(); throw; }
    }
    internal void StopProbe()
    {
        if (_probe==null) return;
        var player=_probe; _probe=null; TuningRevision++; player.Dispose();
    }
}
