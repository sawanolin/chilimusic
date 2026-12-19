using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace ChiliMusic;

// Composite first, then dither: low-alpha gradients otherwise show opacity steps.
public sealed class CoverAtmosphere : FrameworkElement
{
    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.Register(nameof(Artwork), typeof(ImageSource), typeof(CoverAtmosphere), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, Changed));
    public ImageSource? Artwork { get => (ImageSource?)GetValue(ArtworkProperty); set => SetValue(ArtworkProperty, value); }
    public static readonly DependencyProperty FallbackArtworkProperty = DependencyProperty.Register(nameof(FallbackArtwork), typeof(ImageSource), typeof(CoverAtmosphere), new FrameworkPropertyMetadata(null, Changed));
    public ImageSource? FallbackArtwork { get => (ImageSource?)GetValue(FallbackArtworkProperty); set => SetValue(FallbackArtworkProperty, value); }
    public static readonly DependencyProperty FullWindowProperty = DependencyProperty.Register(nameof(FullWindow), typeof(bool), typeof(CoverAtmosphere), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (owner, _) => ((CoverAtmosphere)owner).Refresh()));
    public bool FullWindow { get => (bool)GetValue(FullWindowProperty); set => SetValue(FullWindowProperty, value); }
    private static readonly DependencyPropertyKey HasColorPropertyKey = DependencyProperty.RegisterReadOnly(nameof(HasColor), typeof(bool), typeof(CoverAtmosphere), new PropertyMetadata(false));
    public static readonly DependencyProperty HasColorProperty = HasColorPropertyKey.DependencyProperty;
    public bool HasColor => (bool)GetValue(HasColorProperty);
    private ArtworkPalette _palette;
    private BitmapSource? _image;
    private int _transparency;
    internal int Transparency
    {
        get => _transparency;
        set { if (_transparency != value) { _transparency = value; Refresh(); } }
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Refresh();
    }
    public CoverAtmosphere()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => { Theme.Updated += Refresh; Refresh(); };
        Unloaded += (_, _) => Theme.Updated -= Refresh;
    }
    private void Refresh() { _image = null; InvalidateVisual(); }
    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var view = (CoverAtmosphere)owner;
        if (e.Property == FallbackArtworkProperty && view.Artwork != null) return;
        view._palette = (view.Artwork ?? view.FallbackArtwork) is BitmapSource bitmap ? CoverPalette.Sample(bitmap) : default;
        view.SetValue(HasColorPropertyKey, view._palette.Primary.HasValue);
        view.Refresh();
    }
    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var bounds = new Rect(RenderSize);
        var backgroundBrush = TryFindResource("BackgroundBrush") as SolidColorBrush ?? Brushes.White;
        if (SystemParameters.HighContrast) { drawing.DrawRectangle(backgroundBrush, null, bounds); return; }
        if (!_palette.Primary.HasValue && !FullWindow) return;
        Color first = _palette.Primary ?? Color.FromRgb(86, 198, 187);
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        if (_image == null || _image.PixelWidth != width || _image.PixelHeight != height || _image.DpiX != dpi.PixelsPerInchX || _image.DpiY != dpi.PixelsPerInchY)
        {
            var background = backgroundBrush.Color;
            CoverPalette.ToHsl(first, out double hue, out double saturation, out _);
            first = CoverPalette.FromHsl(hue, Math.Clamp(saturation, .36, .79), Theme.IsDark ? .45 : .57);
            var second = _palette.Secondary ?? (_palette.Primary.HasValue ? CoverPalette.FromHsl((hue + .14) % 1, .53, .52) : Color.FromRgb(144, 144, 242));
            // Quantize once in premultiplied space. A translucent gradient applied after
            // quantization can turn a smooth ramp into a few broad, visible bands.
            byte alpha = (byte)Math.Round(255 * (1 - Transparency * .01));
            double coverage = alpha / 255d;
            var pixels = new byte[width * height * 4];
            bool fullWindow = FullWindow;
            double opacity = Theme.IsDark ? (fullWindow ? .22 : .38) : (fullWindow ? .20 : .22);
            double primaryRadius = fullWindow ? 1.05 : .9;
            double secondaryRadius = fullWindow ? .87 : .7;
            double verticalRadius = fullWindow ? 1.4 : .95;
            double fadeRange = fullWindow ? .50 : .35;
            var columns = new (double Primary, double Secondary)[width];
            for (int x = 0; x < width; x++)
            {
                double px = (x + .5) / width;
                columns[x] = (SquaredDistance(px, .18, primaryRadius), SquaredDistance(px, .95, secondaryRadius));
            }
            for (int y = 0; y < height; y++)
            {
                double py = (y + .5) / height;
                double fade = Math.Clamp((1 - py) / fadeRange, 0, 1);
                fade = fade * fade * (3 - 2 * fade);
                if (fullWindow) fade = .4 + .6 * fade;
                double strength = opacity * fade;
                double primaryY = SquaredDistance(py, .10, verticalRadius);
                double secondaryY = SquaredDistance(py, .25, verticalRadius);
                for (int x = 0; x < width; x++)
                {
                    var column = columns[x];
                    double a = Glow(column.Primary + primaryY) * strength;
                    double r = background.R + (first.R - background.R) * a;
                    double g = background.G + (first.G - background.G) * a;
                    double b = background.B + (first.B - background.B) * a;
                    a = Glow(column.Secondary + secondaryY) * strength * .68;
                    r += (second.R - r) * a; g += (second.G - g) * a; b += (second.B - b) * a;
                    // Stable sub-level noise avoids both bands and animated shimmer.
                    uint hash = unchecked((uint)x * 747796405u + (uint)y * 2891336453u);
                    hash = unchecked(((hash >> (int)((hash >> 28) + 4)) ^ hash) * 277803737u);
                    double noise = ((hash >> 22) & 1023) / 1024d - .5;
                    int index = (y * width + x) * 4;
                    pixels[index] = Quantize(b * coverage, noise);
                    pixels[index + 1] = Quantize(g * coverage, noise);
                    pixels[index + 2] = Quantize(r * coverage, noise);
                    pixels[index + 3] = alpha;
                }
            }
            _image = BitmapSource.Create(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32, null, pixels, width * 4);
            _image.Freeze();
        }
        drawing.DrawImage(_image, bounds);
    }
    private static double SquaredDistance(double point, double center, double radius)
    {
        double distance = (point - center) / radius;
        return distance * distance;
    }
    private static double Glow(double squaredDistance)
    {
        double t = Math.Max(0, 1 - squaredDistance);
        return t * t * t;
    }
    private static byte Quantize(double value, double noise) => (byte)Math.Clamp(Math.Floor(value + noise + .5), 0, 255);
}
