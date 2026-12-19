using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using FontFamily = System.Windows.Media.FontFamily;

namespace ChiliMusic;

public partial class TrayMenuWindow : Window
{
    private readonly PlayerViewModel _vm;
    public TrayMenuWindow(App app)
    {
        InitializeComponent();
        _vm = app.Vm;
        DataContext = _vm;
        OpenPlayer.Click += (_, _) => { Hide(); app.ShowMain(); };
        void Add(System.Windows.Controls.Panel group, string glyph, string title, Action action)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new CenteredGlyph { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 15, Width = 20, Margin = new Thickness(0, 0, 9, 0) };
            icon.SetResourceReference(ForegroundProperty, group == SystemActions ? "MutedBrush" : "SleeveIconBrush");
            label.Children.Add(icon);
            label.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = label, Height = 35, FontSize = 12, FontWeight = FontWeights.Normal,
                Padding = new Thickness(0), Margin = new Thickness(1), BorderThickness = new Thickness(0) };
            label.Width = 123;
            System.Windows.Automation.AutomationProperties.SetName(button, title);
            button.Click += (_, _) => { Hide(); action(); };
            group.Children.Add(button);
        }
        Add(Library, "\uE8A7", "迷你播放器", app.ShowMini);
        Add(Library, "\uE721", "搜索音乐", () => app.ShowMain(false, true));
        Add(Library, "\uE8E5", "打开本地音乐", () => { app.ShowMain(); Application.Current.Windows.OfType<MainWindow>().First().OpenLocalFiles(); });
        Add(Library, "\uE8F1", "歌词与歌单", () => app.ShowTools("歌词"));
        Add(Library, "\uE8B1", "随机播放全部", () => _vm.Run(() => _vm.RandomAsync(false)));
        Add(Library, "\uEB51", "随机播放收藏", () => _vm.Run(() => _vm.RandomAsync(true)));
        Add(Tools, "\uE8D2", "桌面歌词", app.ToggleDesktopLyrics);
        Add(Tools, "\uE785", "解锁桌面歌词", app.UnlockDesktopLyrics);
        Add(Tools, "\uE896", "离线下载", () => app.ShowTools("离线"));
        Add(Tools, "\uE916", "定时停止", () => app.ShowTools("定时"));
        Add(Tools, "\uE77B", "网易云账号", app.ShowNetease);
        Add(Tools, "\uE8EA", "手机遥控", app.ShowRemote);
        Add(SystemActions, "\uE713", "设置", app.ShowSettings);
        Add(SystemActions, "\uE7E8", "退出", app.Exit);
        var taskbar = new CheckBox { Content = "任务栏播放器", Margin = new Thickness(17, 7, 0, 7), FontSize = 12 };
        taskbar.Click += (_, _) => { Hide(); app.ToggleTaskbar(); };
        ((StackPanel)SystemActions.Parent).Children.Insert(((StackPanel)SystemActions.Parent).Children.IndexOf(SystemActions), taskbar);
        IsVisibleChanged += (_, _) => { if (IsVisible) taskbar.IsChecked = _vm.Settings.TaskbarEnabled; };
        Deactivated += (_, _) => Hide();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Hide(); e.Handled = true; } };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _vm.PropertyChanged += PlaybackChanged;
            else _vm.PropertyChanged -= PlaybackChanged;
        };
        ((Grid)Progress.Parent).SizeChanged += (_, _) => UpdateProgress();
        MainWindow.NameAccessibleControls(this);
    }
    private void PlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is "Position" or "Duration") UpdateProgress();
    }
    private void UpdateProgress()
    {
        var track = (Grid)Progress.Parent;
        Progress.Width = track.ActualWidth * (_vm.Duration > 0 ? Math.Clamp(_vm.Position / _vm.Duration, 0, 1) : 0);
    }
    internal void Popup()
    {
        var point = System.Windows.Forms.Cursor.Position;
        var work = System.Windows.Forms.Screen.FromPoint(point).WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Move to the pointer's monitor before measuring at its DPI.
        FloatingWindow.Move(handle, work.Left, work.Top);
        MaxHeight = work.Height / VisualTreeHelper.GetDpi(this).DpiScaleY;
        Show(); UpdateLayout();
        FloatingWindow.Place(this, work, point.X + 24, point.Y + 5);
        UpdateProgress();
        Activate();
    }
}
