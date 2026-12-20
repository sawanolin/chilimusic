using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using TextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace ChiliMusic;

public partial class MainWindow
{
    private bool _syncSearch;
    private readonly ComboBox _scopeBox = UiFactory.Combo(["当前来源", "本地音乐", "Navidrome", "网易云音乐", "全部来源"]);
    private void InitializeFilterPopup()
    {
        // The popup lives in Window.Tag, outside the button's XAML namescope.
        FilterPopup.PlacementTarget = FilterButton;
        FilterFields.DataContext = Vm;
        _scopeBox.ToolTip = "搜索范围";
        _scopeBox.SetBinding(ComboBox.SelectedItemProperty, new Binding(nameof(Vm.SearchScope)) { Source = Vm, Mode = BindingMode.OneWay });
        _scopeBox.SelectionChanged += (_, _) =>
        {
            if (_scopeBox.SelectedItem is not string value || value == Vm.SearchScope) return;
            Vm.SearchScope = value;
            if (!Vm.IsSearch) return;
            Vm.SearchCategory = "全部";
            Vm.Run(() => Vm.BrowseAsync("搜索", Vm.BrowseQuery));
        };
        FilterFields.Children.Add(UiFactory.Row("搜索范围", _scopeBox));
        void UpdateFilterButton()
        {
            int filters = (string.IsNullOrWhiteSpace(Vm.ArtistFilter) ? 0 : 1) +
                (string.IsNullOrWhiteSpace(Vm.AlbumFilter) ? 0 : 1) + (Vm.FormatFilter == "全部格式" ? 0 : 1) +
                (Vm.IsSearch && Vm.SearchCategory != "全部" ? 1 : 0);
            ResetFilterButton.IsEnabled = filters != 0;
            FilterButton.ToolTip = filters == 0 ? "筛选与搜索范围" : $"筛选与搜索范围 · {filters} 项";
            FilterButton.SetResourceReference(ForegroundProperty,
                filters > 0 || FilterPopup.IsOpen ? "AccentBrush" : "TextBrush");
        }
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Vm.ArtistFilter) or nameof(Vm.AlbumFilter) or nameof(Vm.FormatFilter)
                or nameof(Vm.SearchCategory) or nameof(Vm.IsSearch)) UpdateFilterButton();
        };
        UpdateFilterButton();
        FilterPopup.CustomPopupPlacementCallback = (popup, button, _) =>
        {
            double gap = 6 * VisualTreeHelper.GetDpi(FilterButton).DpiScaleY;
            var topLeft = FilterButton.PointToScreen(new Point());
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(
                (int)(topLeft.X + button.Width / 2), (int)(topLeft.Y + button.Height / 2))).WorkingArea;
            double x = Math.Clamp(topLeft.X + button.Width - popup.Width, screen.Left,
                Math.Max(screen.Left, screen.Right - popup.Width)) - topLeft.X;
            var below = new CustomPopupPlacement(new Point(x, button.Height + gap), PopupPrimaryAxis.Horizontal);
            var above = new CustomPopupPlacement(new Point(x, -popup.Height - gap), PopupPrimaryAxis.Horizontal);
            bool flip = topLeft.Y + button.Height + gap + popup.Height > screen.Bottom &&
                topLeft.Y - popup.Height - gap >= screen.Top;
            return flip ? [above, below] : [below, above];
        };

        // WPF hosts a Popup in a separate HWND. Moving the owner or rearranging
        // its toolbar doesn't automatically reposition an already open one.
        Point? lastAnchor = null;
        void FollowButton(object? sender, EventArgs args)
        {
            if (!FilterPopup.IsOpen || !FilterButton.IsVisible) return;
            var anchor = FilterButton.PointToScreen(new Point(FilterButton.ActualWidth, FilterButton.ActualHeight));
            if (anchor == lastAnchor) return;
            lastAnchor = anchor;
            // Both values describe the full button. Invalidate placement without
            // accumulating offsets or shifting the popup by a pixel at high DPI.
            FilterPopup.PlacementRectangle = FilterPopup.PlacementRectangle.IsEmpty
                ? new Rect(FilterButton.RenderSize) : Rect.Empty;
        }
        FilterPopup.Opened += (_, _) =>
        {
            UpdateFilterButton();
            lastAnchor = null;
            LocationChanged += FollowButton;
            FilterButton.LayoutUpdated += FollowButton;
            FollowButton(null, EventArgs.Empty);
            if (FilterButton.IsKeyboardFocused)
                (CategoryBox.IsVisible ? CategoryBox : FormatBox).Focus();
        };
        FilterPopup.Closed += (_, _) =>
        {
            UpdateFilterButton();
            LocationChanged -= FollowButton;
            FilterButton.LayoutUpdated -= FollowButton;
        };
        void Dismiss(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // The highlighted ComboBoxItem may hold the keyboard focus. Let the
            // first Escape close its dropdown, the next one closes the filter.
            if (!FilterPopup.IsOpen || e.Key != Key.Escape ||
                CategoryBox.IsDropDownOpen || FormatBox.IsDropDownOpen || SortBox.IsDropDownOpen || _scopeBox.IsDropDownOpen) return;
            FilterPopup.IsOpen = false;
            FilterButton.Focus();
            e.Handled = true;
        }
        FilterFields.PreviewKeyDown += Dismiss;
        PreviewKeyDown += Dismiss;
        PreviewMouseDown += (_, e) =>
        {
            if (!FilterPopup.IsOpen) return;
            if (e.OriginalSource is Visual source && (source == FilterButton || FilterButton.IsAncestorOf(source) ||
                PresentationSource.FromVisual(source) != PresentationSource.FromVisual(this))) return;
            FilterPopup.IsOpen = false;
        };
        Deactivated += (_, _) => FilterPopup.IsOpen = false;
        FilterButton.IsVisibleChanged += (_, _) => { if (!FilterButton.IsVisible) FilterPopup.IsOpen = false; };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) FilterPopup.IsOpen = false; };
    }

    private int[]? _filteredQueueIndices;
    private int QueueSourceIndex(int visibleIndex) => _filteredQueueIndices == null ? visibleIndex :
        visibleIndex >= 0 && visibleIndex < _filteredQueueIndices.Length ? _filteredQueueIndices[visibleIndex] : -1;

    private void InitializeQueueSearch()
    {
        var queueDock = (DockPanel)((Grid)QueueList.Parent).Parent;
        // The immersive window shares the queue, but has no search box of its own.
        // A private view prevents a library filter from silently hiding rows there.
        var view = new ListCollectionView(Vm.Queue);
        QueueList.ItemsSource = view;
        var search = _queueSearch = new TextBox
        {
            Tag = "搜索队列中的歌曲", Height = 32, Padding = new Thickness(10, 0, 32, 0),
            BorderThickness = new Thickness(0), FontSize = 12, ToolTip = "搜索歌曲或歌手"
        };
        search.SetResourceReference(BackgroundProperty, "PrismInput");
        var clear = new Button
        {
            Style = (Style)FindResource("IconButton"), Content = "\uE711", FontSize = 11, Width = 24, Height = 24,
            Margin = new Thickness(0,0,4,0), HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "清空队列搜索"
        };
        clear.Click += (_, _) => { search.Clear(); search.Focus(); };
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && search.Text.Length > 0) { search.Clear(); e.Handled = true; }
            if (e.Key == Key.Enter && QueueList.Items.Count > 0)
            {
                QueueList.SelectedIndex = 0;
                QueueList.Focus();
                PlayQueueSelection();
                e.Handled = true;
            }
        };
        var field = new Grid { Margin = new Thickness(0,0,0,10) };
        field.Children.Add(search);
        field.Children.Add(clear);
        DockPanel.SetDock(field, Dock.Top);
        queueDock.Children.Insert(1, field);

        void MarkCurrent()
        {
            QueueList.Tag = _filteredQueueIndices == null ? Vm.Index : Array.IndexOf(_filteredQueueIndices, Vm.Index);
        }
        void UpdateIndices()
        {
            _filteredQueueIndices = view.Filter == null ? null :
                Enumerable.Range(0, Vm.Queue.Count).Where(i => view.PassesFilter(Vm.Queue[i])).ToArray();
            QueueEmptyText.Text = Vm.Queue.Count > 0 && view.Filter != null ? "队列中没有匹配的歌曲" : "播放歌曲后显示队列";
            MarkCurrent();
        }
        void ApplyFilter()
        {
            string query = search.Text.Trim();
            clear.Visibility = Shown(search.Text.Length > 0);
            view.Filter = query.Length == 0 ? null : row =>
                row is Track t && SearchText.Matches($"{t.Title} {t.Artist}", query);
            UpdateIndices();
        }
        search.TextChanged += (_, _) => ApplyFilter();
        Vm.Queue.CollectionChanged += (_, _) => UpdateIndices();
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Vm.Current)) return;
            MarkCurrent();
            if (!QueueList.IsKeyboardFocusWithin && !QueueList.IsMouseOver) ScrollQueueToCurrent();
        };
        ApplyFilter();
    }
    private int SelectedQueueIndex => QueueSourceIndex(QueueList.SelectedIndex);
    private int[] SelectedQueueIndices() => QueueList.SelectedItems.Count == 1 ? [SelectedQueueIndex] : Enumerable.Range(0, QueueList.Items.Count)
        .Where(i => QueueList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem row ? row.IsSelected : QueueList.SelectedItems.Contains(QueueList.Items[i]))
        .Select(QueueSourceIndex).Where(i => i >= 0).ToArray();
    private Track[] SelectedTracks() => CollectionViewSource.GetDefaultView(Vm.Results).Cast<Track>().Where(TracksList.SelectedItems.Contains).ToArray();
    private void BackClick(object sender, RoutedEventArgs e) { _searchTimer.Stop(); Vm.Run(Vm.GoBackAsync); }
    private void ForwardClick(object sender, RoutedEventArgs e) { _searchTimer.Stop(); Vm.Run(Vm.GoForwardAsync); }
    internal void RemoveSelectedQueueRows()
    {
        int visible = QueueList.SelectedIndex; var indices = SelectedQueueIndices(); if (indices.Length == 0) return;
        Vm.RemoveRange(indices);
        if (QueueList.Items.Count > 0) QueueList.SelectedIndex = Math.Clamp(visible, 0, QueueList.Items.Count - 1);
    }
    private void QueueFollowClick(object sender, RoutedEventArgs e)
    {
        if (Vm.Index < 0 || Vm.Index >= Vm.Queue.Count) return;
        _queueSearch?.Clear();
        QueueList.SelectedIndex = Vm.Index;
        ScrollQueueToCurrent();
        QueueList.Focus();
    }
    private void ScrollQueueToCurrent()
    {
        if (QueueList.Tag is not int index || index < 0 || index >= QueueList.Items.Count) return;
        if (QueueList.Items.IndexOf(Vm.Current) == index) QueueList.ScrollIntoView(Vm.Current);
        else BrowseScroll(QueueList)?.ScrollToVerticalOffset(index);
    }
    private void PlayQueueSelection()
    {
        int index = SelectedQueueIndex; if (index < 0) return;
        Vm.Run(() => index == Vm.Index ? Vm.ResumePlaybackAsync() : Vm.PlayAsync(index));
    }
    private void InitializeInteractions(ContextMenu songs, ContextMenu queue, ContextMenu albums)
    {
        AddItem(albums, "播放", () => { if (LibraryList.SelectedItem is LibraryItem item) Vm.Run(() => Vm.PlayLibraryAsync(item)); });
        AddItem(albums, "添加到队列", () => { if (LibraryList.SelectedItem is LibraryItem item) Vm.Run(() => Vm.PlayLibraryAsync(item, true)); });
        songs.Opened += (_, _) =>
        {
            var selected = SelectedTracks();
            foreach (var item in songs.Items.OfType<MenuItem>()) item.IsEnabled = item.Header?.ToString() == "添加音乐文件夹…" || selected.Length > 0;
            foreach (var action in songs.Items.OfType<MenuItem>())
            {
                if (action.Header as string == "添加音乐文件夹…") action.Visibility = Shown(Vm.IsLocalCatalog);
                if (action.Header as string is "编辑本地标签…" or "在文件夹中显示" or "重新定位文件…")
                    action.Visibility = Shown(selected.Length > 0 && selected.All(t => t.IsLocal));
            }
            ((MenuItem)songs.Items[4]).Visibility = Shown(selected.Any(t => !t.IsLocal));
        };
        queue.Opened += (_, _) =>
        {
            int index = SelectedQueueIndex;
            ((MenuItem)queue.Items[0]).IsEnabled = index >= 0;
            ((MenuItem)queue.Items[1]).IsEnabled = index > 0;
            ((MenuItem)queue.Items[2]).IsEnabled = index >= 0 && index < Vm.Queue.Count - 1;
            ((MenuItem)queue.Items[3]).IsEnabled = Vm.Queue.Count > 0;
        };
        albums.Opened += (_, _) =>
        {
            var selected = LibraryList.SelectedItem as LibraryItem;
            foreach (var item in albums.Items.OfType<MenuItem>()) item.IsEnabled = selected != null;
            ((MenuItem)albums.Items[1]).Visibility = Shown(selected?.Kind is "album" or "playlist");
            ((MenuItem)albums.Items[1]).Header = selected?.Kind == "playlist" ? "下载歌单" : "下载专辑";
            foreach (var item in albums.Items.OfType<MenuItem>().Skip(2)) item.IsEnabled = selected?.Kind == "artist" && selected.Id.StartsWith("ncm:") || selected?.Kind is "album" or "playlist" or "local-album" or "local-artist" or "local-playlist" or "local-folder" or "local-year" or "local-genre";
        };
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Vm.BrowseQuery))
            {
                _searchTimer.Stop(); _syncSearch = true; SearchBox.Text = Vm.Section == "搜索" ? Vm.BrowseQuery : ""; _syncSearch = false;
            }
        };
        void RefreshActions()
        {
            PlayListButton.IsEnabled = TracksList.Items.Count > 0;
            bool same = Vm.BrowseQueueMatches;
            bool pause = same && Vm.IsProgressMoving;
            PlayListButton.Tag = pause ? "\uE769" : "\uE768";
            PlayListButton.Content = pause ? "暂停" : same ? "继续播放" : "播放全部";
            System.Windows.Automation.AutomationProperties.SetName(PlayListButton, (string)PlayListButton.Content);
            PlayListButton.ToolTip = same ? "控制当前列表，保留歌曲和播放位置" : "从当前列表开始播放";
            QueueFollowButton.IsEnabled = Vm.Current != null;
        }
        CollectionViewSource.GetDefaultView(Vm.Results).CollectionChanged += (_, _) => RefreshActions();
        Vm.Queue.CollectionChanged += (_, _) => RefreshActions(); Vm.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(Vm.Current) or nameof(Vm.IsProgressMoving) or nameof(Vm.HasMore)) RefreshActions(); }; RefreshActions();
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) { BackClick(this, new()); e.Handled = true; }
            else if (e.ChangedButton == MouseButton.XButton2) { ForwardClick(this, new()); e.Handled = true; }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                if (!e.IsRepeat) SetStageActive(!StageActive);
                e.Handled = true; return;
            }
            if (StageActive)
            {
                if (e.Key==Key.Escape || (e.SystemKey==Key.Left && Keyboard.Modifiers==ModifierKeys.Alt))
                { SetStageActive(false); e.Handled=true; return; }
                if (e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) SetStageActive(false);
                else return;
            }
            if (_drawerOpen && e.Key == Key.Escape && _queueSearch is not { IsKeyboardFocusWithin: true, Text.Length: > 0 })
            { SetQueueOpen(false); e.Handled = true; return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers != ModifierKeys.Alt || key is not (Key.Left or Key.Right)) return;
            if (key == Key.Left) BackClick(this, new()); else ForwardClick(this, new()); e.Handled = true;
        };
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { _searchTimer.Stop(); string query = SearchBox.Text.Trim(); Vm.Run(() => query.Length == 0 ? Vm.ClearSearchAsync() : Vm.BrowseAsync("搜索", query)); e.Handled = true; }
            else if (e.Key == Key.Escape) { SearchBox.Clear(); e.Handled = true; }
        };
        KeyDown += (_, e) =>
        {
            if (e.Handled) return;
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { FocusSearch(); SearchBox.SelectAll(); e.Handled = true; return; }
            if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) { OpenLocalFiles(); e.Handled = true; return; }
            if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { BackClick(this, new()); e.Handled = true; return; }
            if (Keyboard.FocusedElement is TextBoxBase or PasswordBox or ComboBox or Slider or Button) return;
            if (e.Key == Key.Enter)
            {
                if (TracksList.IsKeyboardFocusWithin && TracksList.SelectedItem is Track track) Vm.Run(() => Vm.PlayBrowseTrackAsync(track));
                else if (QueueList.IsKeyboardFocusWithin) PlayQueueSelection();
                else if (LibraryList.IsKeyboardFocusWithin && LibraryList.SelectedItem is LibraryItem item) Vm.Run(() => Vm.BrowseAsync(item.Title, item: item));
                else return; e.Handled = true;
            }
            else if (e.Key == Key.Space) { Vm.Run(Vm.ToggleAsync); e.Handled = true; }
            else if (QueueList.IsKeyboardFocusWithin && e.Key == Key.Delete) { RemoveSelectedQueueRows(); e.Handled = true; }
            else if (QueueList.IsKeyboardFocusWithin && e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control) { Vm.Run(Vm.UndoQueueAsync); e.Handled = true; }
            else if (QueueList.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.Alt && e.Key is Key.Up or Key.Down) { int from = SelectedQueueIndex; int to = from + (e.Key == Key.Up ? -1 : 1); Vm.Move(from, to); _queueSearch?.Clear(); if (to >= 0 && to < QueueList.Items.Count) QueueList.SelectedIndex = to; e.Handled = true; }
        };
    }
}
