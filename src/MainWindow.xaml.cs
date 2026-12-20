using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
namespace ChiliMusic;
public partial class MainWindow : Window
{
    private void ListeningClick(object sender, RoutedEventArgs e) => new ListeningWindow(Vm) { Owner=this }.ShowDialog();
    private App Host => (App)Application.Current; private PlayerViewModel Vm => Host.Vm;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _coverTimer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private Point _dragStart; private int _dragIndex = -1;
    private void ImmersiveClick(object sender, RoutedEventArgs e) => Host.ShowImmersive();
    private void PlayLibraryCard(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LibraryItem item }) Vm.Run(() => Vm.PlayLibraryAsync(item));
        e.Handled = true;
    }
    public MainWindow(PlayerViewModel vm)
    {
        InitializeComponent(); WindowAppearance.Attach(this); DataContext = vm;
        vm.Api.Netease.AccountChanged += AccountWallChanged;
        vm.FavoritesChanged += AccountWallChanged;
        vm.BrowseArrived += _ => RefreshTide();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName==nameof(vm.Current) && _rendering) { UpdateLocateIndex(); RefreshLocator(); }
            if (e.PropertyName == nameof(vm.Section)) { _manualWall=null; _listMode = false; if (StageActive) _savedOffset=0; else _offset=0; }
            if (e.PropertyName is nameof(vm.Section) or nameof(vm.IsBrowsing)) RefreshTide();
        };
        IsVisibleChanged += (_, _) => { if (StageActive) { if(IsVisible) ScheduleWall(); else ClearSea(); } else RefreshTide(); };
        Closed += (_, _) => { ClosePool(false); vm.Api.Netease.AccountChanged -= AccountWallChanged; vm.FavoritesChanged -= AccountWallChanged; ClearSea(); _wallRequest?.Cancel(); };
        SourceInitialized += (_, _) => AttachPreview();
        Loaded += (_, _) => ApplyGlass();
        StateChanged += (_, _) => UpdateDrift();
        LibraryList.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(LibraryPointerDown), true);
        LibraryList.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(LibraryPointerUp), true);
        AllowDrop = true; PreviewDragOver += (_, e) => { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } }; PreviewDrop += (_, e) => { if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) { var files = (string[])e.Data.GetData(System.Windows.DataFormats.FileDrop); e.Handled = true; Vm.Run(() => Vm.OpenLocalFilesAsync(files)); } };
        void LayoutRows()
        {
            bool songs = vm.ShowSongs && !System.Windows.Data.CollectionViewSource.GetDefaultView(vm.Results).IsEmpty;
            bool cards = !System.Windows.Data.CollectionViewSource.GetDefaultView(vm.Library).IsEmpty && (!vm.IsSearch || vm.ShowAlbums);
            if (CloudArtist && cards && songs) { cards = _artistAlbums; songs = !cards; }
            if (Vm.IsSearch && Vm.SearchCategory == "全部" && songs) cards = false;
            TrackRow.Height = new GridLength(cards ? songs ? 2 : 0 : 1, GridUnitType.Star);
            LibraryList.Visibility = Shown(cards);
            LibraryRow.Height = new GridLength(cards ? 1 : 0, GridUnitType.Star);
            EmptyPanel.Visibility = Shown(!songs && !cards);
            if (!songs && !cards) UpdateEmptyState();
            UpdateSongView();
        }
        vm.Results.CollectionChanged += (_, _) => LayoutRows(); vm.Library.CollectionChanged += (_, _) => LayoutRows(); LayoutRows();
        System.Windows.Data.CollectionViewSource.GetDefaultView(vm.Results).CollectionChanged += (_, _) => LayoutRows(); System.Windows.Data.CollectionViewSource.GetDefaultView(vm.Library).CollectionChanged += (_, _) => LayoutRows();
        Loaded += (_, _) => { UpdateNavigation(); CategoryBox.SelectedIndex = FormatBox.SelectedIndex = 0; SortBox.SelectedItem = SortBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == vm.AlbumSort); };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Navigation)) UpdateNavigation(); if (e.PropertyName is nameof(vm.ShowSongs) or nameof(vm.ShowAlbums) or nameof(vm.Section) or nameof(vm.IsBrowsing) or nameof(vm.BrowseFailed)) LayoutRows(); if (e.PropertyName is nameof(vm.IsBrowsing) or nameof(vm.HasMore) or nameof(vm.BrowseFailed)) UpdateBrowseFooter(); };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Vm.Run(() => string.IsNullOrWhiteSpace(SearchBox.Text) ? Vm.ClearSearchAsync() : Vm.BrowseAsync("搜索", SearchBox.Text.Trim())); };
        _coverTimer.Tick += (_, _) => { _coverTimer.Stop(); RefreshVisibleCovers(); };
        LibraryList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(BrowseScrolled)); TracksList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(BrowseScrolled));
        IsVisibleChanged += (_, _) => { if (IsVisible) { _coverTimer.Start(); } else { _coverTimer.Stop(); Vm.ReleaseBrowseImages(); } };
        Closing += (_, e) => { if (Host.Exiting) return; if (Vm.Settings.CloseToTray) { e.Cancel = true; Hide(); } else Host.Exit(); };
        var menu = new ContextMenu(); AddItem(menu, "立即播放", () => { if (TracksList.SelectedItem is Track t) Vm.Run(() => Vm.PlayBrowseTrackAsync(t)); }); AddItem(menu, "下一首播放", () => Vm.AddRange(SelectedTracks(), true)); AddItem(menu, "添加到队列", () => Vm.AddRange(SelectedTracks(), false)); TracksList.ContextMenu = menu;
        var qm = new ContextMenu(); AddItem(qm, "移除所选", RemoveSelectedQueueRows); AddItem(qm, "上移", () => Vm.Move(SelectedQueueIndex, SelectedQueueIndex - 1)); AddItem(qm, "下移", () => Vm.Move(SelectedQueueIndex, SelectedQueueIndex + 1)); QueueList.ContextMenu = qm;
        TracksList.SelectionMode = SelectionMode.Extended;
        AddItem(menu, "加入歌单…", () => Host.ShowTools("歌单", TracksList.SelectedItems.Cast<Track>().ToArray()));
        AddItem(menu, "下载", () => DownloadTracks(SelectedTracks()));
        AddItem(menu, "添加音乐文件夹…", OpenMusicFolder);
        var albumsMenu = new ContextMenu(); AddItem(albumsMenu, "打开", () => { if (LibraryList.SelectedItem is LibraryItem item) Vm.Run(() => Vm.BrowseAsync(item.Title, item: item)); }); AddItem(albumsMenu, "下载专辑", () => { if (LibraryList.SelectedItem is LibraryItem item) { if (item.Id.StartsWith("ncm:") && !Vm.Api.Netease.LoggedIn) { Host.ShowNetease(); return; } Host.ShowTools("离线"); Vm.Run(() => Vm.DownloadAlbumAsync(item)); } }); LibraryList.ContextMenu = albumsMenu; LibraryList.PreviewMouseRightButtonDown += SelectRightClick;
        AddItem(qm, "保存到歌单…", () => Host.ShowTools("歌单", Vm.Queue.ToArray()));
        TracksList.PreviewMouseRightButtonDown += SelectRightClick; QueueList.PreviewMouseRightButtonDown += SelectRightClick;
        InitializeInteractions(menu, qm, albumsMenu);
        InitializeBrowsePosition();
        InitializeProduct();
        InitializeMusicNavigation(LayoutRows);
    }
    private static void AddItem(ContextMenu menu, string name, Action action) { var item = new MenuItem { Header = name }; item.Click += (_, _) => action(); menu.Items.Add(item); }
    private static ListBoxItem? Row(DependencyObject? node, bool skipButtons = false)
    {
        while (node != null && node is not ListBoxItem)
        {
            if (skipButtons && node is Button) return null;
            node = node is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(node);
        }
        return node as ListBoxItem;
    }
    private void SelectRightClick(object sender, MouseButtonEventArgs e) { if (Row(e.OriginalSource as DependencyObject) is { } row && !row.IsSelected) { if (sender is ListBox list) list.SelectedItems.Clear(); row.IsSelected = true; } }
    public void FocusSearch() { SearchBox.Focus(); }
    public void FocusQueue() { if (!QueueBorder.IsVisible) SetQueueOpen(true); QueueList.Focus(); }
    internal void ApplyGlass()
    {
        int amount = SystemParameters.HighContrast ? 0 : Math.Clamp(Vm.Settings.GlassTransparency, 0, 55);
        // A separate native acrylic backdrop has its own silhouette on layered windows.
        // Keep all translucent artwork inside the single WPF content clip.
        GlassBase.Transparency = StageBase.Transparency = amount;
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        _searchTimer.Stop();
        string section = ((Button)sender).Content.ToString()!;
        if (Vm.IsNeteaseCatalog && !Vm.Api.Netease.LoggedIn &&
            section is "我喜欢的音乐" or "私人 FM" or "音乐云盘" or "收藏专辑" or "每日推荐" or "最近播放")
        {
            Host.ShowNetease();
            return;
        }
        Vm.Run(() => Vm.NavigateSectionAsync(section));
    }
    private void UpdateNavigation()
    {
        string section = Vm.Navigation == "本地音乐" && Vm.IsLocalCatalog
            ? Vm.LocalView == "歌曲" ? "所有歌曲" : Vm.LocalView
            : Vm.Navigation;
        if (Vm.IsSearch) section = "";
        if (Vm.BrowseItem != null)
            section = Vm.BrowseItem.Kind switch
            {
                "artist" or "local-artist" => "歌手",
                "album" or "local-album" => "专辑",
                "playlist" or "local-playlist" => "歌单",
                _ => _path.Count > 2 ? _path[1].Label : section
            };
        foreach (var button in NavigationStack.Children.OfType<Button>())
        {
            bool selected = button.Content.ToString() == section || button == FavoritesNavigation && section == "收藏";
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            button.SetResourceReference(Button.ForegroundProperty, selected ? "AccentBrush" : "TextBrush");
            button.ApplyTemplate();
            if (button.Template.FindName("Indicator", button) is FrameworkElement indicator)
                indicator.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    private void SearchChanged(object sender, TextChangedEventArgs e) { _searchTimer.Stop(); if (!_syncSearch) _searchTimer.Start(); }
    private void ClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        _searchTimer.Stop();
        Vm.Run(Vm.ClearSearchAsync);
    }
    private void CategoryChanged(object sender, SelectionChangedEventArgs e) { if (DataContext is PlayerViewModel vm && CategoryBox.SelectedItem is ComboBoxItem item) vm.SearchCategory = (string)item.Content; }
    private void FormatChanged(object sender, SelectionChangedEventArgs e) { if (DataContext is PlayerViewModel vm && FormatBox.SelectedItem is ComboBoxItem item) vm.FormatFilter = (string)item.Content; }
    private void SortChanged(object sender, SelectionChangedEventArgs e) { if (DataContext is PlayerViewModel vm && SortBox.SelectedItem is ComboBoxItem item) vm.AlbumSort = (string)item.Tag; }
    private void NeteaseClick(object sender, RoutedEventArgs e) => Host.ShowNetease();
    private void RemoteClick(object sender, RoutedEventArgs e) => Host.ShowRemote();
    private void LyricsClick(object sender, RoutedEventArgs e) => Host.ShowTools("歌词");
    private void FiltersClick(object sender, RoutedEventArgs e) => FilterPopup.IsOpen = !FilterPopup.IsOpen;
    private void UpdateEmptyState()
    {
        bool filtered = Vm.FormatFilter != "全部格式" || Vm.ArtistFilter.Length > 0 || Vm.AlbumFilter.Length > 0 || Vm.IsSearch && Vm.SearchCategory != "全部";
        bool library = !Vm.HasLocalTracks && Vm.IsLocalCatalog && Vm.BrowseItem == null &&
            Vm.Section is "本地音乐" or "所有歌曲" or "专辑" or "歌手" or "最近添加";
        bool ready = !Vm.IsBrowsing;
        bool connect = !Vm.IsSearch && Vm.CatalogSource == "navidrome" && !Vm.Api.NavidromeConfigured;
        bool login = !Vm.IsSearch && Vm.IsNeteaseCatalog && !Vm.Api.Netease.LoggedIn &&
            Vm.Section is "收藏" or "我喜欢的音乐" or "音乐云盘" or "每日推荐" or "私人 FM" or "最近播放" or "歌单" or "收藏专辑";
        EmptyClear.Visibility = Shown(ready && Vm.IsSearch);
        EmptyReset.Visibility = Shown(ready && filtered);
        EmptyAdd.Visibility = Shown(ready && library && !filtered);
        EmptyConnect.Visibility = Shown(ready && connect);
        EmptyLogin.Visibility = Shown(ready && login);
        EmptyHeading.Text = Vm.IsBrowsing ? "正在加载…" : Vm.BrowseFailed ? "曲库加载失败" :
            filtered || Vm.IsSearch ? "没有找到匹配的内容" : library ? "尚未添加本地音乐" :
            connect ? "连接你的 Navidrome 曲库" : login ? "登录后查看网易云音乐" : $"暂无{Vm.Section}";
        EmptyHint.Text = Vm.IsBrowsing ? "" : Vm.BrowseFailed ? "可以重新加载此页。" :
            Vm.IsSearch ? "试试其他关键词。" : filtered ? "调整或重置筛选条件。" :
            library ? "选择存放音乐的文件夹，或把音乐文件拖到这里。" :
            Vm.Section == "离线音乐" ? "下载歌曲或专辑后，即可在断网时播放。" : "";
        EmptyHint.Visibility = Shown(EmptyHint.Text.Length > 0);
    }
    private void UpdateBrowseFooter()
    {
        bool retry = Vm.BrowseFailed;
        BrowseFooter.Visibility = Shown(Vm.HasMore || retry || Vm.IsBrowsing && (Vm.Results.Count + Vm.Library.Count > 0));
        MorePageButton.Visibility = Shown(!Vm.IsBrowsing && (retry || Vm.HasMore));
        MorePageButton.Content = retry ? "重试" : "加载更多";
        BrowseFooterText.Text = Vm.IsBrowsing ? "正在加载…" : retry ? "加载失败" : "还有更多内容";
    }
    private void EmptyClearClick(object sender, RoutedEventArgs e) { _searchTimer.Stop(); Vm.Run(Vm.ClearSearchAsync); }
    private void EmptyAddClick(object sender, RoutedEventArgs e) => OpenMusicFolder();
    private void ResetFiltersClick(object sender, RoutedEventArgs e) => Vm.ResetBrowseFilters();
    private void LoadMoreClick(object sender, RoutedEventArgs e) =>
        Vm.Run(() => Vm.HasMore ? Vm.LoadMoreAsync() : Vm.BrowseAsync(Vm.Section, Vm.BrowseQuery, Vm.BrowseItem, remember: false));
    private void OpenMusicFolder() { var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "添加音乐文件夹" }; if (dialog.ShowDialog(this) == true) Vm.Run(() => Vm.AddFolderAsync(dialog.FolderName)); }
    private void BrowseScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!IsVisible || _restoringBrowse) return; _coverTimer.Stop(); _coverTimer.Start();
        if (e.VerticalChange > 0 && e.ExtentHeight - e.ViewportHeight - e.VerticalOffset < (ReferenceEquals(sender, LibraryList) ? 360 : 5)) Vm.Run(Vm.LoadMoreAsync);
    }
    private void RefreshVisibleCovers()
    {
        if (!IsVisible) return; var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Vm.Library); int first = int.MaxValue, last = -1;
        foreach (var container in UiVerification.FindAll<ListBoxItem>(LibraryList)) { int i = LibraryList.ItemContainerGenerator.IndexFromContainer(container); var rect = container.TransformToAncestor(LibraryList).TransformBounds(new Rect(container.RenderSize)); if (i >= 0 && rect.Bottom >= 0 && rect.Top <= LibraryList.ActualHeight) { first = Math.Min(first, i); last = Math.Max(last, i); } }
        if (last >= 0) Vm.Run(() => Vm.LoadVisibleCoversAsync(first, last - first + 1));
    }
    private void PlaySelected(object sender, MouseButtonEventArgs e) { if (Row(e.OriginalSource as DependencyObject) != null && TracksList.SelectedItem is Track t) Vm.Run(() => Vm.PlayBrowseTrackAsync(t)); }
    private void OpenLibrary(object sender, MouseButtonEventArgs e) { if (Row(e.OriginalSource as DependencyObject) != null && LibraryList.SelectedItem is LibraryItem item) Vm.Run(() => Vm.BrowseAsync(item.Title, item: item)); }
    private void PlayQueue(object sender, MouseButtonEventArgs e)
    {
        if (Row(e.OriginalSource as DependencyObject, skipButtons: true) != null) PlayQueueSelection();
    }
    private void ClearQueue(object sender, RoutedEventArgs e) => Vm.ClearQueue();
    private void RandomAll(object sender, RoutedEventArgs e) => Vm.Run(() => Vm.RandomAsync(false));
    private void RandomStarred(object sender, RoutedEventArgs e) => Vm.Run(() => Vm.RandomAsync(true));
    private void SettingsClick(object sender, RoutedEventArgs e) => Host.ShowSettings();
    private void OpenFilesClick(object sender, RoutedEventArgs e) => OpenLocalFiles();
    public void OpenLocalFiles() { var dialog = new Microsoft.Win32.OpenFileDialog { Title = "打开音乐文件", Multiselect = true, Filter = "音乐文件|*.mp3;*.flac;*.ape;*.aac;*.m4a;*.alac;*.wav;*.ogg;*.opus;*.wma;*.dsf;*.dff;*.aif;*.aiff;*.wv;*.tta;*.tak;*.mpc;*.ac3;*.dts;*.cue|所有文件|*.*" }; if (dialog.ShowDialog(this) == true) Vm.Run(() => Vm.OpenLocalFilesAsync(dialog.FileNames)); }
    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void MiniClick(object sender, RoutedEventArgs e) { Hide(); Host.ShowMini(); }
    private void InfoClick(object sender, RoutedEventArgs e) { var existing = Application.Current.Windows.Cast<Window>().OfType<InfoWindow>().FirstOrDefault(); if (existing != null) { existing.Activate(); return; } new InfoWindow(Vm) { Owner = this }.Show(); }
    private void PlayResults(object sender, RoutedEventArgs e) { Vm.Run(Vm.ToggleBrowsePlaybackAsync); }
    private void QueueDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(QueueList);
        var row = Row(e.OriginalSource as DependencyObject, skipButtons: true);
        _dragIndex = row == null ? -1 : QueueSourceIndex(QueueList.ItemContainerGenerator.IndexFromContainer(row));
    }
    private void QueueMove(object sender, System.Windows.Input.MouseEventArgs e) { if (e.LeftButton != MouseButtonState.Pressed || _dragIndex < 0) return; var p = e.GetPosition(QueueList); if (Math.Abs(p.Y - _dragStart.Y) > 8) { System.Windows.DragDrop.DoDragDrop(QueueList, new DataObject("QueueIndex", _dragIndex), DragDropEffects.Move); _dragIndex = -1; } }
    private void QueueDrop(object sender, System.Windows.DragEventArgs e) { if (!e.Data.GetDataPresent("QueueIndex")) return; var row = Row(e.OriginalSource as DependencyObject); int to = row == null ? Vm.Queue.Count - 1 : QueueSourceIndex(QueueList.ItemContainerGenerator.IndexFromContainer(row)); Vm.Move((int)e.Data.GetData("QueueIndex"), to); }
}
