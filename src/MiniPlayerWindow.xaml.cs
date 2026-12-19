using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
namespace ChiliMusic;
public partial class MiniPlayerWindow : Window
{
    private void ArtistClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_vm.Current is not Track song) return;
        e.Handled = true;
        Host.ShowMain();
        Application.Current.Windows.OfType<MainWindow>().First().FollowSong(song,true);
    }
    private void ImmersiveClick(object sender, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; if (Host.Vm.Current == null) ChooseMusicClick(this, new()); else Host.ShowImmersive(); }
    private App Host => (App)Application.Current;
    private readonly PlayerViewModel _vm;
    public MiniPlayerWindow(PlayerViewModel vm)
    {
        _vm = vm; InitializeComponent(); WindowAppearance.Attach(this); DataContext = vm; MiniTransport.ControlRow.Style = (Style)FindResource("WhenTrackSelected"); AllowDrop = true; DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None; e.Handled = true; }; Drop += (_, e) => { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { var files = (string[])e.Data.GetData(System.Windows.DataFormats.FileDrop); vm.Run(() => vm.OpenLocalFilesAsync(files)); e.Handled = true; } };
        Transparency.Value = vm.Settings.MiniTransparency;
        Frost.Value = vm.Settings.MiniFrost;
        Transparency.ValueChanged += GlassChanged;
        Frost.ValueChanged += GlassChanged;
        ApplyPin();
        Frame.SizeChanged += (_, e) =>
        {
            double radius = FrameEdge.CornerRadius.TopLeft;
            Frame.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
        };
        SizeChanged += (_, e) =>
        {
            if (IsVisible && e.PreviousSize.Height > 0 && !double.IsNaN(Top))
            {
                var screen = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);
                Top = Math.Max(screen.WorkingArea.Top / VisualTreeHelper.GetDpi(this).DpiScaleY, Top + e.PreviousSize.Height - e.NewSize.Height);
            }
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Theme.Updated += ApplyGlass; ApplyGlass(); }
            else { Theme.Updated -= ApplyGlass; AppearancePanel.Visibility = Visibility.Collapsed; }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (AppearancePanel.IsVisible) AppearancePanel.Visibility = Visibility.Collapsed;
            else Hide();
            e.Handled = true;
        };
        Deactivated += (_, _) => { if (!Topmost) Hide(); };
        Closing += (_, e) => { if (!Host.Exiting) { e.Cancel = true; Hide(); } };
    }
    private void ChooseMusicClick(object sender, RoutedEventArgs e)
    {
        Host.ShowMain();
        Application.Current.Windows.OfType<MainWindow>().First().OpenLocalFiles();
    }
    public void Popup()
    {
        if (!IsVisible)
        {
            var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            FloatingWindow.Move(new WindowInteropHelper(this).EnsureHandle(), area.Left, area.Top);
            Show(); UpdateLayout();
            FloatingWindow.Place(this, area, area.Right - 14, area.Bottom - 14);
        }
        Activate();
    }
    private void GlassChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _vm.Settings.MiniTransparency = (int)Transparency.Value;
        _vm.Settings.MiniFrost = (int)Frost.Value;
        if (sender == Frost) ApplyGlass();
        else Glass.Opacity = SystemParameters.HighContrast ? 1 : 1 - Transparency.Value / 100;
        _vm.SaveSettingsSoon();
    }
    private void ApplyGlass()
    {
        Glass.Opacity = SystemParameters.HighContrast ? 1 : 1 - Transparency.Value / 100;
        Mist.Opacity = SystemParameters.HighContrast ? 0 : Frost.Value * (Theme.IsDark ? .005 : .0028);
        MistBlur.Radius = 12 + Frost.Value * .5;
    }
    private void ApplyPin()
    {
        Topmost = _vm.Settings.MiniPinned;
        Pin.Content = Topmost ? "\uE77A" : "\uE718";
        Pin.ToolTip = Topmost ? "取消固定" : "固定在最前面";
        AutomationProperties.SetName(Pin, (string)Pin.ToolTip);
        Pin.SetResourceReference(ForegroundProperty, Topmost ? "AccentBrush" : "TextBrush");
        if (Topmost) Pin.SetResourceReference(BackgroundProperty, "SelectedBrush");
        else Pin.ClearValue(BackgroundProperty);
    }
    private void PinClick(object sender, RoutedEventArgs e)
    {
        _vm.Settings.MiniPinned = !_vm.Settings.MiniPinned;
        ApplyPin();
        _vm.SaveSettings();
    }
    private void AppearanceClick(object sender, RoutedEventArgs e) =>
        AppearancePanel.Visibility = AppearancePanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    private void DragSurface(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && !MiniArtist.IsMouseOver && !Artwork.IsMouseOver && !AppearancePanel.IsMouseOver && !MiniTransport.IsMouseOver)
            DragMove();
    }
    private void Expand(object sender, RoutedEventArgs e) { Hide(); Host.ShowMain(); }
    private void QueueClick(object sender, RoutedEventArgs e) { Hide(); Host.ShowMain(true); }
    private void SearchClick(object sender, RoutedEventArgs e) { Hide(); Host.ShowMain(false, true); }
    private void SettingsClick(object sender, RoutedEventArgs e) { Hide(); Host.ShowSettings(); }
    private void VolumeWheel(object sender, System.Windows.Input.MouseWheelEventArgs e) { Host.Vm.Volume += Math.Sign(e.Delta) * 5; e.Handled = true; }
}
