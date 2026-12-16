using Microsoft.Win32;
using System.Windows.Media;
namespace ChiliMusic;
public static class Theme
{
    public static event Action? Updated;
    public static bool IsDark { get; private set; }
    private static Color? _coverAccent;
    private static ArtworkPalette _artwork;
    public static ColorTheme Current { get; private set; } = ThemeCatalog.All[0];
    public static void Apply(string mode)
    {
        mode = ThemeCatalog.Normalize(mode); bool dark = false;
        if (mode == "System") try { using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); dark = (int?)key?.GetValue("AppsUseLightTheme") == 0; } catch { }
        Current = ThemeCatalog.Get(mode == "System" ? dark ? "sonora_dark" : "sonora_light" : mode); IsDark = Current.Dark;
        var colors = new[] { Current.Background, Current.Surface, Current.Text, Current.Muted, Current.Border, Current.Selected, Current.Accent };
        string[] extraKeys = ["HeaderBrush", "SidebarBrush", "QueueBrush", "SelectedBrush", "QualityBrush"];
        string[] extraColors = [Current.Background, Current.Sidebar, Current.Sidebar, Current.Selected, Current.Muted];
        for (int i = 0; i < extraKeys.Length; i++) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(extraColors[i])); b.Freeze(); Application.Current.Resources[extraKeys[i]] = b; }
        string[] keys = ["BackgroundBrush", "SurfaceBrush", "TextBrush", "MutedBrush", "BorderBrush", "HoverBrush", "AccentBrush"];
        for (int i = 0; i < keys.Length; i++) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i])); brush.Freeze(); Application.Current.Resources[keys[i]] = brush; }
        Application.Current.Resources["InputBrush"] = new SolidColorBrush(Parse(Current.Input));
        Application.Current.Resources["TableHeaderBrush"] = new SolidColorBrush(Blend(Parse(Current.Background), Parse(Current.Text), IsDark ? .04 : .025));
        Application.Current.Resources["PopoverBrush"] = new SolidColorBrush(Parse(Current.Surface));
        Application.Current.Resources["SubtleBrush"] = new SolidColorBrush(Blend(Parse(Current.Background), Parse(Current.Text), IsDark ? .07 : .04));
        Application.Current.Resources[System.Windows.SystemColors.ControlBrushKey] = new SolidColorBrush(Parse(Current.Surface));
        Application.Current.Resources["MutedBrush"] = new SolidColorBrush(Readable(Parse(Current.Muted), Parse(Current.Background), Parse(Current.Surface), Parse(Current.Selected)));
        // Transparent materials use independently tuned light and dark tints.
        void Material(string key, string start, string end)
        {
            var brush = new LinearGradientBrush(Parse(start), Parse(end), 27);
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        Material("PrismPane", IsDark ? "#46141E2C" : "#61FFFFFF", IsDark ? "#59101A29" : "#29EDF5FF");
        Material("PrismInput", IsDark ? "#9B0D1520" : "#ADFFFFFF", IsDark ? "#7B1F2533" : "#70F6FCFF");
        Material("PrismChoice", IsDark ? "#55306F83" : "#C8FFFFFF", IsDark ? "#49454785" : "#7BAEE4F3");
        Material("PrismTint", IsDark ? "#222AB6B5" : "#408EEAD7", IsDark ? "#23564EBC" : "#32AAB3FF");
        ApplyAccent();
        foreach (var window in Application.Current.Windows.Cast<System.Windows.Window>()) WindowAppearance.Apply(window);
        Updated?.Invoke();
    }
    public static void SetCoverAccent(System.Windows.Media.Imaging.BitmapSource? cover, bool enabled)
    {
        _artwork = cover == null ? default : CoverPalette.Sample(cover);
        _coverAccent = enabled ? _artwork.Primary : null;
        ApplyAccent();
    }
    private static void ApplyAccent()
    {
        // A dark album sleeve keeps white transport controls readable in every theme.
        var source = _artwork.Primary ?? Parse(Current.Accent);
        CoverPalette.ToHsl(source, out double h, out double s, out _);
        if (s < .08) h = .62;
        var vivid = CoverPalette.FromHsl(h, Math.Clamp(s, .46, .78), .48);
        var companion = _artwork.Secondary ?? CoverPalette.FromHsl((h + .13) % 1, .6, .47);
        var night = Color.FromRgb(13, 18, 36);
        var sleeve = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, .8) };
        sleeve.GradientStops.Add(new(Blend(night, vivid, .56), 0));
        sleeve.GradientStops.Add(new(Blend(night, vivid, .21), .64));
        sleeve.GradientStops.Add(new(Blend(night, companion, .47), 1));
        sleeve.Freeze();
        Application.Current.Resources["SleeveBrush"] = sleeve;
        var edge = IsDark ? Colors.White : Colors.Black;
        edge.A = IsDark ? (byte)39 : (byte)25;
        Set("DockEdgeBrush", edge);
        Set("SleeveIconBrush", Readable(vivid, Parse(Current.Surface), Parse(Current.Selected)));
        Color fill;
        if (_coverAccent is not Color c)
        {
            Application.Current.Resources["AccentBrush"] = new SolidColorBrush(Readable(Parse(Current.Accent), Parse(Current.Background), Parse(Current.Surface), Parse(Current.Selected)));
            Application.Current.Resources["SelectedBrush"] = new SolidColorBrush(Parse(Current.Selected));
            fill = Parse(Current.Accent);
        }
        else
        {
            var selectedColor = Blend(Parse(Current.Background), c, IsDark ? .23 : .10);
            var brush = new SolidColorBrush(Readable(c, Parse(Current.Background), Parse(Current.Surface), selectedColor)); brush.Freeze(); Application.Current.Resources["AccentBrush"] = brush;
            var selected = new SolidColorBrush(selectedColor); selected.Freeze(); Application.Current.Resources["SelectedBrush"] = selected;
            fill = c;
        }
        // Keep text readable on the filled buttons for both themes and cover accents.
        var darkText = Color.FromRgb(23, 23, 23);
        bool white = Contrast(fill, Colors.White) >= Contrast(fill, darkText);
        if (Current.Id == "moon_white" && _coverAccent == null) { white = true; for (int i = 0; i < 12 && Contrast(fill, Colors.White) < 4.5; i++) fill = Blend(fill, Colors.Black, .025); }
        if (!white && Contrast(fill, darkText) < 4.5) darkText = Colors.Black;
        Color Mix(Color color, double amount) => Color.FromRgb((byte)(color.R * (1 - amount) + (white ? 0 : 255) * amount), (byte)(color.G * (1 - amount) + (white ? 0 : 255) * amount), (byte)(color.B * (1 - amount) + (white ? 0 : 255) * amount));
        Set("AccentFillBrush", fill); Set("AccentForegroundBrush", white ? Colors.White : darkText); Set("AccentHoverBrush", Mix(fill, .10)); Set("AccentPressedBrush", Mix(fill, .18));
        static void Set(string key, Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); Application.Current.Resources[key] = brush; }
    }
    private static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);
    private static Color Blend(Color a, Color b, double t) => Color.FromRgb((byte)(a.R * (1 - t) + b.R * t), (byte)(a.G * (1 - t) + b.G * t), (byte)(a.B * (1 - t) + b.B * t));
    private static Color Readable(Color color, params Color[] backgrounds)
    {
        Color target = IsDark ? Colors.White : Colors.Black;
        for (int i = 0; i < 30 && backgrounds.Any(bg => Contrast(color, bg) < 4.5); i++) color = Blend(color, target, .06);
        return color;
    }
    public static Dictionary<string, string> WebColors() => new Dictionary<string, string> { ["bg"] = "BackgroundBrush", ["surface"] = "SurfaceBrush", ["input"] = "InputBrush", ["text"] = "TextBrush", ["muted"] = "MutedBrush", ["border"] = "BorderBrush", ["accent"] = "AccentFillBrush", ["accentText"] = "AccentBrush", ["accentFg"] = "AccentForegroundBrush", ["selected"] = "SelectedBrush" }.ToDictionary(p => p.Key, p => ((SolidColorBrush)Application.Current.Resources[p.Value]).Color.ToString().Replace("#FF", "#"));
    internal static double Contrast(Color first, Color second)
    {
        static double Luminance(Color color) { static double Linear(byte value) { double v = value / 255d; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); } return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B); }
        double a = Luminance(first), b = Luminance(second); return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }
}
