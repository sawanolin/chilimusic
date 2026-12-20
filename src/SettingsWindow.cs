using System.Text.Json;
using System.Windows;
namespace ChiliMusic;
public partial class SettingsWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly SettingsOptionsPanel _options;
    public SettingsWindow(PlayerViewModel vm)
    {
        InitializeComponent(); WindowAppearance.Attach(this); _vm = vm;
        _options = new(vm);
        foreach (var page in new[] { "快捷键" }) if (_options.Page(page) is System.Windows.Controls.Border card && card.Child is System.Windows.Controls.StackPanel panel) panel.Children.Add(UiFactory.Button("更多快捷键与文件打开设置…", () => new ProductOptionsWindow(vm) { Owner = this }.ShowDialog())); var audioPage = new System.Windows.Controls.StackPanel();
        audioPage.Children.Add(UiFactory.Card("听音空间", UiFactory.Text("切换电脑前、沙发和耳机，调整低频校正与耳机 A/B 曲线。",12),
            UiFactory.Button("打开调音", () => new ListeningWindow(vm) { Owner=this }.ShowDialog(),true)));
        audioPage.Children.Add(_options.Page("音频输出")); AudioOptions.Content = audioPage; TaskbarOptions.Content = _options.Page("任务栏"); HotkeyOptions.Content = _options.Page("快捷键"); FolderOptions.Content = _options.Page("本地音乐目录"); CacheOptions.Content = _options.Page("离线缓存"); AppearanceOptions.Content = _options.AccentOption;
        GlassSlider.Value = vm.Settings.GlassTransparency;
        GradientSlider.Value = vm.Settings.GradientStrength;
        ThemeBox.ItemsSource = ThemeCatalog.Choices; ThemeBox.SelectedValuePath = "Id"; ThemeBox.SelectedValue = ThemeCatalog.Normalize(vm.Settings.Theme);
        void ShowThemeOptions()
        {
            bool follow = ThemeBox.SelectedValue as string == ThemeCatalog.FollowCover;
            AppearanceOptions.Visibility = follow ? Visibility.Collapsed : Visibility.Visible;
            FollowHint.Visibility = follow ? Visibility.Visible : Visibility.Collapsed;
        }
        ShowThemeOptions();
        // Coalesce slider input before regenerating full-resolution backgrounds.
        var preview = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        bool previewed = false;
        preview.Tick += (_, _) =>
        {
            preview.Stop();
            previewed = true;
            Theme.SetGradientStrength((int)GradientSlider.Value);
        };
        GradientSlider.ValueChanged += (_, _) => { if (!preview.IsEnabled) preview.Start(); };
        ThemeBox.SelectionChanged += (_, _) =>
        {
            if (ThemeBox.SelectedValue is not string mode) return;
            preview.Stop();
            previewed = true;
            ShowThemeOptions();
            Theme.Apply(mode, (int)GradientSlider.Value);
        };
        Closed += (_, _) =>
        {
            preview.Stop();
            if (previewed && (ThemeBox.SelectedValue as string != ThemeCatalog.Normalize(vm.Settings.Theme)
                || Theme.GradientStrength != vm.Settings.GradientStrength))
                Theme.Apply(vm.Settings.Theme, vm.Settings.GradientStrength);
        };
        var remotePage = new System.Windows.Controls.StackPanel(); remotePage.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextBrush"); remotePage.Children.Add(UiFactory.Card("手机遥控", UiFactory.Text("手机与电脑连接同一局域网，扫码后输入配对码。默认由电脑播放，也可切换到手机。", 11), UiFactory.Button("打开手机遥控", () => ((App)Application.Current).ShowRemote(), true)));
        SettingsTabs.Items.Add(new System.Windows.Controls.TabItem { Header = "手机遥控", Content = new System.Windows.Controls.ScrollViewer { Content = remotePage, Padding = new Thickness(20), VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto } });
        SettingsTabs.Items.Add(new System.Windows.Controls.TabItem { Header = "网易云", Content = new System.Windows.Controls.ScrollViewer { Content = new System.Windows.Controls.StackPanel { Children = { UiFactory.Card("网易云音乐", UiFactory.Text("扫码登录网易云账号，在主界面切换音乐来源后浏览歌曲和歌单。", 11), UiFactory.Button("打开网易云账号", () => ((App)Application.Current).ShowNetease(), true)) } }, Padding = new Thickness(20), VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto } });
        ServerBox.Text = vm.Settings.Server; UsernameBox.Text = vm.Settings.Username; RememberCheck.IsChecked = vm.Settings.Remember; UntrustedCheck.IsChecked = vm.Settings.AllowUntrustedCertificate;
        StartupCheck.IsChecked = vm.Settings.StartWithWindows; TrayCheck.IsChecked = vm.Settings.StartInTray; CloseCheck.IsChecked = vm.Settings.CloseToTray; NotifyCheck.IsChecked = vm.Settings.NotifyTrack; ExclusiveCheck.IsChecked = vm.Settings.Exclusive;
        void SyncOutput() => ExclusiveCheck.IsChecked = vm.Settings.Exclusive;
        vm.SettingsChanged += SyncOutput;
        Closed += (_,_)=>vm.SettingsChanged -= SyncOutput;
    }
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    internal void SelectPage(int index) => SettingsTabs.SelectedIndex = index;
    private async void TestClick(object sender, RoutedEventArgs e) => await TestOrSave(false);
    private async void SaveClick(object sender, RoutedEventArgs e) => await TestOrSave(true);
    private async Task TestOrSave(bool save)
    {
        TestButton.IsEnabled = SaveButton.IsEnabled = false; SaveStatus.Text = "";
        try
        {
            var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
            copy.Server = string.IsNullOrWhiteSpace(ServerBox.Text) && save ? "" : NavidromeApiClient.ValidateServer(ServerBox.Text); copy.Username = UsernameBox.Text.Trim(); copy.AllowUntrustedCertificate = UntrustedCheck.IsChecked == true;
            string password = string.IsNullOrEmpty(PasswordInput.Password) ? _vm.Password : PasswordInput.Password;
            if (copy.Server.Length > 0 && (copy.Username.Length == 0 || password.Length == 0)) throw new ApiException("请填写用户名和密码。");
            if (!save) { ConnectionStatus.Text = "正在连接…"; using var api = new NavidromeApiClient(copy, password); await api.PingAsync(); ConnectionStatus.Text = "连接成功"; }
            if (save)
            {
                copy.Remember = RememberCheck.IsChecked == true; copy.ProtectedPassword = copy.Remember ? CredentialService.Protect(password) : null;
                copy.StartWithWindows = StartupCheck.IsChecked == true; copy.StartInTray = TrayCheck.IsChecked == true; copy.CloseToTray = CloseCheck.IsChecked == true; copy.NotifyTrack = NotifyCheck.IsChecked == true; copy.Exclusive = ExclusiveCheck.IsChecked == true; copy.Theme = ThemeBox.SelectedValue as string ?? "System";
                copy.GlassTransparency = (int)GlassSlider.Value;
                copy.GradientStrength = (int)GradientSlider.Value;
                _options.Apply(copy);
                if (copy.StartWithWindows != _vm.Settings.StartWithWindows) Store.SetStartup(copy.StartWithWindows);
                _vm.UpdateSettings(copy, password); Close(); ((App)Application.Current).ShowMini();
            }
        }
        catch (Exception e) { var message = e is ApiException ? e.Message : "无法保存或连接，请重试。"; ConnectionStatus.Text = message; if (save) SaveStatus.Text = message; Store.Log("ERROR", $"设置操作失败 {e.GetType().Name}"); }
        finally { TestButton.IsEnabled = SaveButton.IsEnabled = true; }
    }
}
