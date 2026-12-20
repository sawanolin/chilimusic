using Microsoft.Win32;
using System.Windows.Media;
using System.Windows.Media.Animation;
namespace ChiliMusic;
public static class Theme
{
    public static event Action? Updated;
    internal static event Action? CoverTransition;
    internal static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(820);
    internal static bool CanAnimate => System.Windows.SystemParameters.ClientAreaAnimation && !System.Windows.SystemParameters.HighContrast;
    public static bool IsDark { get; private set; }
    private static Color? _coverAccent;
    private static ArtworkPalette _artwork;
    internal static bool FollowsCover => Current.Id == ThemeCatalog.FollowCover;
    internal static ArtworkPalette PlayingPalette => _artwork;
    internal static Color TargetBackground => Parse(Current.Background);
    internal static int GradientStrength { get; private set; } = ThemeCatalog.DefaultGradient;
    internal static double GradientScale => (double)GradientStrength / ThemeCatalog.DefaultGradient;
    internal static void SetGradientStrength(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (value == GradientStrength) return;
        GradientStrength = value;
        Updated?.Invoke();
    }
    public static ColorTheme Current { get; private set; } = ThemeCatalog.All[0];
    public static void Apply(string mode, int? gradientStrength = null)
    {
        if (gradientStrength.HasValue) GradientStrength = Math.Clamp(gradientStrength.Value, 0, 100);
        mode = ThemeCatalog.Normalize(mode); bool dark = false;
        if (mode is "System" or ThemeCatalog.FollowCover) try { using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); dark = (int?)key?.GetValue("AppsUseLightTheme") == 0; } catch { }
        ApplyPalette(mode == ThemeCatalog.FollowCover ? CoverTheme(dark) :
            ThemeCatalog.Get(mode == "System" ? dark ? "sonora_dark" : "sonora_light" : mode));
    }
    private static ColorTheme CoverTheme(bool dark)
    {
        // Take the hue from the song, but keep surface and text lightness stable.
        CoverPalette.ToHsl(_artwork.Primary ?? Color.FromRgb(81, 131, 170), out double hue, out double saturation, out _);
        string Tone(double chroma, double lightness)
        {
            var c = CoverPalette.FromHsl(hue, chroma, lightness);
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        double accent = Math.Clamp(saturation, .44, .73);
        string background = Tone(dark ? .24 : .40, dark ? .10 : .96);
        return new(ThemeCatalog.FollowCover, ThemeCatalog.FollowName, background, background,
            Tone(.20, dark ? .14 : .985), Tone(.18, dark ? .18 : .99),
            Tone(accent, dark ? .72 : .42), Tone(accent, dark ? .78 : .36),
            Tone(.34, dark ? .22 : .89), Tone(.18, dark ? .30 : .84),
            Tone(.22, dark ? .94 : .18), Tone(.13, dark ? .72 : .39), dark);
    }
    private static void ApplyPalette(ColorTheme palette, bool fade = false)
    {
        var resources = Application.Current.Resources;
        // Sample the animated values, so a skip mid-fade starts where the last frame left off.
        var previous = fade ? resources.Keys.OfType<string>()
            .Where(key => key.EndsWith("Brush", StringComparison.Ordinal) && resources[key] is SolidColorBrush)
            .ToDictionary(key => key, key => ((SolidColorBrush)resources[key]).Color) : null;
        var oldSleeve = fade ? resources["SleeveBrush"] as LinearGradientBrush : null;
        Current = palette;
        IsDark = Current.Dark;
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
        // Keep buttons neutral even when the cover changes the accent and backdrop.
        void ButtonColor(string key, string light, string dark)
        {
            var brush = new SolidColorBrush(Parse(IsDark ? dark : light));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        Application.Current.Resources["ButtonBrush"] = Brushes.Transparent;
        ButtonColor("ButtonHoverBrush", "#DDE1E7", "#484C54");
        ButtonColor("ButtonPressedBrush", "#CDD2DA", "#555B65");
        ButtonColor("SliderTrackBrush", "#351C2433", "#47E4E9F2");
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
        ApplyAccent();
        if (previous != null)
        {
            foreach (var (key, start) in previous)
            {
                if (resources[key] is not SolidColorBrush brush || brush.Color == start) continue;
                var target = brush.Clone();
                Fade(target, SolidColorBrush.ColorProperty, start, target.Color);
                resources[key] = target;
            }
            if (oldSleeve != null && resources["SleeveBrush"] is LinearGradientBrush sleeve)
            {
                var target = sleeve.Clone();
                for (int i = 0; i < Math.Min(oldSleeve.GradientStops.Count, target.GradientStops.Count); i++)
                {
                    var stop = target.GradientStops[i];
                    Fade(stop, GradientStop.ColorProperty, oldSleeve.GradientStops[i].Color, stop.Color);
                }
                resources["SleeveBrush"] = target;
            }
            CoverTransition?.Invoke();
            return;
        }
        foreach (var window in Application.Current.Windows.Cast<System.Windows.Window>()) WindowAppearance.Apply(window);
        Updated?.Invoke();
    }
    private static void Fade(Animatable target, System.Windows.DependencyProperty property, Color from, Color to)
    {
        // Publish the starting colour immediately, even before WPF's next tick.
        target.SetValue(property, from);
        var animation = new ColorAnimation(from, to, FadeDuration)
            { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        animation.Completed += (_, _) =>
        {
            target.SetValue(property, to);
            target.BeginAnimation(property, null);
        };
        target.BeginAnimation(property, animation);
    }
    private static System.Windows.Threading.DispatcherTimer? _missingCover;
    public static void SetCoverAccent(System.Windows.Media.Imaging.BitmapSource? cover, bool enabled)
    {
        _missingCover?.Stop();
        _missingCover = null;
        // Cover is briefly null between two tracks, even on a cache hit.
        if (cover == null && FollowsCover && _artwork.Primary.HasValue)
        {
            var timer = _missingCover = new() { Interval = TimeSpan.FromMilliseconds(350) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (_missingCover != timer) return;
                _missingCover = null;
                UpdateArtwork(default, enabled);
            };
            timer.Start();
            return;
        }
        UpdateArtwork(cover == null ? default : CoverPalette.Sample(cover), enabled);
    }
    private static void UpdateArtwork(ArtworkPalette artwork, bool enabled)
    {
        bool changed = _artwork != artwork;
        _artwork = artwork;
        _coverAccent = enabled ? _artwork.Primary : null;
        if (!FollowsCover) ApplyAccent();
        else if (changed) ApplyPalette(CoverTheme(IsDark), CanAnimate);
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
        if (FollowsCover || _coverAccent is not Color c)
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
