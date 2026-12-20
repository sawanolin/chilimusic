using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ListViewItem = System.Windows.Controls.ListViewItem;
using Panel = System.Windows.Controls.Panel;
using Cursors = System.Windows.Input.Cursors;

namespace ChiliMusic;

public partial class MainWindow
{
    private ListView? _details;
    private readonly Dictionary<GridViewColumn, double> _flexibleColumns = new();
    private bool _fittingColumns;
    private TextBlock? _albumDescription;
    private Image? _albumArt;
    private ListBox? _sidebarPlaylists;
    private TextBox? _queueSearch;
    private int _playlistRefresh;
    private System.Windows.Point _songDragStart;
    private readonly DispatcherTimer _layoutSave = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private GridSplitter? _queueSplitter;
    private bool _drawerOpen;
    private bool NarrowWindow => (ActualWidth > 0 ? ActualWidth : Width) <
        Math.Max(1000, 740 + Math.Clamp(Vm.Settings.QueueWidth, 200, 420));
    private bool AlbumPage => Vm.BrowseItem?.Kind is "album" or "local-album";
    private bool CloudPage => Vm.IsNeteaseCatalog || Vm.BrowseItem?.Id.StartsWith("ncm:") == true || Vm.IsSearch && Vm.SearchScope == "网易云音乐";
    private bool DetailedList => AlbumPage ? Vm.Settings.DetailedAlbumTracks : CloudPage ? Vm.Settings.CloudDetailedTracks : Vm.Settings.DetailedTracks;
    private static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void InitializeProduct()
    {
        Width = Math.Clamp(Vm.Settings.MainWidth, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width)); Height = Math.Clamp(Vm.Settings.MainHeight, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        MainPlayerBar.ControlRow.Margin = new Thickness(0); MainPlayerBar.SeekSlider.Height = 12;
        if (MainPlayerBar.RootPanel.Children[2] is DockPanel clock) { clock.Margin = new Thickness(0); foreach (var text in clock.Children.OfType<TextBlock>()) text.FontSize = 11; }
        Breadcrumbs.SizeChanged += (_, _) => UpdateBreadcrumbs();
        InitializeFilterPopup();
        LocalViewBox.ItemsSource = new[] { "歌曲", "专辑", "歌手", "流派", "年份", "文件夹" };
        LocalViewBox.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(Vm.LocalView)) { Mode = BindingMode.TwoWay });
        _albumArt = HeroCover; _albumDescription = HeroMeta;
        void DetailChanged()
        {
            bool detail = Vm.BrowseItem != null;
            bool compact = ActualWidth is > 0 and < 1000 || ActualHeight is > 0 and < 675 ||
                BrowseSurface.ActualWidth is > 0 and < 600;
            double artSize = compact ? 88 : 176;
            SidebarColumn.Width = new GridLength(ActualWidth < 1000 ? 168 : 200);
            PlayListButton.Width = compact ? 94 : 108;
            ShuffleListButton.Width = compact ? 94 : 106;
            DownloadListButton.Width = compact ? 62 : 74;
            HeroCoverBorder.Width = HeroCoverBorder.Height = artSize; HeroTextGrid.MinHeight = detail ? artSize : 0; HeroDescription.Text = Vm.BrowseItem?.Kind == "local-playlist" ? Vm.Playlists.Local.FirstOrDefault(p => p.Id == Vm.BrowseItem.Id)?.Description ?? "" : ""; HeroDescription.Visibility = HeroDescription.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            HeroArtColumn.Width = detail ? new GridLength(artSize + 20) : new GridLength(0); HeroCoverBorder.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
            HeroArtist.Text = Vm.BrowseItem?.Kind switch
            {
                "artist" when CloudArtist => "网易云音乐 · 歌手",
                "artist" or "local-artist" => "歌手",
                "local-folder" => Path.GetDirectoryName(Vm.Section) is string parent
                    ? $"上一级 · {new DirectoryInfo(parent).Name}" : "文件夹",
                "local-genre" => "流派",
                "local-year" => "年份",
                "local-playlist" => "本地歌单",
                _ => detail ? Vm.AlbumLeadArtist : Vm.CatalogName
            };
            HeroArtist.Visibility = detail ? Visibility.Visible : Visibility.Collapsed;
            HeroArtist.ToolTip = Vm.BrowseItem?.Kind == "local-folder" ? Path.GetDirectoryName(Vm.Section) ?? "文件夹" : HeroArtist.Text;
            bool cardPage = !detail && !Vm.IsSearch && LibraryList.Items.Count > 0 && TracksList.Items.Count == 0;
            string group = Vm.Section == "本地音乐" ? Vm.LocalView : Vm.Section;
            bool home = Vm.HasDiscovery && Vm.BrowseItem == null && Vm.Section == "发现音乐";
            UpdateWall(home);
            PageHeading.Text = Vm.BrowseItem?.DisplayTitle ?? (Vm.IsSearch ? $"“{Vm.BrowseQuery}” 的搜索结果" :
                Vm.IsNeteaseCatalog && Vm.Section == "收藏" ? "我喜欢的音乐" :
                Vm.IsNavidromeAlbums ? NavidromeAlbumHeading() :
                cardPage ? $"{group} · {LibraryList.Items.Count}" : Vm.Section);
            HeroMeta.Visibility = Shown(detail);
            HeroMeta.Text = Vm.BrowseItem?.Kind == "local-folder"
                ? $"{LibraryList.Items.Count} 个子文件夹 · {TracksList.Items.Count} 首歌曲"
                : detail ? Vm.AlbumDetail : "";
            BrowseActions.Visibility = Shown(TracksList.Items.Count > 0 && (!CloudArtist || !_artistAlbums));
            LibraryMoreButton.Visibility = Shown(BrowseActions.Visibility != Visibility.Visible);
            DownloadListButton.Visibility = Shown(TracksList.Items.Cast<Track>().Any(t => !t.IsLocal));
            ListHeading.Text = detail && AlbumPage ? "曲目" : $"歌曲 · {TracksList.Items.Count}";
            ListHeading.Visibility = Shown(!Vm.IsSearch && !CloudArtist && !cardPage && TracksList.Items.Count > 0);
            bool albumGrid = !detail && (Vm.Section == "专辑" || Vm.Section == "本地音乐" && Vm.LocalView == "专辑");
            double headingGap = compact ? 10 : 16;
            Grid.SetColumnSpan(AlbumHero, albumGrid ? 1 : 2);
            AlbumHero.Margin = new Thickness(0, 0, 0, headingGap);
            Grid.SetRow(BrowseTools, albumGrid ? 0 : 2);
            Grid.SetColumn(BrowseTools, albumGrid ? 1 : 0);
            Grid.SetColumnSpan(BrowseTools, albumGrid ? 1 : 2);
            BrowseTools.Margin = albumGrid ? new Thickness(12, 0, 0, headingGap) : new Thickness(0, 0, 0, 8);
            UpdateSongView();
            bool artist = Vm.BrowseItem?.Kind is "artist" or "local-artist";
            HeroCover.Clip = artist ? new EllipseGeometry(new Point(artSize / 2, artSize / 2), artSize / 2, artSize / 2) : null;
            HeroCoverBorder.SetResourceReference(Border.BackgroundProperty,
                Vm.BrowseItem?.Kind is "playlist" or "local-playlist" ? "ButtonBrush" : "SelectedBrush");
            HeroCoverBorder.CornerRadius = new CornerRadius(artist ? artSize / 2 : 0);
            UpdateBreadcrumbs();
            UpdateNavigation();
            bool serverAlbum = Vm.BrowseItem?.IsNavidromeAlbum == true;
            PageHeading.FontSize = serverAlbum ? (compact ? 22 : 26) : detail ? (compact ? 28 : 36) : 30;
            PageHeading.TextWrapping = serverAlbum ? TextWrapping.Wrap : TextWrapping.NoWrap;
            PageHeading.LineHeight = serverAlbum ? PageHeading.FontSize + 6 : double.NaN;
            PageHeading.LineStackingStrategy = serverAlbum ? LineStackingStrategy.BlockLineHeight : LineStackingStrategy.MaxHeight;
            PageHeading.MaxHeight = serverAlbum ? 2 * PageHeading.LineHeight : double.PositiveInfinity;
            RefreshDetailCover();
            LocalViewBox.Visibility = Shown(!detail && (Vm.Section == "本地音乐" ||
                Vm.IsLocalCatalog && Vm.Section is "最近添加" or "所有歌曲" or "专辑" or "歌手" or "流派" or "年份" or "文件夹"));
        }
        string NavidromeAlbumHeading()
        {
            if (Vm.BrowseFailed) return "专辑 · 未加载完整";
            if (Vm.HasMore || Vm.IsBrowsing && Vm.Library.Count == 0) return "专辑 · 统计中…";
            int shown = LibraryList.Items.Count, total = Vm.Library.Count;
            return shown == total ? $"专辑 · {total}" : $"专辑 · {shown} / {total}";
        }
        Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Vm.Section) or nameof(Vm.BrowseSummary) or nameof(Vm.CatalogSource) or nameof(Vm.AlbumDetail)) DetailChanged();
            else if (Vm.IsNavidromeAlbums && e.PropertyName is nameof(Vm.IsBrowsing) or nameof(Vm.BrowseFailed))
                PageHeading.Text = NavidromeAlbumHeading();
        };
        DetailChanged();
        BrowseSurface.SizeChanged += (_, e) => { if (e.WidthChanged) DetailChanged(); };
        SizeChanged += (_, _) => { DetailChanged(); ApplyQueueLayout(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshDetailCover(); else CancelDetailCover(); };
        Closed += (_, _) => CancelDetailCover();
        _details = new ListView { ItemsSource = Vm.Results, Background = Brushes.Transparent, SelectionMode = SelectionMode.Extended, Visibility = Visibility.Collapsed };
        _details.SetResourceReference(ForegroundProperty, "TextBrush"); _details.SetResourceReference(BorderBrushProperty, "BorderBrush");
        var view = new GridView { AllowsColumnReorder = true }; _details.View = view; _details.BorderThickness = new Thickness(0); _details.FontSize = 13; RowNumbering.SetEnabled(_details, true);
        var headerRoot = new FrameworkElementFactory(typeof(Grid)); headerRoot.SetResourceReference(Panel.BackgroundProperty, "TableHeaderBrush");
        var headerText = new FrameworkElementFactory(typeof(ContentPresenter)); headerText.SetValue(FrameworkElement.MarginProperty, new Thickness(7, 0, 5, 0)); headerText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); headerText.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty)); headerRoot.AppendChild(headerText);
        var grip = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Thumb), "PART_HeaderGripper"); grip.SetValue(FrameworkElement.WidthProperty, 5d); grip.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right); grip.SetValue(CursorProperty, Cursors.SizeWE); var gripSurface = new FrameworkElementFactory(typeof(Border)); gripSurface.SetValue(BackgroundProperty, Brushes.Transparent); grip.SetValue(TemplateProperty, new ControlTemplate(typeof(System.Windows.Controls.Primitives.Thumb)) { VisualTree = gripSurface }); headerRoot.AppendChild(grip);
        var headerStyle = new Style(typeof(GridViewColumnHeader)); headerStyle.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(GridViewColumnHeader)) { VisualTree = headerRoot })); headerStyle.Setters.Add(new Setter(HeightProperty, 34d)); headerStyle.Setters.Add(new Setter(FontSizeProperty, 12d)); headerStyle.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("MutedBrush"))); view.ColumnHeaderContainerStyle = headerStyle;
        var numberText = new FrameworkElementFactory(typeof(TextBlock), "RowNumber"); numberText.SetValue(FrameworkElement.NameProperty, "RowNumber"); numberText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        numberText.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(RowNumbering.IndexProperty), RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1), Converter = new RowNumberConverter() });
        view.Columns.Add(new() { Header = new GridViewColumnHeader { Content = "#" }, Width = 30, CellTemplate = new DataTemplate { VisualTree = numberText } });
        _details.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        var definitions = new[] { ("歌曲", "Title", 156d), ("歌手", "Artist", 90d), ("专辑", "Album", 110d), ("时长", "DurationText", 55d), ("格式", "Format", 0d), ("码率", "BitRate", 0d), ("年份", "Year", 0d), ("碟片", "DiscNumber", 0d), ("来源", "SourceLabel", 0d) };
        foreach (var definition in definitions.OrderBy(d => Vm.Settings.TrackColumns.FirstOrDefault(c => c.Name == d.Item1)?.Order ?? Array.FindIndex(definitions, x => x.Item1 == d.Item1)))
        {
            var preference = Vm.Settings.TrackColumns.FirstOrDefault(c => c.Name == definition.Item1);
            var column = new GridViewColumn { Header = definition.Item1, DisplayMemberBinding = new Binding(definition.Item2), Width = preference is { Visible: false } ? 0 : preference == null && definition.Item3 == 0 ? 0 : Math.Clamp(preference?.Width ?? definition.Item3, 35, 600) }; view.Columns.Add(column);
            if (definition.Item2 is "Artist" or "Album")
            {
                var link = new FrameworkElementFactory(typeof(TextBlock));
                link.SetValue(StyleProperty, FindResource("MusicLink"));
                link.SetValue(TagProperty, definition.Item2.ToLowerInvariant());
                link.SetBinding(TextBlock.TextProperty, new Binding(definition.Item2));
                link.SetBinding(ToolTipProperty, new Binding(definition.Item2));
                link.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(MusicLinkClick));
                column.DisplayMemberBinding = null;
                column.CellTemplate = new DataTemplate { VisualTree = link };
            }
            var header = new GridViewColumnHeader { Content = definition.Item1, Tag = definition.Item2 }; header.SetResourceReference(BackgroundProperty, "SurfaceBrush"); header.SetResourceReference(ForegroundProperty, "MutedBrush"); header.SetResourceReference(BorderBrushProperty, "BorderBrush");
            header.Click += (_, _) => { var collection = CollectionViewSource.GetDefaultView(Vm.Results); var direction = collection.SortDescriptions.FirstOrDefault().Direction == ListSortDirection.Ascending && collection.SortDescriptions.FirstOrDefault().PropertyName == definition.Item2 ? ListSortDirection.Descending : ListSortDirection.Ascending; collection.SortDescriptions.Clear(); collection.SortDescriptions.Add(new(definition.Item2, direction)); }; column.Header = header;
            if (definition.Item2 is "Title" or "Artist" or "Album" && column.Width == definition.Item3)
                _flexibleColumns[column] = definition.Item3;
            DependencyPropertyDescriptor.FromProperty(GridViewColumn.WidthProperty, typeof(GridViewColumn)).AddValueChanged(column, (_, _) =>
            {
                if (_fittingColumns) return;
                // Once the user resizes a column, keep that width across window changes.
                _flexibleColumns.Remove(column);
                FitTrackColumns();
                ScheduleLayoutSave();
            });
        }
        _details.SizeChanged += (_, e) => { if (e.WidthChanged) FitTrackColumns(); };
        _details.IsVisibleChanged += (_, _) => FitTrackColumns();
        var columns = new ContextMenu();
        foreach (var column in view.Columns)
        {
            var item = new MenuItem { Header = ((GridViewColumnHeader)column.Header).Content, IsCheckable = true, IsChecked = column.Width > 0 };
            double lastWidth = column.Width > 0 ? column.Width : 120;
            item.Click += (_, _) =>
            {
                if (!item.IsChecked) lastWidth = PreferredWidth(column);
                column.Width = item.IsChecked ? lastWidth : 0;
                FitTrackColumns();
                ScheduleLayoutSave();
            };
            columns.Items.Add(item);
        }
        _details.ContextMenu = TracksList.ContextMenu;
        foreach (var column in view.Columns) ((GridViewColumnHeader)column.Header).ContextMenu = columns;
        _details.SelectionChanged += (_, _) => { TracksList.SelectedItems.Clear(); foreach (var track in _details.SelectedItems) TracksList.SelectedItems.Add(track); };
        _details.MouseDoubleClick += (_, e) => { if (_details.SelectedItem is Track t && Row(e.OriginalSource as DependencyObject) != null) Vm.Run(() => Vm.PlayBrowseTrackAsync(t)); };
        _details.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && _details.SelectedItem is Track track) { Vm.Run(() => Vm.PlayBrowseTrackAsync(track)); e.Handled = true; } };
        ((Grid)TracksList.Parent).Children.Add(_details);
        _details.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(BrowseScrolled));
        _details.Loaded += (_, _) => ReferenceLayout.GridViewCorner(_details);
        var songsMenu = TracksList.ContextMenu; AddItem(songsMenu, "编辑本地标签…", () => { var tracks = SelectedTracks().Where(t => t.IsLocal && t.CuePath == null).ToArray(); if (tracks.Length > 0) new TagEditorWindow(Vm, tracks) { Owner = this }.ShowDialog(); });
        AddItem(songsMenu, "在文件夹中显示", () => { if (TracksList.SelectedItem is Track { LocalPath: string file }) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + file + "\"") { UseShellExecute = true }); });
        AddItem(songsMenu, "重新定位文件…", RelocateSelected);
        songsMenu.Opened += (_, _) => { foreach (var item in songsMenu.Items.OfType<MenuItem>()) { string text = item.Header?.ToString() ?? ""; if (text == "编辑本地标签…") item.IsEnabled = SelectedTracks().Length > 0 && SelectedTracks().All(t => t.IsLocal && t.CuePath == null); if (text is "在文件夹中显示" or "重新定位文件…") item.IsEnabled = SelectedTracks().Length == 1 && SelectedTracks()[0].IsLocal; } };
        QueueList.SelectionMode = SelectionMode.Extended;
        InitializeQueueSearch();
        var priority = UiFactory.Text("", 10); priority.TextTrimming = TextTrimming.CharacterEllipsis; priority.MaxHeight = 34; priority.SetBinding(TextBlock.TextProperty, new Binding(nameof(Vm.PrioritySummary))); DockPanel.SetDock(priority, Dock.Bottom); QueueBorder.ToolTip = priority;

        AddItem(QueueList.ContextMenu, "批量移除选中", () => Vm.RemoveRange(SelectedQueueIndices()));
        var resize = _queueSplitter = new GridSplitter { Width = 5, Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent }; Panel.SetZIndex(resize, 3); Grid.SetColumn(resize, 2); ((Grid)QueueBorder.Parent).Children.Add(resize); resize.DragCompleted += (_, _) => { Vm.Settings.QueueWidth = QueueColumn.ActualWidth; ScheduleLayoutSave(); };
        _sidebarPlaylists = new ListBox { MaxHeight = 170, MinHeight = 30, Background = Brushes.Transparent, ToolTip = "拖入歌曲加入本地歌单", AllowDrop = true };
        _sidebarPlaylists.ItemContainerStyle = (Style)Application.Current.Resources["PlaylistRow"];
        _sidebarPlaylists.ItemTemplate = (DataTemplate)Resources["SidebarPlaylistTemplate"];
        _sidebarPlaylists.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (Row(e.OriginalSource as DependencyObject)?.DataContext is LibraryItem playlist && Vm.BrowseItem?.Id != playlist.Id)
                Vm.Run(() => Vm.BrowseAsync(playlist.Title, item: playlist));
        };
        _sidebarPlaylists.Drop += (_, e) => { var target = ItemsControl.ContainerFromElement(_sidebarPlaylists, e.OriginalSource as DependencyObject) as ListBoxItem; if (e.Data.GetData("PlaylistTracks") is Track[] tracks && target?.DataContext is LibraryItem playlist) { e.Handled = true; Vm.Run(async () => { await Vm.AddToPlaylistAsync(playlist.Id, playlist.Kind == "playlist", tracks); RefreshSidebarPlaylists(); }); } };
        var playlistHeading = new DockPanel { Margin = new Thickness(21, 14, 14, 4) }; var addPlaylist = UiFactory.Button("\uE710", () => Host.ShowTools("歌单")); addPlaylist.SetResourceReference(StyleProperty, "IconButton"); addPlaylist.FontSize = 13; addPlaylist.Width = 26; addPlaylist.Height = 26; addPlaylist.Padding = new Thickness(0); addPlaylist.Margin = new Thickness(0); addPlaylist.BorderThickness = new Thickness(0); addPlaylist.ToolTip = "管理和新建歌单"; DockPanel.SetDock(addPlaylist, Dock.Right); playlistHeading.Children.Add(addPlaylist); var playlistLabel = UiFactory.Text("我的歌单", 12); playlistLabel.SetResourceReference(ForegroundProperty, "MutedBrush"); playlistLabel.VerticalAlignment = VerticalAlignment.Center; playlistHeading.Children.Add(playlistLabel); NavigationStack.Children.Add(playlistHeading); NavigationStack.Children.Add(_sidebarPlaylists); Vm.PlaylistsChanged += RefreshSidebarPlaylists;
        TracksList.PreviewMouseLeftButtonDown += (_, e) => _songDragStart = e.GetPosition(TracksList);
        TracksList.PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed && Math.Abs(e.GetPosition(TracksList).Y - _songDragStart.Y) > 10 && SelectedTracks().Length > 0) System.Windows.DragDrop.DoDragDrop(TracksList, new DataObject("PlaylistTracks", SelectedTracks()), DragDropEffects.Copy); };
        _details.PreviewMouseRightButtonDown += SelectRightClick;
        _details.PreviewMouseLeftButtonDown += (_, e) => _songDragStart = e.GetPosition(_details);
        _details.PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed && Math.Abs(e.GetPosition(_details).Y - _songDragStart.Y) > 10 && SelectedTracks().Length > 0) System.Windows.DragDrop.DoDragDrop(_details, new DataObject("PlaylistTracks", SelectedTracks()), DragDropEffects.Copy); };
        var failure = new StackPanel { Orientation = Orientation.Horizontal };
        failure.Children.Add(UiFactory.Button("重试播放", () => Vm.Run(Vm.RetryPlaybackAsync)));
        failure.Children.Add(UiFactory.Button("跳过此曲", () => Vm.Run(() => Vm.NextAsync(false))));
        BrowseExtras.Children.Add(failure);
        Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Vm.PlaybackFailure)) failure.Visibility = Vm.PlaybackFailure.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }; failure.Visibility = Visibility.Collapsed;
        _layoutSave.Tick += (_, _) => { _layoutSave.Stop(); SaveProductLayout(); };
        SizeChanged += (_, _) => ScheduleLayoutSave(); Closing += (_, _) => { SaveProductLayout(); _layoutSave.Stop(); Vm.PlaylistsChanged -= RefreshSidebarPlaylists; };
        Vm.Queue.CollectionChanged += (_, _) => ApplyQueueLayout();
        ApplyListMode(); ApplyQueueLayout(); RefreshSidebarPlaylists();
        Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Vm.CatalogSource)) RefreshSidebarPlaylists(); };
        Loaded += (_, _) => NameAccessibleControls(this);
    }
    private void UpdateSongView()
    {
        if (_details == null) return;
        bool songs = TracksList.Items.Count > 0;
        TracksList.Visibility = Shown(songs && !DetailedList);
        _details.Visibility = Shown(songs && DetailedList);
        TracksList.ItemTemplate = (DataTemplate)FindResource(AlbumPage ? "AlbumSong" : "CloudSong");
    }

    private double PreferredWidth(GridViewColumn column) => _flexibleColumns.TryGetValue(column, out var width)
        ? width : double.IsFinite(column.Width) ? column.Width : column.ActualWidth;

    private void FitTrackColumns()
    {
        if (_fittingColumns || _details is not { IsVisible: true, ActualWidth: > 0, View: GridView view } || _flexibleColumns.Count == 0) return;
        // Leave space for the vertical scrollbar and header gutters. Narrow layouts
        // retain the original minima, with horizontal scrolling for extra columns.
        double spare = Math.Max(0, _details.ActualWidth - 20 - view.Columns.Sum(PreferredWidth));
        double total = _flexibleColumns.Values.Sum();
        _fittingColumns = true;
        try
        {
            foreach (var (column, minimum) in _flexibleColumns)
                column.Width = minimum + Math.Floor(spare * minimum / total);
        }
        finally { _fittingColumns = false; }
    }
    private void ApplyListMode()
    {
        if (_details == null) return;
        UpdateSongView();
        var style = new Style(typeof(ListBoxItem), (Style)Application.Current.FindResource(typeof(ListBoxItem))); style.Setters.Add(new Setter(PaddingProperty, new Thickness(5, Vm.Settings.CompactTracks ? 3 : 7, 5, Vm.Settings.CompactTracks ? 3 : 7))); TracksList.ItemContainerStyle = style;
        var row = new FrameworkElementFactory(typeof(Border), "Row"); row.SetValue(Border.CornerRadiusProperty, new CornerRadius(0)); row.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty)); row.SetValue(Border.BackgroundProperty, Brushes.Transparent); row.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1)); row.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        var cells = new FrameworkElementFactory(typeof(GridViewRowPresenter)); cells.SetBinding(GridViewRowPresenter.ContentProperty, new Binding("Content") { RelativeSource = RelativeSource.TemplatedParent }); cells.SetBinding(GridViewRowPresenter.ColumnsProperty, new Binding("View.Columns") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListView), 1) }); row.AppendChild(cells);
        var template = new ControlTemplate(typeof(ListViewItem)) { VisualTree = row }; var hover = new Trigger { Property = IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("HoverBrush"), "Row")); template.Triggers.Add(hover); var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true }; selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SelectedBrush"), "Row")); template.Triggers.Add(selected);
        var currentBinding = new MultiBinding { Converter = new CurrentTrackConverter() }; currentBinding.Bindings.Add(new Binding()); currentBinding.Bindings.Add(new Binding("DataContext.Current") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListView), 1) }); var current = new DataTrigger { Binding = currentBinding, Value = true }; current.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("AccentBrush"))); template.Triggers.Add(current);
        var detailedStyle = new Style(typeof(ListViewItem)); detailedStyle.Setters.Add(new Setter(TemplateProperty, template)); detailedStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(0, Vm.Settings.CompactTracks ? 7 : 12, 0, Vm.Settings.CompactTracks ? 7 : 12))); detailedStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)); detailedStyle.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("TextBrush"))); _details.ItemContainerStyle = detailedStyle;
    }
    private void ApplyQueueLayout()
    {
        bool drawer = NarrowWindow;
        if (!drawer) _drawerOpen = false;
        bool visible = drawer ? _drawerOpen : Vm.Settings.QueueVisible && (Vm.Queue.Count > 0 || Vm.Settings.QueuePinned);
        double width = Math.Clamp(Vm.Settings.QueueWidth, 200, 420);
        QueueColumn.Width = new GridLength(visible && !drawer ? width : 0);
        Grid.SetColumn(QueueBorder, drawer ? 1 : 2);
        // A docked queue shares the one continuous window backdrop.
        // The overlay needs its own opaque backing to separate overlapping text.
        if (drawer) QueueBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        else QueueBorder.ClearValue(Border.BackgroundProperty);
        QueueBorder.Width = drawer ? width : double.NaN;
        QueueBorder.HorizontalAlignment = drawer ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        QueueBorder.Visibility = Shown(visible);
        QueueDismissArea.Visibility = Shown(drawer && visible);
        if (_queueSplitter != null) _queueSplitter.Visibility = Shown(visible && !drawer);
        QueueToggle.ToolTip = visible ? "收起播放队列" : "展开播放队列";
        AutomationProperties.SetName(QueueToggle, $"{QueueToggle.ToolTip} · {Vm.Queue.Count} 首");
        QueueToggle.SetResourceReference(ForegroundProperty, visible ? "AccentBrush" : "TextBrush");
    }
    private void SetQueueOpen(bool open)
    {
        if (NarrowWindow) _drawerOpen = open;
        else
        {
            Vm.Settings.QueuePinned = Vm.Settings.QueueVisible = open;
            Vm.SaveSettings();
        }
        ApplyQueueLayout();
        if (!open) QueueToggle.Focus();
    }
    private void ToggleQueueClick(object sender, RoutedEventArgs e) => SetQueueOpen(QueueBorder.Visibility != Visibility.Visible);
    private void DismissQueue(object sender, MouseButtonEventArgs e) { SetQueueOpen(false); e.Handled = true; }
    private void ScheduleLayoutSave() { _layoutSave.Stop(); _layoutSave.Start(); }
    private void SaveProductLayout()
    {
        if (WindowState == WindowState.Normal) { Vm.Settings.MainWidth = Width; Vm.Settings.MainHeight = Height; }
        if (_details?.View is GridView view)
            Vm.Settings.TrackColumns = view.Columns.Where(c => ((GridViewColumnHeader)c.Header).Content.ToString() != "#")
                .Select((c, i) => new TrackColumnPreference
                {
                    Name = ((GridViewColumnHeader)c.Header).Content.ToString()!, Width = PreferredWidth(c),
                    Visible = c.Width != 0, Order = i
                }).ToList();
        Vm.SaveSettings();
    }
    private void RefreshSidebarPlaylists() => Vm.Run(async () =>
    {
        if (_sidebarPlaylists == null) return; int generation = ++_playlistRefresh;
        var list = Vm.Playlists.Local.Select(p => new LibraryItem(p.Id, p.Name, $"{p.Tracks.Count} 首", "local-playlist") { LocalCoverPath = p.CoverPath, Cover = p.CoverPath is string path ? CoverCacheService.Load(path, 64) : null }).ToList();
        if (!Vm.IsLocalCatalog && Vm.Api.Configured) try { var root = await Vm.Api.CallAsync("getPlaylists"); if (root.TryGetProperty("playlists", out var playlists)) RowsSidebar(playlists, list); } catch (ApiException) { }
        if (generation == _playlistRefresh) _sidebarPlaylists.ItemsSource = list;
    });
    private static void RowsSidebar(System.Text.Json.JsonElement parent, List<LibraryItem> items) { if (parent.TryGetProperty("playlist", out var rows)) foreach (var row in rows.EnumerateArray()) items.Add(new(NavidromeApiClient.Text(row, "id"), NavidromeApiClient.Text(row, "name"), "服务器歌单", "playlist", NavidromeApiClient.Text(row, "coverArt"))); }
    private void ShowSearchHistory() { var menu = new ContextMenu(); foreach (var query in Vm.SearchHistory.ToArray()) AddItem(menu, query, () => { SearchBox.Text = query; }); AddItem(menu, "清空搜索记录", Vm.ClearSearchHistory); menu.PlacementTarget = SearchBox; menu.IsOpen = true; }
    private void ViewMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        AddItem(menu, DetailedList ? "切换简洁列表" : "切换详细列表", SwitchSongView);
        AddItem(menu, Vm.Settings.CompactTracks ? "标准行高" : "紧凑行高", () => { Vm.Settings.CompactTracks = !Vm.Settings.CompactTracks; ApplyListMode(); Vm.SaveSettings(); });
        AddItem(menu, QueueBorder.IsVisible ? "收起队列" : "展开队列", () => SetQueueOpen(!QueueBorder.IsVisible));
        menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
    private void SwitchSongView()
    {
        var original = VisibleSongList;
        var selection = original.SelectedItems.Cast<Track>().ToArray();
        double offset = BrowseScroll(original)?.VerticalOffset ?? 0;
        if (AlbumPage) Vm.Settings.DetailedAlbumTracks = !DetailedList;
        else if (CloudPage) Vm.Settings.CloudDetailedTracks = !DetailedList;
        else Vm.Settings.DetailedTracks = !DetailedList;
        ApplyListMode();
        var current = VisibleSongList;
        current.SelectedItems.Clear();
        foreach (var track in selection) current.SelectedItems.Add(track);
        current.UpdateLayout();
        BrowseScroll(current)?.ScrollToVerticalOffset(offset);
        Vm.SaveSettings();
    }
    private void BrowseMoreClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        if (Vm.IsLocalCatalog)
        {
            AddItem(menu, "打开音乐文件…", OpenLocalFiles);
            AddItem(menu, "添加音乐目录…", OpenMusicFolder);
            AddItem(menu, "曲库整理", ShowLibraryTools);
        }
        else AddItem(menu, "下载管理", () => Host.ShowTools("离线"));
        AddItem(menu, "歌词与歌单", () => Host.ShowTools("歌词")); AddItem(menu, "搜索记录", ShowSearchHistory); AddItem(menu, "查看听歌历史", () => new ListeningHistoryWindow(Vm) { Owner = this }.Show()); menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
    private void QueueMoreClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        AddItem(menu, "撤销上次队列修改", () => Vm.Run(Vm.UndoQueueAsync)); ((MenuItem)menu.Items[0]).IsEnabled = Vm.CanUndoQueue;
        AddItem(menu, "保存到歌单…", () => Host.ShowTools("歌单", Vm.Queue.ToArray())); ((MenuItem)menu.Items[1]).IsEnabled = Vm.Queue.Count > 0;
        AddItem(menu, "移除选中歌曲", () => Vm.RemoveRange(SelectedQueueIndices())); ((MenuItem)menu.Items[2]).IsEnabled = QueueList.SelectedItems.Count > 0;
        AddItem(menu, "清空队列", Vm.ClearQueue); ((MenuItem)menu.Items[3]).IsEnabled = Vm.Queue.Count > 0;
        if (!NarrowWindow)
        {
            var pin = new MenuItem { Header = "固定队列侧栏", IsCheckable = true, IsChecked = Vm.Settings.QueuePinned };
            pin.Click += (_, _) => { Vm.Settings.QueuePinned = pin.IsChecked; ApplyQueueLayout(); Vm.SaveSettings(); };
            menu.Items.Add(pin);
        }
        menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
    private void ShuffleBrowseClick(object sender, RoutedEventArgs e) => Vm.Run(() => Vm.PlayCompleteBrowseAsync(shuffle: true));
    private void AlbumDownloadClick(object sender, RoutedEventArgs e) => DownloadTracks(TracksList.Items.Cast<Track>());
    private void ShowLibraryTools()
    {
        var menu = new ContextMenu(); AddItem(menu, "重新扫描", () => Vm.Run(Vm.LocalLibrary.ScanAsync)); AddItem(menu, "查找重复文件", () => Vm.Run(async () => { var duplicates = await Vm.LocalLibrary.FindDuplicatesAsync(); new TextReportWindow("重复文件", duplicates.Count == 0 ? "没有发现内容完全相同的文件。" : string.Join("\n\n", duplicates.Select(g => string.Join("\n", g)))) { Owner = this }.Show(); })); AddItem(menu, "查看听歌历史（按日期）", () => new ListeningHistoryWindow(Vm) { Owner = this }.Show()); AddItem(menu, "清除本机听歌历史", Vm.ClearListeningHistory); menu.IsOpen = true;
    }
    private void RelocateSelected() { if (TracksList.SelectedItem is not Track { IsLocal: true } track) return; var picker = new Microsoft.Win32.OpenFileDialog { Title = "重新定位：" + track.Title }; if (picker.ShowDialog(this) == true) Vm.Run(() => Vm.LocalLibrary.RelocateAsync(track, picker.FileName)); }
    internal static void NameAccessibleControls(DependencyObject root)
    {
        if (root is FrameworkElement element && root is System.Windows.Controls.Primitives.ButtonBase or TextBox or ComboBox or Slider &&
            string.IsNullOrEmpty(AutomationProperties.GetName(element)))
        { string? name = element.ToolTip as string ?? (root as ContentControl)?.Content as string; if (!string.IsNullOrWhiteSpace(name)) AutomationProperties.SetName(element, name); }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) NameAccessibleControls(VisualTreeHelper.GetChild(root, i));
    }
}

internal sealed class TextReportWindow : DialogShell
{
    public TextReportWindow(string title, string text) : base(title, 720, 480) { Body.Children.Add(new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); }
}
