using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace ChiliMusic;

internal sealed class LyricsToolbar : WrapPanel
{
    private readonly PlayerViewModel _vm;
    private readonly ComboBox _language = new() { Height = 34, Width = 86, DisplayMemberPath = "Language", Margin = new Thickness(0, 3, 8, 4) };
    private bool _refreshing;
    private ToggleButton? _translation;
    private List<int> _choices = [];
    internal LyricsToolbar(PlayerViewModel vm, bool compact = false)
    {
        _vm = vm; DataContext = vm; Children.Add(UiFactory.Button("外观", () => new ProductOptionsWindow(vm, true) { Owner = Window.GetWindow(this) }.ShowDialog()));
        Children.Add(_language); _language.SelectionChanged += (_, _) => { if (!_refreshing && _language.SelectedIndex >= 0 && _language.SelectedIndex < _choices.Count) vm.SetLyricDocument(_choices[_language.SelectedIndex]); };
        Loaded += (_, _) => { vm.PropertyChanged += Changed; Refresh(); }; Unloaded += (_, _) => vm.PropertyChanged -= Changed;
        if (compact) { MakeCompact(vm); return; }
        var translation = new CheckBox { Content = "翻译", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }; _translation = translation; translation.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("ShowLyricTranslation") { Mode = BindingMode.TwoWay }); Children.Add(translation);
        Children.Add(UiFactory.Button("匹配歌词", () => ((App)Application.Current).ShowLyricsMatch()));
        Children.Add(UiFactory.Button("导入 LRC", () => { var picker = new Microsoft.Win32.OpenFileDialog { Title = "打开歌词", Filter = "歌词文件|*.lrc;*.txt" }; if (picker.ShowDialog(Window.GetWindow(this)) == true) vm.Run(() => vm.ImportLyricsAsync(picker.FileName)); }));
        var offset = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
        var less = UiFactory.Button("−", () => vm.LyricOffset += .25); less.Width = 32; less.Padding = new Thickness(0); less.ToolTip = "歌词提前 0.25 秒"; var more = UiFactory.Button("+", () => vm.LyricOffset -= .25); more.Width = 32; more.Padding = new Thickness(0); more.ToolTip = "歌词延后 0.25 秒";
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0), MinWidth = 62, TextAlignment = TextAlignment.Center }; value.SetBinding(TextBlock.TextProperty, new Binding("LyricOffset") { StringFormat = "{0:+0.00;-0.00;0.00} 秒" }); value.ToolTip = "双击重置歌词偏移"; value.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) vm.LyricOffset = 0; }; offset.Children.Add(less); offset.Children.Add(value); offset.Children.Add(more); Children.Add(offset);
        var desktop = UiFactory.Button("桌面歌词", () => ((App)Application.Current).ToggleDesktopLyrics()); Children.Add(desktop);
    }
    private void Import()
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "打开歌词", Filter = "歌词文件|*.lrc;*.txt" }; if (picker.ShowDialog(Window.GetWindow(this)) == true) _vm.Run(() => _vm.ImportLyricsAsync(picker.FileName));
    }
    private void MakeCompact(PlayerViewModel vm)
    {
        _language.Width = 78; _language.Height = 32;
        var translation = new System.Windows.Controls.Primitives.ToggleButton { Content = "翻译", Width = 62, Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 3, 10, 4), FontSize = 12, ToolTip = "显示 / 隐藏译文" }; _translation = translation;
        translation.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding("ShowLyricTranslation") { Mode = BindingMode.TwoWay });
        var border = new FrameworkElementFactory(typeof(Border), "Pill");
        border.SetValue(Border.CornerRadiusProperty, UiCorners.Standard);
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var label = new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(label);
        var template = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)) { VisualTree = border };
        var selected = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        selected.Setters.Add(new Setter(Button.FontWeightProperty, FontWeights.Bold));
        template.Triggers.Add(selected);
        foreach (var (property, brush) in new[] { (IsMouseOverProperty, "ButtonHoverBrush"), (Button.IsPressedProperty, "ButtonPressedBrush") })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(brush), "Pill"));
            template.Triggers.Add(trigger);
        }
        translation.Template = template;
        translation.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextBrush");
        Children.Add(translation);
        Button Icon(string glyph, string tip, Action action) { var button = new Button { Content = glyph, Width = 32, Height = 32, FontSize = 17, Padding = new Thickness(0), Margin = new Thickness(0, 3, 4, 4), ToolTip = tip }; button.SetResourceReference(StyleProperty, "IconButton"); button.Click += (_, _) => action(); Children.Add(button); return button; }
        var menu = new ContextMenu(); void Item(string text, Action action) { var item = new MenuItem { Header = text }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Item("匹配歌词", () => ((App)Application.Current).ShowLyricsMatch()); Item("导入 LRC", Import); Item("桌面歌词", () => ((App)Application.Current).ToggleDesktopLyrics()); menu.Items.Add(new Separator()); var offset = new MenuItem { IsEnabled = false }; menu.Items.Add(offset); Item("提前 0.25 秒", () => vm.LyricOffset += .25); Item("延后 0.25 秒", () => vm.LyricOffset -= .25); Item("重置偏移", () => vm.LyricOffset = 0); menu.Opened += (_, _) => offset.Header = $"歌词偏移：{vm.LyricOffset:+0.00;-0.00;0.00} 秒";
        Button? more = null; more = Icon("\uE712", "更多歌词选项", () => { menu.PlacementTarget = more; menu.IsOpen = true; });
    }
    private void Changed(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(_vm.LyricDocuments) or nameof(_vm.LyricDocumentIndex) or nameof(_vm.HasLyricTranslation)) Refresh(); }
    private void Refresh()
    {
        _refreshing = true;
        _choices = Enumerable.Range(0, _vm.LyricDocuments.Count).Where(i => _vm.LyricDocuments[i].Language != "翻译").ToList();
        _language.ItemsSource = _choices.Select(i => _vm.LyricDocuments[i]).ToList(); _language.SelectedIndex = _choices.IndexOf(_vm.LyricDocumentIndex);
        _language.Visibility = _choices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (_translation != null) _translation.Visibility = _vm.HasLyricTranslation ? Visibility.Visible : Visibility.Collapsed;
        _refreshing = false;
    }
}
