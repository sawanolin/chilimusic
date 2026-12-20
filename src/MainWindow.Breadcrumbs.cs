using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FontFamily = System.Windows.Media.FontFamily;

namespace ChiliMusic;

public partial class MainWindow
{
    private IReadOnlyList<BrowseCrumb> _path = [];
    private int _pathWidth;

    private void UpdateBreadcrumbs()
    {
        int width = (int)Breadcrumbs.ActualWidth;
        var path = Vm.BrowsePath();
        if (width == _pathWidth && _path.SequenceEqual(path)) return;
        _path = path;
        _pathWidth = width;
        Breadcrumbs.Children.Clear();
        Breadcrumbs.ColumnDefinitions.Clear();
        if (width <= 0) return;

        const double separatorWidth = 16;
        Button Segment(BrowseCrumb crumb, bool current)
        {
            var button = new Button
            {
                Tag = crumb, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0),
                Height = 28, MaxWidth = current ? double.PositiveInfinity : 160,
                HorizontalAlignment = HorizontalAlignment.Left, FontSize = 12,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
                ToolTip = current ? $"{crumb.Label} · 回到页首" : $"转到{crumb.Label}",
                Content = new TextBlock { Text = crumb.Label, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            AutomationProperties.SetName(button, crumb.Label);
            button.Click += (_, _) => FollowCrumb(crumb, current);
            return button;
        }

        void Append(FrameworkElement element, bool last = false)
        {
            Grid.SetColumn(element, Breadcrumbs.ColumnDefinitions.Count);
            Breadcrumbs.ColumnDefinitions.Add(new ColumnDefinition { Width = last ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Breadcrumbs.Children.Add(element);
        }
        void AddParent(Button button)
        {
            Append(button);
            var arrow = new CenteredGlyph
            {
                Text = "\uE76C", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                Width = separatorWidth, FontSize = 9, VerticalAlignment = VerticalAlignment.Center
            };
            arrow.SetResourceReference(ForegroundProperty, "MutedBrush");
            Append(arrow);
        }
        double Measure(Button button)
        {
            // Measure with the same inherited font and style as the final row.
            button.FontFamily = FontFamily;
            button.Style = (Style)FindResource(typeof(Button));
            button.Measure(new System.Windows.Size(double.PositiveInfinity, 28));
            return Math.Ceiling(button.DesiredSize.Width);
        }

        // Keep the source and the current page visible. Only the middle levels
        // collapse, and every hidden entry remains reachable from the menu.
        var buttons = path.Select((crumb, i) => Segment(crumb, i == path.Count - 1)).ToArray();
        if (buttons.Length > 1)
        {
            var widths = buttons.Select(Measure).ToArray();
            int last = buttons.Length - 1;
            double used = widths[0] + separatorWidth + Math.Min(widths[last], 112);
            for (int i = 1; i < last; i++) used += widths[i] + separatorWidth;
            int firstVisible = 1;
            if (used > width && last > 1)
            {
                used += 28 + separatorWidth;
                while (used > width && firstVisible < last)
                    used -= widths[firstVisible++] + separatorWidth;
            }
            AddParent(buttons[0]);
            if (firstVisible > 1)
            {
                var more = new Button
                {
                    Style = (Style)FindResource("IconButton"), Content = "\uE712", Margin = new Thickness(0),
                    Height = 28, Width = 28, FontSize = 14, ToolTip = "展开中间路径"
                };
                AutomationProperties.SetName(more, "展开中间路径");
                var menu = new ContextMenu { PlacementTarget = more, Placement = PlacementMode.Bottom };
                foreach (var hidden in path.Skip(1).Take(firstVisible - 1))
                    AddItem(menu, hidden.Label, () => FollowCrumb(hidden, false));
                more.ContextMenu = menu;
                more.Click += (_, _) => menu.IsOpen = true;
                AddParent(more);
            }
            for (int i = firstVisible; i < last; i++) AddParent(buttons[i]);
        }
        Append(buttons[^1], true);
    }

    private void FollowCrumb(BrowseCrumb crumb, bool current)
    {
        _searchTimer.Stop();
        _suggestions.IsOpen = false;
        FilterPopup.IsOpen = false;
        if (!current) { Vm.Run(() => Vm.OpenCrumbAsync(crumb)); return; }
        _syncSearch = true;
        SearchBox.Text = Vm.IsSearch ? Vm.BrowseQuery : "";
        _syncSearch = false;
        BrowseScroll(VisibleSongList)?.ScrollToTop();
        BrowseScroll(LibraryList)?.ScrollToTop();
    }
}
