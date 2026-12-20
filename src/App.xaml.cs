using System.IO.Pipes;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Windows.Media;
namespace ChiliMusic;
public partial class App : Application
{
    private Mutex? _mutex; private bool _ownsMutex; private readonly CancellationTokenSource _exitCts = new();
    private System.Windows.Forms.NotifyIcon? _tray; private System.Drawing.Icon? _icon; private readonly System.Windows.Threading.DispatcherTimer _trayClick = new();
    internal void SetTaskbarSlot(IntPtr position, IntPtr size) => _taskbar?.SetSlot(position, size);
    private TaskbarService? _taskbar; private TrayMenuWindow? _trayMenu;
    private FunctionKeyService? _functionKeys;
    private MiniPlayerWindow? _mini; private MainWindow? _main; private SettingsWindow? _settingsWindow;
    private MusicToolsWindow? _tools; private DesktopLyricsWindow? _desktopLyrics;
    internal RemoteControlService Remote { get; private set; } = null!;
    private RemoteControlWindow? _remoteWindow;
    private NeteaseAccountWindow? _neteaseWindow;
    private ImmersiveWindow? _immersiveWindow;
    private LyricsMatchWindow? _lyricsMatch;
    public PlayerViewModel Vm { get; private set; } = null!;
    public bool Exiting { get; private set; }
    private bool _remoteQa;
    private bool _controlsPreview;
    private string InstanceName => "ChiliMusic-" + WindowsIdentity.GetCurrent().User!.Value + (_controlsPreview ? "-controls-preview" : _remoteQa ? "-remote-qa" : "");
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--qa-netease-account")) { await NeteaseVerification.AccountAsync(); Shutdown(); return; }
        if (e.Args.Contains("--qa-netease-network")) { await NeteaseVerification.NetworkAsync(); Shutdown(); return; }
        if (e.Args.Contains("--allow-remote") || e.Args.Contains("--allow-remote-public")) { bool allowed = RemoteFirewall.Allow(e.Args.Contains("--allow-remote-public")); if (!allowed) MessageBox.Show("未能添加连接规则，请在 Windows 防火墙中允许 chilimusic 通过专用网络。", "chilimusic"); Shutdown(allowed ? 0 : 1); return; }
        if (e.Args.Contains("--self-test")) { try { await SelfTest.RunAsync(e.Args); Shutdown(0); } catch (Exception error) { Store.Write("selftest-failure.json", new { Error = error.GetType().Name, Message = error is ApiException ? error.Message : "验收失败" }); Shutdown(1); } return; }
        if (e.Args.Contains("--qa-slot-peer"))
        {
            FeatureVerification.RequireIsolatedProfile();
            SlotVerification.SetCurrentProcessExplicitAppUserModelID("ChiliMusic.AdjacentTest");
            var peer = new Window { Title = "右侧图标测试", Width = 240, Height = 90, ShowActivated = false, WindowState = WindowState.Minimized };
            peer.Show();
            await Task.Delay(9000);
            Shutdown();
            return;
        }
        _controlsPreview = e.Args.Contains("--qa-preview") || e.Args.Contains("--qa-preview-check");
        if (_controlsPreview) FeatureVerification.RequireIsolatedProfile();
        if (e.Args.Contains("--qa-slot")) SlotVerification.SetCurrentProcessExplicitAppUserModelID("ChiliMusic.BloomQA");
        bool testTaskbar = e.Args.Contains("--qa-taskbar-controls");
        if (testTaskbar || e.Args.Contains("--qa-remote-check") || e.Args.Contains("--qa-controls") || e.Args.Contains("--qa-player") || e.Args.Contains("--qa-slot") || e.Args.Contains("--qa-glass") || e.Args.Contains("--qa-appearance") || e.Args.Contains("--qa-product") || e.Args.Contains("--qa-browse") || e.Args.Contains("--qa-remote") || e.Args.Contains("--qa-quality") || e.Args.Contains("--qa-immersive") || e.Args.Contains("--qa-usability") || e.Args.Contains("--qa-netease-ui") || e.Args.Contains("--qa-netease-full")) { FeatureVerification.RequireIsolatedProfile(); _remoteQa = true; }
        _mutex = new Mutex(true, @"Local\" + InstanceName, out _ownsMutex);
        if (!_ownsMutex) { try { using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out); await pipe.ConnectAsync(2000); using var writer = new StreamWriter(pipe, System.Text.Encoding.UTF8, leaveOpen: true); await writer.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(e.Args.Where(IsFileArgument).ToArray())); await writer.FlushAsync(); } catch (IOException) { } catch (TimeoutException) { } Shutdown(); return; }
        DispatcherUnhandledException += (_, args) => { Store.Log("ERROR", $"UI 异常 {args.Exception.GetType().Name}"); if (Vm != null) Vm.Status = "操作发生异常，请重试。"; args.Handled = true; };
        try
        {
            var settings = Store.Read("config.json", new AppSettings()); if (settings.CatalogSource == "navidrome" && string.IsNullOrWhiteSpace(settings.Server)) settings.CatalogSource = "local"; if (e.Args.Contains("--qa-usability") || e.Args.Contains("--qa-browse")) settings.DetailedTracks = false; string password = "";
            if (_controlsPreview)
            {
                settings.CatalogSource = "local";
                settings.LastSection = "专辑";
                settings.TaskbarEnabled = settings.HotkeysEnabled = settings.RemapHardwareShortcuts = false;
                settings.NotifyTrack = settings.NeteaseLyrics = settings.CloseToTray = settings.StartInTray = false;
                settings.Mute = true;
            }
            try { password = CredentialService.Unprotect(settings.ProtectedPassword); } catch { Store.Log("WARNING", "无法解密已有账户，请重新登录。"); }
            if (settings.StartWithWindows && !e.Args.Any(arg => arg.StartsWith("--qa", StringComparison.Ordinal))) Store.SetStartup(true);
            NativeFonts.Initialize(); Theme.Apply(settings.Theme, settings.GradientStrength); Vm = new(settings, password); _mini = new(Vm); new WindowInteropHelper(_mini).EnsureHandle();
            Remote = new(Vm);
            if (!_remoteQa && !_controlsPreview && !e.Args.Any(arg => arg.StartsWith("--qa", StringComparison.Ordinal)) &&
                (Remote.ResumeOnLaunch || e.Args.Contains("--resume-remote")))
            {
                try { Remote.Start(); }
                catch (System.Net.Sockets.SocketException) { Vm.Status = "手机遥控端口被占用，请重新开启"; }
            }
            // Interactive UI previews have their own data and instance, with no
            // tray icon, taskbar integration, global key hook or system media keys.
            if (_controlsPreview || testTaskbar || e.Args.Contains("--qa-controls"))
            {
                if (_controlsPreview)
                {
                    _ = ListenAsync();
                    await ControlsVerification.OpenPreviewAsync(this, e.Args.Contains("--qa-preview-check"));
                }
                else if (testTaskbar) await TaskbarControlsVerification.RunAsync(this);
                else await ControlsVerification.RunAsync(this);
                return;
            }
            try { Vm.Media = new(new WindowInteropHelper(_mini).Handle); Vm.Media.ButtonPressed += button => Dispatcher.BeginInvoke(() => OnMedia(button)); } catch (Exception ex) { Vm.Status = "系统媒体控制初始化失败"; Store.Log("ERROR", $"SMTC 初始化失败 {ex.GetType().Name}"); }
            CreateTray(); _taskbar = new(Vm, this); Vm.SettingsChanged += OnSettingsChanged; Store.Write("taskbar-diagnostics.json", _taskbar.Diagnostics()); _functionKeys = new(Vm); SystemEvents.UserPreferenceChanged += OnPreferences; _ = ListenAsync();
            if (e.Args.Contains("--qa-slot")) { settings.TaskbarBloom = true; _taskbar.Refresh(); }
            if (e.Args.Contains("--qa-slot")) Vm.Run(() => SlotVerification.RunAsync(this, _taskbar)); else if (e.Args.Contains("--qa-glass")) Vm.Run(() => GlassVerification.RunAsync(this, _taskbar));
            else if (e.Args.Contains("--qa-player")) Vm.Run(() => PlayerVerification.RunAsync(this, _taskbar));
            else if (e.Args.Contains("--qa-appearance")) Vm.Run(() => AppearanceVerification.RunAsync(this));
            else if (e.Args.Contains("--qa-product")) Vm.Run(() => ProductVerification.RunAsync(this));
            else if (e.Args.Contains("--qa-netease-full")) Vm.Run(() => NeteaseVerification.FullAsync(this));
            else if (e.Args.Contains("--qa-netease-ui")) Vm.Run(() => NeteaseVerification.UiAsync(this));
            else if (e.Args.Contains("--qa-browse")) Vm.Run(() => BrowsePositionVerification.RunStandaloneAsync(this));
            else if (e.Args.Contains("--qa-quality")) Vm.Run(() => UiVerification.RunQualityAsync(this));
            else if (e.Args.Contains("--qa-immersive")) Vm.Run(() => ImmersiveVerification.RunAsync(this));
            else if (e.Args.Contains("--qa-usability")) Vm.Run(() => UsabilityVerification.RunAsync(this, _taskbar));
            else if (_remoteQa) Vm.Run(() => RemoteVerification.RunAsync(this, _taskbar));
            else if (e.Args.Contains("--qa-features")) Vm.Run(() => FeatureUiVerification.RunAsync(this, _taskbar, e.Args.Contains("--qa-quick")));
            else if (e.Args.Contains("--qa-layout")) Vm.Run(() => UiVerification.RunLayoutAsync(this, _taskbar, e.Args.Skip(1).ToArray()));
            else if (e.Args.Contains("--qa-local")) Vm.Run(() => UiVerification.RunLocalAsync(this, e.Args.Skip(1).ToArray()));
            else if (e.Args.Any(IsFileArgument)) { ShowMain(); Vm.Run(() => OpenExternalAsync(e.Args.Where(IsFileArgument).ToArray())); }
            else if (Vm.Api.Configured) { if (e.Args.Contains("--qa-ui")) Vm.Run(() => UiVerification.RunAsync(this, _taskbar)); else { Vm.Run(Vm.ConnectAsync); if (!settings.StartInTray) ShowMain(); } } else ShowMain();
        }
        catch (Exception ex)
        {
            Store.Log("ERROR", $"启动失败 {ex.GetType().Name}");
            if (e.Args.Any(arg => arg.StartsWith("--qa", StringComparison.Ordinal))) { Store.Write("startup-failure.json", new { ex.Message, ex.StackTrace }); Exit(); return; }
            string reason = ex switch
            {
                DllNotFoundException => "缺少播放引擎。请确认 mpv-2.dll 与 chilimusic.exe 在同一目录。",
                BadImageFormatException => "播放引擎版本不匹配，请使用完整的 x64 版本。",
                InvalidOperationException => ex.Message,
                _ => "启动时发生错误，请重新打开播放器。"
            };
            MessageBox.Show("播放器无法启动。\n" + reason, "chilimusic"); Exit();
        }
    }
    private void OnPreferences(object sender, UserPreferenceChangedEventArgs e) { if (!Exiting && Vm != null) Dispatcher.BeginInvoke(() => { Theme.Apply(Vm.Settings.Theme); _taskbar?.Refresh(); }); }
    private void CreateTray()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Resources/player.ico")).Stream; _icon = new System.Drawing.Icon(stream);
        _tray = new() { Icon = _icon, Text = "chilimusic", Visible = true };
        _trayClick.Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime); _trayClick.Tick += (_, _) => { _trayClick.Stop(); if (_mini!.IsVisible) _mini.Hide(); else ShowMini(); };
        _tray.MouseClick += (_, args) => { if (args.Button == System.Windows.Forms.MouseButtons.Left) _trayClick.Start(); else if (args.Button == System.Windows.Forms.MouseButtons.Right) ShowTrayMenu(); };
        _tray.MouseDoubleClick += (_, args) => { if (args.Button == System.Windows.Forms.MouseButtons.Left) { _trayClick.Stop(); ShowMain(); } };
    }
    private void OnMedia(SystemMediaTransportControlsButton button)
    {
        switch (button) { case SystemMediaTransportControlsButton.Play: Vm.Run(Vm.ResumePlaybackAsync); break; case SystemMediaTransportControlsButton.Pause: Vm.PausePlayback(); break; case SystemMediaTransportControlsButton.Next: Vm.Run(() => Vm.NextAsync(false)); break; case SystemMediaTransportControlsButton.Previous: Vm.Run(Vm.PreviousAsync); break; case SystemMediaTransportControlsButton.Stop: Vm.Stop(); break; }
    }
    private Task ResumeAsync() { Vm.Player.Resume(); Vm.Changed(nameof(Vm.PlayGlyph)); return Task.CompletedTask; }
    private async Task ListenAsync()
    {
        while (!_exitCts.IsCancellationRequested) try
            {
                using var pipe = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_exitCts.Token);
                using var reader = new StreamReader(pipe, System.Text.Encoding.UTF8); using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_exitCts.Token); timeout.CancelAfter(TimeSpan.FromSeconds(5));
                string? line = await reader.ReadLineAsync(timeout.Token); string[] paths = [];
                try { if (line != null && line.Length < 65536) paths = System.Text.Json.JsonSerializer.Deserialize<string[]>(line) ?? []; } catch (System.Text.Json.JsonException) { }
                var selected = paths.Where(IsFileArgument).Take(1000).ToArray();
                _ = Dispatcher.BeginInvoke(() => { if (_controlsPreview) ShowMain(); else if (selected.Length == 0) ShowMini(); else { ShowMain(); Vm.Run(() => OpenExternalAsync(selected)); } });
            }
            catch (OperationCanceledException) { if (_exitCts.IsCancellationRequested) break; }
            catch (IOException) { if (!_exitCts.IsCancellationRequested) await Task.Delay(250); }
    }
    private static bool IsFileArgument(string arg) => !arg.StartsWith("--", StringComparison.Ordinal) && (File.Exists(arg) || Directory.Exists(arg));
    private Task OpenExternalAsync(string[] paths) => Vm.OpenLocalFilesAsync(paths, Vm.Settings.FileOpenAction == "append");
    public void ShowMini() { if (_mini != null) _mini.Popup(); }
    public void ShowTrayMenu()
    {
        _trayClick.Stop();
        (_trayMenu ??= new TrayMenuWindow(this)).Popup();
    }
    internal void UnlockDesktopLyrics() => _desktopLyrics?.Unlock();
    internal void CaptureTrayMenu(string path)
    {
        ShowTrayMenu();
        UiVerification.Capture(_trayMenu!, path);
        _trayMenu!.Hide();
    }
    internal void CaptureTaskbar(string path) => _taskbar?.Capture(path);
    public void ShowNetease()
    {
        if (_neteaseWindow == null) { _neteaseWindow = new(Vm); _neteaseWindow.Closed += (_, _) => _neteaseWindow = null; }
        _neteaseWindow.Show(); _neteaseWindow.Activate();
    }
    public void ShowImmersive()
    {
        if (_immersiveWindow == null) { _immersiveWindow = new(Vm); _immersiveWindow.Closed += (_, _) => _immersiveWindow = null; }
        _mini?.Hide(); _main?.Hide(); _immersiveWindow.Show(); _immersiveWindow.Activate();
    }
    public void ShowLyricsMatch()
    {
        if (_lyricsMatch == null) { _lyricsMatch = new(Vm); _lyricsMatch.Closed += (_, _) => _lyricsMatch = null; }
        _lyricsMatch.Show(); _lyricsMatch.Activate();
    }
    internal void OpenFromTaskbar()
    {
        if (_immersiveWindow != null) _immersiveWindow.Close();
        else ShowMain();
    }
    public void ShowMain(bool queue = false, bool search = false)
    {
        _mini?.Hide(); bool created = _main == null; _main ??= new(Vm); _main.Show(); if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal; _main.Activate(); if (created) Vm.Run(() => Vm.BrowseAsync(Vm.HasDiscovery ? "发现音乐" : Vm.Settings.LastSection is "所有歌曲" or "最近添加" or "专辑" or "歌手" or "歌单" or "本地音乐" or "离线音乐" or "本机历史" ? Vm.Settings.LastSection : Vm.IsLocalCatalog ? "本地音乐" : "最近添加", remember: false)); if (queue || search) _main.SetStageActive(false); if (queue) _main.FocusQueue(); if (search) _main.FocusSearch();
    }
    internal void ApplySeatView(int view)
    {
        if (view==0 || Exiting || _main==null) return;
        _immersiveWindow?.Hide();
        ShowMain();
        _main.SetStageActive(view>=2);
        if (view==2) _main.ClosePool();
        if (view==3) _ = _main.OpenPoolAsync();
    }
    internal void ShowStage()
    {
        ShowMain();
        _main!.SetStageActive(true);
    }
    public void ShowSettings() { _mini?.Hide(); if (_settingsWindow != null) { _settingsWindow.Activate(); return; } _settingsWindow = new(Vm); _settingsWindow.Closed += (_, _) => _settingsWindow = null; _settingsWindow.Show(); }
    internal void RemotePlayback(bool enabled)
    {
        if (Exiting) return;
        if (enabled)
        {
            _remoteWindow?.Close();
            _immersiveWindow?.Hide();
            if (_main is not { IsVisible:true } || _main.WindowState==WindowState.Minimized) ShowMain();
        }
        // A phone leaving must not dismiss a view opened at the computer.
        if (enabled || _main?.StageFromPhone == true)
            _main?.SetStageActive(enabled, fromPhone: enabled);
    }
    public void ShowRemote() { if (_remoteWindow == null) { _remoteWindow = new(Remote); _remoteWindow.Closed += (_, _) => _remoteWindow = null; } _remoteWindow.Show(); _remoteWindow.Activate(); }
    private void OnSettingsChanged() { _taskbar?.Refresh(); _main?.ApplyGlass(); _main?.ConfigurePreview(); _immersiveWindow?.ConfigureSlot(); }
    public void ShowTools(string tab, IEnumerable<Track>? selection = null)
    {
        if (selection != null && _tools != null) _tools.Close();
        if (_tools == null) { _tools = new(Vm, tab, selection); _tools.Closed += (_, _) => _tools = null; }
        _tools.SelectTab(tab); _tools.Show(); _tools.Activate();
    }
    public void ToggleDesktopLyrics()
    {
        if (_desktopLyrics != null) { _desktopLyrics.Close(); return; }
        _desktopLyrics = new(Vm); _desktopLyrics.Closed += (_, _) => _desktopLyrics = null; _desktopLyrics.Show();
    }
    public void NotifyTrack(Track track) { if (Vm.Settings.NotifyTrack) _tray?.ShowBalloonTip(3000, track.Title, track.Artist, System.Windows.Forms.ToolTipIcon.None); }
    public new void Exit()
    {
        Cleanup(); Shutdown();
    }
    private void Cleanup()
    {
        if (Exiting) return; Exiting = true; _exitCts.Cancel(); _trayClick.Stop(); SystemEvents.UserPreferenceChanged -= OnPreferences;
        if (Vm != null) Vm.SettingsChanged -= OnSettingsChanged;
        Remote?.Dispose(); _functionKeys?.Dispose(); _taskbar?.Dispose(); _tray?.Dispose(); _icon?.Dispose(); NativeFonts.Dispose(); try { Vm?.Dispose(); } catch (Exception e) { Store.Log("ERROR", $"退出保存失败 {e.GetType().Name}"); }
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (!Exiting && Vm != null) try { Vm.SaveQueue(); Vm.SaveSettings(); } catch (Exception error) { Store.Log("ERROR", $"退出保存失败 {error.GetType().Name}"); }
        base.OnSessionEnding(e);
    }
    protected override void OnExit(ExitEventArgs e) { Cleanup(); if (_ownsMutex) _mutex?.ReleaseMutex(); _mutex?.Dispose(); _exitCts.Dispose(); base.OnExit(e); }
}
