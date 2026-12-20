using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
namespace ChiliMusic;

public sealed class RelayCommand(Action action) : ICommand
{
    public bool CanExecute(object? p) => true; public void Execute(object? p) => action(); public event EventHandler? CanExecuteChanged { add { } remove { } }
}
public sealed partial class PlayerViewModel : INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Changed([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new(name));
        if (name == nameof(PlayGlyph)) { Changed(nameof(PlayIcon)); Changed(nameof(IsProgressMoving)); }
        if (name == nameof(Position)) Changed(nameof(PositionText));
        if (name == nameof(Duration)) Changed(nameof(DurationText));
        if (name is nameof(MuteText) or nameof(Volume)) Changed(nameof(VolumeIcon));
        if (name == nameof(ModeIcon)) Changed(nameof(IsShuffle));
    }
    public AppSettings Settings { get; }
    public MusicApiClient Api { get; }
    public string CatalogSource { get => Settings.CatalogSource; set { value = value is "netease" or "local" ? value : "navidrome"; if (value == Settings.CatalogSource) return; Settings.CatalogSource = value; SaveSettings(); Changed(); Changed(nameof(IsNeteaseCatalog)); Changed(nameof(IsLocalCatalog)); Changed(nameof(HasDiscovery)); Changed(nameof(ServerConfigured)); Changed(nameof(CatalogName)); _beforeSearch = null; _browseHistory.Clear(); _browseForward.Clear(); Changed(nameof(CanGoForward)); Changed(nameof(CanGoBack)); Run(() => BrowseAsync(IsLocalCatalog ? "本地音乐" : "发现音乐", remember: false)); } }
    public bool HasDiscovery => !IsLocalCatalog;
    public bool IsNeteaseCatalog => Api.UsingNetease;
    public string CatalogName => IsLocalCatalog ? "本地音乐" : Api.SourceName;
    public bool ServerConfigured => IsLocalCatalog || Api.Configured;
    public MpvPlayerService Player { get; }
    public CoverCacheService Covers { get; }
    public MediaSessionService? Media { get; set; }
    public PlaybackQueue Queue { get; } = [];
    public ObservableCollection<Track> Results { get; } = [];
    // A collection reset lets the virtualized grid rebuild once for a whole catalog.
    private sealed class LibraryItems : ObservableCollection<LibraryItem>
    {
        public void Append(IReadOnlyList<LibraryItem> items)
        {
            if (items.Count == 0) return;
            CheckReentrancy();
            foreach (var item in items) Items.Add(item);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }
    private readonly LibraryItems _library = new();
    public ObservableCollection<LibraryItem> Library => _library;
    public int Index { get; private set; } = -1;
    public Track? Current => Index >= 0 && Index < Queue.Count ? Queue[Index] : null;
    public string Title => Current?.Title ?? "尚未播放";
    public string Artist => Current?.Artist ?? "选择音乐";
    public string Album => Current?.Album ?? "";
    public string FavoriteGlyph => Current?.Starred != null ? "♥" : "♡";
    private ImageSource? _cover;
    public ImageSource? Cover { get => _cover; set { _cover = value; Theme.SetCoverAccent(value as System.Windows.Media.Imaging.BitmapSource, Settings.CoverAccent); Changed(); } }
    private string _status = "等待连接";
    public string Status { get => _status; set { _status = value; Changed(); Changed(nameof(HasStatusError)); } }
    public bool HasStatusError => Status.Contains("失败") || Status.Contains("中断") || Status.Contains("重连") || Status.Contains("超时") || Status.Contains("不可") || Status.Contains("异常") || Status.Contains("不兼容") || Status.Contains("无法") || Status.Contains("找不到") || Status.Contains("请先") || Status.Contains("没有可播放");
    private string _section = "最近添加";
    public string Section { get => _section; set { _section = value; Changed(); } }
    private readonly List<Track> _localTracks = [];
    private string _navigation = "最近添加";
    public string Navigation { get => _navigation; private set { _navigation = value; Changed(); } }
    private string _quality = "尚未播放";
    public string Quality { get => _quality; set { _quality = value; Changed(); Changed(nameof(QualityTag)); } }
    public string QualityTag => Quality == "网易云试听" ? "试听" : Quality == "网易云播放" ? "网易云" : Quality.StartsWith("Direct Play") ? "Direct Play" : Quality == "服务端转码" ? "转码播放" : Quality == "手机播放" ? "手机播放" : Quality == "本地播放" ? "本地播放" : Quality == "播放中" ? "播放中" : "未播放";
    private string _audioInfo = "";
    public string AudioInfo { get => _audioInfo; set { _audioInfo = value; Changed(); Changed(nameof(AudioFields)); } }
    public IReadOnlyList<AudioField> AudioFields => AudioInfo.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => { int split = line.IndexOf('：'); return new AudioField(split > 0 ? line[..split] : line, split > 0 ? line[(split + 1)..] : ""); }).ToArray();
    private double _position;
    public double Position { get => _position; private set { if (Math.Abs(_position - value) < .01) return; bool clockChanged = (int)_position != (int)value; _position = value; PropertyChanged?.Invoke(this, new(nameof(Position))); if (clockChanged) { Changed(nameof(PositionText)); Changed(nameof(Time)); } } }
    public double Duration { get; private set; }
    public string Time => $"{Clock(Position)} / {Clock(Duration)}";
    public string PositionText => Clock(Position);
    public string DurationText => Clock(Duration);
    private static string Clock(double n) => TimeSpan.FromSeconds(Math.Max(0, n)).ToString(n >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
    public string PlayGlyph => MobileOutput ? MobilePlaying ? "Ⅱ" : "▶" : Player.IsIdle || Player.IsPaused ? "▶" : "Ⅱ";
    public string PlayIcon => PlayGlyph == "▶" ? "\uE768" : "\uE769";
    public bool IsProgressMoving => MobileOutput ? MobilePlaying : _loaded && !Player.IsIdle && !Player.IsPaused && Player.Get("paused-for-cache") != "yes";
    private bool _progressMoving;
    public string ModeIcon => Settings.Mode switch { PlayMode.Shuffle => "\uE8B1", PlayMode.RepeatOne => "\uE8ED", PlayMode.RepeatAll => "\uE8EE", _ => "\uE72A" };
    public string ModeText => Settings.Mode switch { PlayMode.RepeatAll => "列表循环", PlayMode.RepeatOne => "单曲循环", PlayMode.Shuffle => "随机播放", _ => "顺序播放" };
    // mpv's volume is a software gain. Never derive it from an endpoint or
    // session volume, including while WASAPI owns the output exclusively.
    public double Volume
    {
        get => Settings.Volume;
        set
        {
            if (!double.IsFinite(value)) return;
            Settings.Volume = Math.Clamp(value, 0, 100);
            StoreGain(Settings);
            Player.Volume = Settings.Volume;
            Changed(); SaveSettingsSoon();
        }
    }
    private static void StoreGain(AppSettings settings)
    {
        if (settings.Exclusive)
        {
            settings.ExclusiveVolume = settings.Volume;
            settings.ExclusiveVolumeDevice = settings.AudioDevice;
        }
        else settings.SharedVolume = settings.Volume;
    }
    private static double ExclusiveGain(AppSettings settings) =>
        settings.ExclusiveVolumeDevice == settings.AudioDevice && settings.ExclusiveVolume is double gain
            ? Math.Clamp(gain, 0, 100) : Math.Clamp(settings.Volume, 0, 10);
    public bool IsShuffle => Settings.Mode == PlayMode.Shuffle;
    public string MuteText => Settings.Mute ? "取消静音" : "静音";
    public string VolumeIcon => Settings.Mute ? "\uE74F" : Volume switch
    {
        <= 0 => "\uE992",
        < 34 => "\uE993",
        < 67 => "\uE994",
        _ => "\uE995"
    };
    public string Password { get; private set; }
    public ICommand ToggleCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand FavoriteCommand { get; }
    public ICommand ModeCommand { get; }
    public ICommand MuteCommand { get; }
    public ICommand ShuffleCommand { get; }
    private readonly Dispatcher _dispatcher = Application.Current.Dispatcher;
    private readonly DispatcherTimer _timer = new(); private readonly DispatcherTimer _saveTimer = new();
    private CancellationTokenSource _playCts = new(), _browseCts = new();
    private int _generation, _browseGeneration;
    private double _listened; private long _lastTick;
    private bool _submitted, _loaded, _disposed, _reconnecting, _recoveryLoad;
    private string? _responseType;
    private string? _coverPath;
    private double _restorePosition;
    public PlayerViewModel(AppSettings settings, string password)
    {
        settings.Volume = settings.Exclusive ? ExclusiveGain(settings) : Math.Clamp(settings.Volume, 0, 100);
        StoreGain(settings);
        try { settings.Listening.Validate(); } catch (Exception e) when (e is ArgumentException or NullReferenceException) { settings.Listening = new(); }
        Settings = settings; ApplyLyricAppearance(); Password = password; Api = new(settings, password); Player = new(settings); ApplyAudioProcessing(); Covers = new(Api);
        LocalLibrary = new(settings); Lyrics = new(Api); Offline = new(Api, settings); Playlists = new();
        Api.Netease.AccountChanged += OnNeteaseAccountChanged;
        Offline.CacheExtrasAsync = async (track, ct) => { await Covers.GetPathAsync(track.CoverArt, Settings.CoverCacheMb, ct); await Lyrics.LoadAsync(track, ct); };
        var saved = Store.Read("queue.json", new QueueState()); foreach (var track in saved.Tracks) Queue.Add(track);
        Index = saved.Index >= 0 && saved.Index < Queue.Count ? saved.Index : -1;
        if (Current is { } selected)
        {
            // Saving an idle session must not erase the previous listening position.
            // Populate the UI and the next playback request from the same value.
            Duration = Math.Max(0, selected.Duration);
            Position = _restorePosition = BoundPosition(saved.Position);
        }
        _order.Restore(Queue.Count, saved); if (_order.Cursor < 0 && Index >= 0) _order.Record(Index);
        Queue.CollectionChanged += (_, e) =>
        {
            Changed(nameof(QueueSummary)); Changed(nameof(PrioritySummary));
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) { _order.Reset(Queue.Count); Index = -1; CancelPrepared(); return; }
            int Map(int index) => e.Action switch
            {
                System.Collections.Specialized.NotifyCollectionChangedAction.Add => index >= e.NewStartingIndex ? index + e.NewItems!.Count : index,
                System.Collections.Specialized.NotifyCollectionChangedAction.Remove => index >= e.OldStartingIndex && index < e.OldStartingIndex + e.OldItems!.Count ? -1 : index >= e.OldStartingIndex ? index - e.OldItems!.Count : index,
                System.Collections.Specialized.NotifyCollectionChangedAction.Move => index == e.OldStartingIndex ? e.NewStartingIndex : e.OldStartingIndex < e.NewStartingIndex && index > e.OldStartingIndex && index <= e.NewStartingIndex ? index - 1 : e.NewStartingIndex < e.OldStartingIndex && index >= e.NewStartingIndex && index < e.OldStartingIndex ? index + 1 : index,
                System.Collections.Specialized.NotifyCollectionChangedAction.Reset => -1,
                _ => index
            };
            _order.Remap(Map, Queue.Count, e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add ? Enumerable.Range(e.NewStartingIndex, e.NewItems!.Count) : []);
            Index = Map(Index); CancelPrepared(); if (Current != null && _loaded) PrepareNext();
        };
        LocalLibrary.Updated += OnLocalLibraryUpdated; LocalLibrary.Progress += OnLibraryProgress;
        Offline.Progress += message => _dispatcher.BeginInvoke(() => { if (!_disposed) DownloadStatus = message; });
        Offline.Updated += () => _dispatcher.BeginInvoke(() => { if (_disposed) return; Changed(nameof(OfflineEntries)); Changed(nameof(OfflineSize)); Changed(nameof(IsDownloading)); if (Section == "离线音乐") Run(() => BrowseAsync("离线音乐", remember: false)); });
        Run(LocalLibrary.InitializeAsync);
        ToggleCommand = new RelayCommand(() => Run(ToggleAsync)); NextCommand = new RelayCommand(() => Run(() => NextAsync(false))); PreviousCommand = new RelayCommand(() => Run(PreviousAsync));
        FavoriteCommand = new RelayCommand(() => Run(ToggleFavoriteAsync)); ModeCommand = new RelayCommand(CycleMode); MuteCommand = new RelayCommand(ToggleMute); ShuffleCommand = new RelayCommand(() => { Settings.Mode = Settings.Mode == PlayMode.Shuffle ? PlayMode.Sequential : PlayMode.Shuffle; Changed(nameof(ModeText)); Changed(nameof(ModeIcon)); SaveSettings(); PrepareNext(); });
        _timer.Interval = TimeSpan.FromMilliseconds(500); _timer.Tick += Tick;
        _saveTimer.Interval = TimeSpan.FromSeconds(1); _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveSettings(); };
        Player.Loaded += () => { int generation = _generation; _dispatcher.BeginInvoke(() => { if (!_disposed && generation == _generation) Run(OnLoadedAsync); }); };
        Player.Ended += code => { int generation = _generation; _dispatcher.BeginInvoke(() => { if (_disposed || generation != _generation) return; if (code == 0) { if (_stopAfterCurrent) { CancelSleep(); Stop(); } else if (_preparedIndex < 0) Run(() => NextAsync(true)); } else Run(RecoverDeviceOrNetworkAsync); }); };
        if (Current is { } restored)
            Run(() => restored.IsLocal ? LoadExtrasAsync(restored, _generation, _playCts.Token, updateMedia: false)
                : LoadLyricsAsync(restored, _generation, _playCts.Token));
        _sleepTimer.Interval = TimeSpan.FromSeconds(1); _sleepTimer.Tick += SleepTick;
    }
    public async Task ConnectAsync() { Status = $"正在连接 {Api.SourceName}…"; var version = await Api.PingAsync(); Status = $"已连接 · {version}"; Store.Log("INFO", $"{Api.SourceName} 连接成功"); }
    public void Run(Func<Task> action) => _ = Guard(action);
    private async Task Guard(Func<Task> action)
    {
        try { await action(); } catch (OperationCanceledException) { } catch (Exception e) { Status = e is ApiException ? e.Message : "操作失败，请重试或查看日志。"; Store.Log("ERROR", $"操作失败 {e.GetType().Name}"); }
    }
    public void UpdateSettings(AppSettings updated, string password)
    {
        bool active = !Player.IsIdle, paused = Player.IsPaused; double position = Position;
        bool outputChanged = Settings.AudioDevice != updated.AudioDevice || Settings.Exclusive != updated.Exclusive;
        StoreGain(Settings);
        updated.SharedVolume = Settings.SharedVolume;
        updated.ExclusiveVolume = Settings.ExclusiveVolume;
        updated.ExclusiveVolumeDevice = Settings.ExclusiveVolumeDevice;
        if (outputChanged)
        {
            StopProbe();
            updated.Volume = updated.Exclusive ? ExclusiveGain(updated) : updated.SharedVolume ?? Math.Min(Settings.Volume,10);
        }
        else updated.Volume = Settings.Volume;
        StoreGain(updated);
        _undo=null; TuningRevision++;
        bool connectionChanged = Settings.Server != updated.Server || Settings.Username != updated.Username || Password != password || Settings.AllowUntrustedCertificate != updated.AllowUntrustedCertificate;
        if (outputChanged || connectionChanged) { CancelPrepared(); Player.Stop(); _loaded = false; _timer.Stop(); _playCts.Cancel(); Offline.ProtectedPath = null; }
        if (connectionChanged) Offline.Cancel();
        bool otherServer = !string.Equals(Settings.Server, updated.Server, StringComparison.OrdinalIgnoreCase) || Settings.Username != updated.Username;
        foreach (var prop in typeof(AppSettings).GetProperties()) prop.SetValue(Settings, prop.GetValue(updated));
        Password = password; if (connectionChanged) { Api.Configure(Settings, password); Offline.AccountChanged(); }
        Player.Set("tls-verify", Settings.AllowUntrustedCertificate ? "no" : "yes"); Player.Set("audio-exclusive", Settings.Exclusive ? "yes" : "no");
        Player.Set("audio-device", Settings.AudioDevice); Player.Set("replaygain", Settings.ReplayGain); Player.Set("replaygain-preamp", Settings.ReplayGainPreamp.ToString(System.Globalization.CultureInfo.InvariantCulture)); Player.Set("prefetch-playlist", Settings.PrefetchNext ? "yes" : "no");
        Player.Volume = Settings.Volume; Player.Set("mute", Settings.Mute ? "yes" : "no");
        if (otherServer) { _browseHistory.Clear(); _browseForward.Clear(); Changed(nameof(CanGoForward)); _beforeSearch = null; Changed(nameof(CanGoBack)); Queue.Clear(); Index = -1; Results.Clear(); Library.Clear(); Cover = null; SaveQueue(); RefreshTrack(); }
        CancelPrepared(); Changed(nameof(Volume)); Changed(nameof(MuteText)); Changed(nameof(PlayGlyph)); Changed(nameof(ServerConfigured)); SaveSettings(); Theme.Apply(Settings.Theme, Settings.GradientStrength); Theme.SetCoverAccent(Cover as System.Windows.Media.Imaging.BitmapSource, Settings.CoverAccent); Run(Offline.EnforceLimitAsync); SettingsChanged?.Invoke();
        ApplyAudioProcessing(); ApplyLyricAppearance(); Changed(nameof(Room));
        if (!otherServer && active && Current != null && (outputChanged || connectionChanged)) { _restorePosition = position; Run(async () => { await PlayAsync(Index, true); if (paused) { Player.Pause(); Changed(nameof(PlayGlyph)); } }); }
        else PrepareNext();
    }
    internal void SaveSettingsSoon() { _saveTimer.Stop(); _saveTimer.Start(); }
    public void SaveSettings() => Store.Write("config.json", Settings);
    public void SaveQueue() => Store.Write("queue.json", new QueueState { Tracks = Queue.ToList(), Index = Index, Position = Position, History = _order.History.ToList(), HistoryPosition = _order.Cursor, ShuffleRemaining = _order.Remaining.ToList(), PlayNext = _order.Priority.ToList() });
    private void RefreshTrack() { Changed(nameof(QueueSummary)); Changed(nameof(PrioritySummary)); Changed(nameof(Current)); Changed(nameof(Title)); Changed(nameof(Artist)); Changed(nameof(Album)); Changed(nameof(FavoriteGlyph)); Changed(nameof(PlayGlyph)); }
    public async Task PlayAsync(int index, bool resume = false)
    {
        StopProbe();
        if (index < 0 || index >= Queue.Count) return;
        ClearPlaybackFailure();
        CancelPrepared(); _order.Record(index);
        _playCts.Cancel(); _playCts.Dispose(); _playCts = new(); var ct = _playCts.Token; var generation = ++_generation;
        Player.Stop(); _timer.Stop(); _loaded = false; _reconnecting = false; _recoveryLoad = false; Index = index;
        Duration = Current!.Duration;
        Position = _restorePosition = resume ? BoundPosition(_restorePosition) : 0;
        Changed(nameof(Duration));
        _listened = 0; _submitted = false; _mobileHistoryStarted = false; Cover = null; _coverPath = null; Quality = "正在加载"; AudioInfo = ""; _responseType = null; ClearLyrics(); RefreshTrack(); SaveQueue();
        var track = Current; if (!resume) _recoveryAttempts = 0; Status = $"正在加载 · {track.Title}";
        Offline.ProtectedPath = null;
        if (MobileOutput) { SeekRevision++; _restorePosition = 0; MobilePlaying = true; Quality = "手机播放"; Status = "正在手机播放"; RefreshTrack(); SaveQueue(); _ = LoadExtrasAsync(track, generation, ct); return; }
        try
        {
        if (track.IsLocal) { if (!File.Exists(track.LocalPath)) throw new ApiException("找不到音乐文件，请重新打开。"); Player.LoadSegment(track.LocalPath!, track.StartOffset, track.EndOffset, resume ? _restorePosition : 0); }
        else { string? cached = Offline.GetPath(track); if (cached == null && !track.IsNetease && !Api.NavidromeConfigured) throw new ApiException("请先在设置中连接 Navidrome。"); Offline.ProtectedPath = cached; var url = cached ?? await Api.StreamUrlAsync(track, ct); if (generation != _generation || ct.IsCancellationRequested) return; Player.Load(url, resume ? _restorePosition : 0); }
        } catch (Exception error) when (error is not OperationCanceledException) { SetPlaybackFailure(error is ApiException ? error.Message : "音频加载失败，请重试或跳过此曲。"); throw; }
        _restorePosition = 0;
        _ = LoadExtrasAsync(track, generation, ct);
        await Task.CompletedTask;
    }
    private async Task LoadExtrasAsync(Track track, int generation, CancellationToken ct, bool updateMedia = true)
    {
        Run(() => LoadLyricsAsync(track, generation, ct));
        try
        {
            var path = track.IsLocal ? track.EmbeddedCoverPath ?? new[] { "cover.jpg", "folder.jpg", "cover.png", "folder.png" }.Select(name => Path.Combine(Path.GetDirectoryName(track.LocalPath!)!, name)).FirstOrDefault(File.Exists) : await Covers.GetPathAsync(track.CoverArt, Settings.CoverCacheMb, ct);
            var image = await Task.Run(() =>
            {
                var decoded = CoverCacheService.Load(path);
                if (decoded != null && !ct.IsCancellationRequested) CoverPalette.Sample(decoded);
                return decoded;
            }, ct);
            if (generation != _generation || ct.IsCancellationRequested) return; _coverPath = path; Cover = image;
            if (updateMedia && Media != null) await Media.UpdateAsync(track, path);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Store.Log("WARNING", $"封面或媒体信息更新失败 {e.GetType().Name}"); }
        if (track.IsLocal || track.IsNetease || Offline.GetPath(track) != null) return;
        try { var type = await Api.ProbeTypeAsync(track.Id, ct); if (generation == _generation && !ct.IsCancellationRequested) { _responseType = type; UpdateAudioInfo(); } }
        catch (OperationCanceledException) { }
        catch (Exception e) { Store.Log("WARNING", $"响应格式检查失败 {e.GetType().Name}"); }
    }
    private async Task OnLoadedAsync()
    {
        if (_disposed || MobileOutput) return;
        if (_preparedIndex >= 0 && Player.Get("playlist-pos") == "1")
        {
            int next = _preparedIndex; _preparedIndex = -1; _playCts.Cancel(); _playCts.Dispose(); _playCts = new(); _generation++; Index = next; _order.Next(_order.History.Count > 0 ? _order.History[_order.Cursor] : -1, Settings.Mode, true); _order.Record(next);
            Offline.ProtectedPath = Current?.IsLocal == true ? null : Current == null ? null : Offline.GetPath(Current);
            Position = 0; _listened = 0; _submitted = false; _responseType = null; Cover = null; _coverPath = null; ClearLyrics(); RefreshTrack(); SaveQueue(); _ = LoadExtrasAsync(Current!, _generation, _playCts.Token);
        }
        if (_disposed || Current == null) return; _loaded = true; _reconnecting = false; _lastTick = Stopwatch.GetTimestamp(); _timer.Start();
        if (Current.IsLocal && Current.CuePath == null) { foreach (var field in new[] { "title", "artist", "album" }) { var value = Player.Get("metadata/by-key/" + field); if (!string.IsNullOrWhiteSpace(value)) { if (field == "title") Current.Title = value; else if (field == "artist") Current.Artist = value; else Current.Album = value; } } Current.NotifyMetadata(); RefreshTrack(); SaveLocalLibrary(); }
        RecordListening();
        Status = Current.Preview ? "正在试听 · 完整播放需要相应权益" : "正在播放"; if (Current.IsNetease) Api.Netease.RecordRecent(Current); Duration = Current.EndOffset.HasValue ? Current.EndOffset.Value - Current.StartOffset : Player.Duration > 0 ? Player.Duration - Current.StartOffset : Current.Duration; if (Current.IsLocal) { Current.Duration = Duration; Current.NotifyMetadata(); SaveLocalLibrary(); }
        Changed(nameof(Duration)); Changed(nameof(PlayGlyph)); UpdateAudioInfo();
        PrepareNext();
        Media?.Status(false, false);
        if (!_recoveryLoad) { var playing = Current; if (Media != null) await Media.UpdateAsync(playing, _coverPath); if (!playing.IsLocal) Run(() => ScrobbleQuietlyAsync(playing.Id, false)); ((App)Application.Current).NotifyTrack(playing); }
        _recoveryLoad = false;
    }
    private static string Normalize(string v) => v.ToLowerInvariant() switch { "ape" or "monkey's audio" => "ape", "aac" or "m4a" => "aac", "alac" => "alac", "mp3" or "mp2" => "mp3", "pcm_s16le" or "pcm_s24le" or "pcm_f32le" or "wav" => "pcm", "vorbis" or "ogg" => "vorbis", _ => v.ToLowerInvariant() };
    private void UpdateAudioInfo()
    {
        if (Current == null) return; if (MobileOutput) { Quality = "手机播放"; return; } var codec = Player.Get("audio-codec-name"); var expected = Normalize(Current.Suffix ?? ""); var actual = Normalize(codec);
        bool containerAmbiguous = expected is "aac" or "vorbis" or "dsf" or "dff";
        bool mismatch = codec.Length > 0 && !containerAmbiguous && expected.Length > 0 && actual != expected;
        bool httpMismatch = _responseType != null && Current.ContentType != null && !string.Equals(_responseType, Current.ContentType, StringComparison.OrdinalIgnoreCase) && !(_responseType == "application/octet-stream");
        Quality = Current.IsNetease && Offline.GetPath(Current) != null ? "网易云离线播放" : Current.IsNetease ? Current.Preview ? "网易云试听" : "网易云播放" : Current.IsLocal ? "本地播放" : mismatch || httpMismatch ? "服务端转码" : codec.Length > 0 && expected.Length > 0 && !containerAmbiguous && actual == expected ? "Direct Play" : "播放中";
        var rate = Player.Get("audio-params/samplerate"); var sampleFormat = Player.Get("audio-params/format"); var channels = Player.Get("audio-params/channel-count");
        static string Value(int n, string unit) => n > 0 ? $"{n} {unit}" : "—";
        Changed(nameof(DetailedOutput)); AudioInfo = $"格式：{Current.Format}\n采样率：{(Current.SamplingRate > 0 ? Value(Current.SamplingRate, "Hz") : rate.Length > 0 ? rate + " Hz" : "—")}\n位深：{Value(Current.BitDepth, "bit")}\n声道：{(Current.ChannelCount > 0 ? Current.ChannelCount.ToString() : channels.Length > 0 ? channels : "—")}\n码率：{Value(Current.BitRate, "kbps")}\n播放：{Quality}\n解码：{(codec.Length > 0 ? codec.ToUpperInvariant() : "—")}\n输出：WASAPI{(Settings.Exclusive ? " 独占" : " 共享")}";
        if (!Current.IsLocal && (mismatch || httpMismatch)) Store.Log("WARNING", "服务器返回的 Content-Type / 编码与源文件不同，可能发生服务器端转码。");
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (!_loaded || Current == null) return;
        var now = Stopwatch.GetTimestamp(); double elapsed = (now - _lastTick) / (double)Stopwatch.Frequency; _lastTick = now;
        Position = Math.Max(0, Player.Position - Current.StartOffset); double duration = Current.EndOffset.HasValue ? Current.EndOffset.Value - Current.StartOffset : Player.Duration > 0 ? Player.Duration - Current.StartOffset : Current.Duration; if (Math.Abs(Duration - duration) > .01) { Duration = duration; Changed(nameof(Duration)); }
        UpdateLyricPosition();
        bool paused = Player.IsPaused; bool idle = Player.IsIdle; Media?.Status(idle, paused);
        if (!paused && !idle && Player.Get("paused-for-cache") != "yes") _listened += Math.Min(elapsed, 2);
        if (!Current.IsLocal && !_submitted && Duration > 0 && _listened >= Math.Min(Duration / 2, 240)) { _submitted = true; var id = Current.Id; Run(() => ScrobbleQuietlyAsync(id, true)); }
        bool moving = !paused && !idle && Player.Get("paused-for-cache") != "yes";
        if (moving != _progressMoving) { _progressMoving = moving; Changed(nameof(IsProgressMoving)); }
        _timer.Interval = TimeSpan.FromMilliseconds(paused ? 500 : Application.Current.Windows.Cast<Window>().Any(w => w.IsVisible) ? 50 : 250);
    }
    public async Task ToggleAsync()
    {
        if (MobileOutput) { if (Current == null) { if (Queue.Count > 0) await PlayAsync(0); else await RandomAsync(false); } else { MobilePlaying = !MobilePlaying; Changed(nameof(PlayGlyph)); } return; }
        if (Player.IsIdle) { if (Current != null) await PlayAsync(Index, true); else if (Queue.Count > 0) await PlayAsync(0); else await RandomAsync(false); }
        else if (Player.IsPaused) Player.Resume(); else Player.Pause(); Changed(nameof(PlayGlyph)); Media?.Status(Player.IsIdle, Player.IsPaused);
    }
    public void Stop() { StopProbe(); if (MobileOutput) SeekRevision++; MobilePlaying = false; CancelPrepared(); _playCts.Cancel(); _loaded = false; _reconnecting = false; _timer.Stop(); Player.Stop(); Position = 0; _restorePosition = 0; Offline.ProtectedPath = null; Changed(nameof(PlayGlyph)); Media?.Status(true, false); Status = "已停止"; SaveQueue(); }
    private double BoundPosition(double position) => !double.IsFinite(position) ? 0 :
        Duration > 0 ? Math.Clamp(position, 0, Duration) : Math.Max(0, position);

    public void Seek(double position)
    {
        if (Current is not { } track || !double.IsFinite(position)) return;
        SeekRevision++;
        position = BoundPosition(position);
        if (!MobileOutput)
        {
            if (Player.IsIdle) _restorePosition = position;
            else Player.Seek(position + track.StartOffset);
        }
        Position = position;
        UpdateLyricPosition();
        SaveQueue();
    }
    public async Task NextAsync(bool automatic)
    {
        if (automatic && _stopAfterCurrent) { CancelSleep(); Stop(); return; }
        if (Queue.Count == 0) { Stop(); return; }
        int next = _order.Next(Index, Settings.Mode, automatic);
        if (next < 0) { Stop(); Status = "队列播放完毕"; return; }
        await PlayAsync(next);
    }
    public Task PreviousAsync() { int previous = _order.Previous(Settings.Mode); return PlayAsync(previous >= 0 ? previous : Math.Max(0, Index - 1)); }
    public IReadOnlyList<int> UpcomingIndices(int maximum = 3) => _order.Upcoming(Index, Settings.Mode, maximum);
    public void CycleMode() { Settings.Mode = (PlayMode)(((int)Settings.Mode + 1) % 4); Changed(nameof(ModeText)); Changed(nameof(ModeIcon)); SaveSettings(); PrepareNext(); }
    public void ToggleMute() { StopProbe(); Settings.Mute = !Settings.Mute; Player.Set("mute", Settings.Mute ? "yes" : "no"); Changed(nameof(MuteText)); SaveSettings(); }
    private bool _savingFavorite;
    internal event Action? FavoritesChanged;
    internal event Action<string>? FavoriteFeedback;
    public Task ToggleFavoriteAsync() => ToggleTrackFavoriteAsync(Current);
    public async Task ToggleTrackFavoriteAsync(Track? track)
    {
        if (track == null || _savingFavorite) return;
        _savingFavorite = true;
        try
        {
            bool star = track.Starred == null;
            if (!track.IsLocal) await Api.StarAsync(track.Id, star);
            foreach (var t in Queue.Concat(Results).Concat(_localTracks).Append(track).Where(t => t.Id == track.Id).Distinct())
            {
                t.Starred = star ? DateTime.UtcNow.ToString("O") : null;
                t.NotifyMetadata();
            }
            Changed(nameof(FavoriteGlyph));
            SaveQueue();
            if (track.IsLocal) SaveLocalLibrary();
            if (Section is "收藏" or "我喜欢的音乐" && track.IsNetease == IsNeteaseCatalog &&
                (track.IsLocal == IsLocalCatalog || Section == "收藏"))
            {
                if (star && !Results.Any(t => t.Id == track.Id)) Results.Insert(0, track);
                if (!star) foreach (var row in Results.Where(t => t.Id == track.Id).ToList()) Results.Remove(row);
                Changed(nameof(BrowseSummary));
            }
            FavoritesChanged?.Invoke();
            Status = star ? "已收藏 · " + track.SourceLabel : "已取消收藏";
            FavoriteFeedback?.Invoke(Status);
        }
        catch (Exception ex)
        {
            FavoriteFeedback?.Invoke(ex is ApiException ? ex.Message : "收藏失败，请检查网络后重试");
            throw;
        }
        finally { _savingFavorite = false; }
    }
    public async Task RandomAsync(bool favorites)
    {
        Status = "正在获取随机歌曲…"; var tracks = IsLocalCatalog || Navigation == "本地音乐" || !Api.Configured ? _localTracks.Where(t => !favorites || t.Starred != null).ToList() : favorites ? await Api.StarredAsync() : await Api.RandomAsync();
        if (favorites || Navigation == "本地音乐" || !Api.Configured) Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tracks));
        if (tracks.Count == 0) { Status = favorites ? "还没有收藏歌曲" : "音乐库中没有歌曲"; return; }
        ReplaceQueue(tracks); await PlayAsync(0);
    }
    public async Task PlayTrackAsync(Track track)
    {
        int index = Queue.ToList().FindIndex(t => t.Id == track.Id);
        if (index < 0) { Queue.Add(track); index = Queue.Count - 1; }
        await PlayAsync(index);
    }
    public async Task PlayFromListAsync(Track selected, IEnumerable<Track> source)
    {
        var tracks = source.ToList(); int index = tracks.FindIndex(t => ReferenceEquals(t, selected));
        if (index < 0) index = tracks.FindIndex(t => t.Id == selected.Id);
        if (index < 0) throw new ApiException("歌曲已不在当前列表，请刷新后重试。");
        if (!Queue.Select(t => t.Id).SequenceEqual(tracks.Select(t => t.Id))) ReplaceQueue(tracks);
        if (Index == index && (MobileOutput || !Player.IsIdle)) await ResumePlaybackAsync();
        else await PlayAsync(index);
    }
    public void ReplaceQueue(IEnumerable<Track> tracks) { RememberQueue(); Stop(); Queue.ReplaceWith(tracks); RefreshTrack(); SaveQueue(); }
    public void Add(Track track, bool next) => AddRange([track], next);
    public void AddRange(IEnumerable<Track> source, bool next)
    {
        RememberQueue(); var tracks = source.ToList(); int index = next && Index >= 0 ? Index + 1 : Queue.Count, first = index;
        foreach (var track in tracks) Queue.Insert(index++, track);
        if (next) { _order.QueueNext(Enumerable.Range(first, tracks.Count)); PrepareNext(); }
        SaveQueue(); Status = $"已加入{(next ? "下一首" : "队列")} · {tracks.Count} 首";
    }
    public void Move(int from, int to) { if (from < 0 || to < 0 || from >= Queue.Count || to >= Queue.Count) return; RememberQueue(); Queue.Move(from, to); SaveQueue(); RefreshTrack(); }
    public void Remove(int index)
    {
        if (index < 0 || index >= Queue.Count) return; RememberQueue(); bool current = index == Index; var active = Current;
        bool loaded = MobileOutput ? active != null : !Player.IsIdle, playing = MobileOutput ? MobilePlaying : loaded && !Player.IsPaused;
        if (current) Stop(); Queue.RemoveAt(index);
        if (current) Index = Queue.Count == 0 ? -1 : Math.Min(index, Queue.Count - 1);
        if (current) { Cover = null; AudioInfo = ""; Quality = "尚未播放"; ClearLyrics(); SetLyricDocument(0); Duration = Current?.Duration ?? 0; Changed(nameof(Duration)); }
        RefreshTrack(); SaveQueue();
        if (current && Index >= 0 && loaded) { int next = Index; Run(async () => { await PlayAsync(next); if (!playing) PausePlayback(); }); }
    }
    public void ClearQueue() { RememberQueue(); Stop(); Queue.Clear(); Index = -1; Cover = null; Duration = 0; Changed(nameof(Duration)); Quality = "尚未播放"; AudioInfo = ""; ClearLyrics(); SetLyricDocument(0); RefreshTrack(); SaveQueue(); }
    private async Task ReconnectAsync()
    {
        if (Current?.IsLocal == true) { SetPlaybackFailure("无法播放这个文件，请检查文件是否完整，或跳过此曲。"); return; }
        if (_reconnecting || Current == null || _disposed) return; _reconnecting = true; _loaded = false; _timer.Stop(); var ct = _playCts.Token; int generation = _generation; double start = Position; bool paused = Player.IsPaused;
        int[] delays = [1, 2, 5, 10, 30]; int attempt = 0;
        try
        {
            while (!ct.IsCancellationRequested && _recoveryAttempts < 5)
            {
                int delay = delays[Math.Min(attempt++, delays.Length - 1)]; _recoveryAttempts++; Status = $"网络或音频流中断 · {delay} 秒后重连"; await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                try { var recoveredUrl = await Api.StreamUrlAsync(Current, ct); if (generation != _generation) return; _recoveryLoad = true; Player.LoadSegment(recoveredUrl, Current.StartOffset, Current.EndOffset, start); if (paused) Player.Pause(); Status = "正在重新加载音频流…"; return; }
                catch (ApiException error) { if (PermanentFailure(error)) { SetPlaybackFailure(error.Message); return; } Store.Log("WARNING", "网络重连失败"); }
            }
        }
        finally { _reconnecting = false; if (_recoveryAttempts >= 5) SetPlaybackFailure("已重试 5 次，请检查网络后重试，或跳过此曲。"); }
    }
    public static readonly HashSet<string> LocalExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".flac", ".ape", ".aac", ".m4a", ".alac", ".wav", ".ogg", ".opus", ".wma", ".dsf", ".dff", ".aif", ".aiff", ".wv", ".tta", ".tak", ".mpc", ".ac3", ".dts", ".cue" };
    private void SaveLocalLibrary() => Run(LocalLibrary.PersistAsync);
    public async Task OpenLocalFilesAsync(IEnumerable<string> paths, bool appendOnly = false)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) { await LocalLibrary.AddFolderAsync(path); string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar; files.AddRange(LocalLibrary.Snapshot.Where(t => t.LocalPath != null && t.LocalPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)).Select(t => t.CuePath ?? t.LocalPath!)); }
            else if (Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase)) files.AddRange(await PlaylistService.ImportPathsAsync(path));
            else files.Add(path);
        }
        await LocalLibrary.ImportAsync(files); var unique = files.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var added = unique.SelectMany(path => _localTracks.Where(t => t.CuePath != null ? t.CuePath.Equals(path, StringComparison.OrdinalIgnoreCase) : t.LocalPath != null && t.LocalPath.Equals(path, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber)).DistinctBy(t => t.Id).ToList();
        var cueSources = added.Where(t => t.CuePath != null).Select(t => t.LocalPath).ToHashSet(StringComparer.OrdinalIgnoreCase); added.RemoveAll(t => t.CuePath == null && cueSources.Contains(t.LocalPath));
        await BrowseAsync("本地音乐"); if (added.Count == 0) return; int first = Queue.Count; AddRange(added, false); if (!appendOnly) await PlayAsync(first);
    }
    private async Task ScrobbleQuietlyAsync(string id, bool submission) { try { await Api.ScrobbleAsync(id, submission); } catch (ApiException) { Store.Log("WARNING", "播放记录暂时无法同步"); } }
    public void Dispose() { if (_disposed) return; StopProbe(); SaveQueue(); SaveSettings(); _disposed = true; LocalLibrary.Dispose(); Offline.Dispose(); _sleepTimer.Stop(); _playCts.Cancel(); _browseCts.Cancel(); _timer.Stop(); _saveTimer.Stop(); Media?.Dispose(); Player.Dispose(); Api.Dispose(); _playCts.Dispose(); _browseCts.Dispose(); }
}
