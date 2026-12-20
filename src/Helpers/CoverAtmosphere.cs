using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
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
    public bool IsStage { get; set; }
    private StagePalette? _target;
    private StagePalette _origin;
    private ImageBrush? _transition;
    private readonly DispatcherTimer _sampleDelay = new() { Interval = TimeSpan.FromMilliseconds(320) };
    internal string[]? StageColors => _target?.Web;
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
        Loaded += (_, _) => { Theme.Updated += Refresh; Theme.CoverTransition += ChangeCover; Refresh(); };
        Unloaded += (_, _) => { Theme.Updated -= Refresh; Theme.CoverTransition -= ChangeCover; _sampleDelay.Stop(); };
        _sampleDelay.Tick += (_, _) => { _sampleDelay.Stop(); Sample(); };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsStage || IsVisible) return;
            _sampleDelay.Stop();
            Sample(); // release both full-size layers when the wall closes
        };
    }
    private DispatcherTimer? _resizeDelay;
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_image == null) return;
        if (_resizeDelay == null)
        {
            _resizeDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            _resizeDelay.Tick += (_, _) => { _resizeDelay.Stop(); InvalidateVisual(); };
        }
        _resizeDelay.Stop();
        _resizeDelay.Start();
    }
    private int _revision;
    private bool _fadePending;
    private void ChangeCover()
    {
        // The wall already transitions its own artwork on the delayed sample.
        if (IsStage && Theme.GradientStrength > 0) return;
        if (!IsVisible || _image == null || Theme.GradientStrength == 0) { Refresh(); return; }
        _fadePending = true;
        InvalidateVisual();
    }
    private void Refresh()
    {
        _revision++;
        _fadePending = false;
        _image = _underlay = null;
        _transition = null;
        InvalidateVisual();
    }
    private static void Changed(DependencyObject owner, DependencyPropertyChangedEventArgs e)
    {
        var view = (CoverAtmosphere)owner;
        if (e.Property == FallbackArtworkProperty && view.Artwork != null) return;
        view._sampleDelay.Stop();
        // The player clears Cover while looking up the next track. Avoid an
        // intervening flash of the default theme on a cache hit.
        view._revision++;
        if (view.IsStage && view.IsVisible && view._image != null)
        {
            view._sampleDelay.Interval = TimeSpan.FromMilliseconds(view.Artwork == null ? 320 : 135);
            view._sampleDelay.Start();
        }
        else view.Sample();
    }
    private bool _hasArt;
    private void Sample()
    {
        _hasArt = (Artwork ?? FallbackArtwork) != null;
        _palette = (Artwork ?? FallbackArtwork) is BitmapSource bitmap ? CoverPalette.Sample(bitmap) : default;
        SetValue(HasColorPropertyKey, _palette.Primary.HasValue);
        // The playback palette drives these layers. A transient null cover or a
        // different album opened in the library must not discard a running fade.
        if (Theme.FollowsCover && !IsStage) return;
        if (IsStage && IsVisible && _image != null && !SystemParameters.HighContrast)
            UpdateStageAsync();
        else Refresh();
    }
    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var bounds = new Rect(RenderSize);
        var backgroundBrush = TryFindResource("BackgroundBrush") as SolidColorBrush ?? Brushes.White;
        if (SystemParameters.HighContrast)
        {
            if (IsStage) _target = new(backgroundBrush.Color, backgroundBrush.Color, backgroundBrush.Color, backgroundBrush.Color);
            drawing.DrawRectangle(backgroundBrush, null, bounds);
            return;
        }
        if (Theme.GradientStrength == 0)
        {
            if (IsStage) _target = new(backgroundBrush.Color, backgroundBrush.Color, backgroundBrush.Color, backgroundBrush.Color);
            if (FullWindow)
            {
                drawing.PushOpacity(1 - Transparency * .01);
                drawing.DrawRectangle(backgroundBrush, null, bounds);
                drawing.Pop();
            }
            return;
        }
        var palette = Theme.FollowsCover ? Theme.PlayingPalette : _palette;
        if (!palette.Primary.HasValue && !FullWindow && !Theme.FollowsCover) return;
        Color first = palette.Primary ?? (Theme.FollowsCover ? Color.FromRgb(81, 131, 170) : Color.FromRgb(86, 198, 187));
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        // Stretch the cached frame during interactive resizing. Regenerate it
        // at native device resolution only once the dimensions settle.
        if (_resizeDelay?.IsEnabled == true && _image != null)
        {
            width = _image.PixelWidth;
            height = _image.PixelHeight;
        }
        var background = Theme.FollowsCover ? Theme.TargetBackground : backgroundBrush.Color;
        if (IsStage)
        {
            DrawStage(drawing, bounds, dpi, width, height, background);
            return;
        }
        if (_fadePending || _image == null || _image.PixelWidth != width || _image.PixelHeight != height || Math.Abs(_image.DpiX - dpi.PixelsPerInchX) > .01 || Math.Abs(_image.DpiY - dpi.PixelsPerInchY) > .01)
        {
            CoverPalette.ToHsl(first, out double hue, out double saturation, out _);
            first = CoverPalette.FromHsl(hue, Math.Clamp(saturation, .36, .79), Theme.IsDark ? .45 : .57);
            var second = palette.Secondary ?? (palette.Primary.HasValue ? CoverPalette.FromHsl((hue + .14) % 1, .53, .52) : Color.FromRgb(144, 144, 242));
            // Quantize once in premultiplied space. A translucent gradient applied after
            // quantization can turn a smooth ramp into a few broad, visible bands.
            // Crossfade opaque frames, then apply the glass transparency once.
            byte alpha = Theme.FollowsCover ? (byte)255 : (byte)Math.Round(255 * (1 - Transparency * .01));
            double coverage = alpha / 255d;
            using var buffer = new GradientBuffer(width, height);
            var pixels = buffer.Pixels;
            bool fullWindow = FullWindow;
            double opacity = Theme.IsDark ? (fullWindow ? .22 : .38) : (fullWindow ? .20 : .22);
            opacity *= Theme.GradientScale;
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
            Parallel.For(0, height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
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
                    double noise = GradientNoise(x,y,1.6);
                    int index = (y * width + x) * 4;
                    pixels[index] = Quantize(b * coverage, noise, alpha);
                    pixels[index + 1] = Quantize(g * coverage, noise, alpha);
                    pixels[index + 2] = Quantize(r * coverage, noise, alpha);
                    pixels[index + 3] = alpha;
                }
            });
            var frame = buffer.Freeze(dpi);
            if (_fadePending && _image != null)
                StartFade(VisibleFrame(_image), frame);
            else
            {
                _transition = null;
                _underlay = null;
            }
            _fadePending = false;
            _image = frame;
        }
        if (Theme.FollowsCover) DrawComposite(drawing, bounds);
        else drawing.DrawImage(_image, bounds);
    }
    private BitmapSource VisibleFrame(BitmapSource current)
    {
        if (_transition == null || _underlay == null) return current;
        // Flatten only when a second change interrupts a fade. This keeps the
        // number of live layers bounded even during repeated skips.
        var visual = new DrawingVisual();
        var bounds = new Rect(0, 0, current.Width, current.Height);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(_underlay, bounds);
            dc.PushOpacity(_transition.Opacity);
            dc.DrawImage(current, bounds);
            dc.Pop();
        }
        var snapshot = new RenderTargetBitmap(current.PixelWidth, current.PixelHeight,
            current.DpiX, current.DpiY, PixelFormats.Pbgra32);
        snapshot.Render(visual);
        snapshot.Freeze();
        return snapshot;
    }
    private async void UpdateStageAsync()
    {
        var baseColor = Theme.FollowsCover ? Theme.TargetBackground :
            (TryFindResource("BackgroundBrush") as SolidColorBrush ?? Brushes.White).Color;
        var next = StagePalette.Create(_palette, baseColor, _hasArt);
        if (_target == next || _image == null) return;
        var previous = _image;
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = previous.PixelWidth, height = previous.PixelHeight;
        int revision = ++_revision;
        var frame = await Task.Run(() => next.Render(width, height, dpi));
        if (revision != _revision || _image != previous) return;
        var start = _target!.Value;
        if (_transition != null)
        {
            // Continue from the visible mix on an interrupted fade. Never keep
            // an ever-growing chain of nested full-window bitmap layers.
            start = StagePalette.Blend(_origin, start, _transition.Opacity);
            previous = start.Render(width, height, dpi);
        }
        _image = frame;
        _target = next;
        _transition = null;
        if (IsVisible && Theme.CanAnimate)
        {
            _origin = start;
            StartFade(previous, frame);
        }
        InvalidateVisual();
    }
    private void StartFade(BitmapSource previous, BitmapSource frame)
    {
        _underlay = previous;
        var overlay = _transition = new ImageBrush(frame) { Opacity = 0 };
        var fade = new DoubleAnimation(0, 1, Theme.FadeDuration)
            { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) =>
        {
            if (_transition != overlay) return;
            _transition = null;
            _underlay = null;
            InvalidateVisual();
        };
        overlay.BeginAnimation(Brush.OpacityProperty, fade);
    }

    private void DrawStage(DrawingContext drawing, Rect bounds, DpiScale dpi, int width, int height, Color background)
    {
        if (_image == null || _image.PixelWidth != width || _image.PixelHeight != height)
        {
            _transition = null;
            _target = StagePalette.Create(_palette, background, _hasArt);
            _image = _target.Value.Render(width, height, dpi);
        }
        DrawComposite(drawing, bounds);
    }
    private void DrawComposite(DrawingContext drawing, Rect bounds)
    {
        // Apply window transparency once to the composite, never to each layer.
        drawing.PushOpacity(1 - Transparency * .01);
        if (_transition != null)
        {
            drawing.DrawImage(_underlay, bounds);
            drawing.DrawRectangle(_transition, null, bounds);
        }
        else { _underlay = null; drawing.DrawImage(_image, bounds); }
        drawing.Pop();
    }
    private BitmapSource? _underlay;
    // Stable triangular dither survives the second rounding step when Windows
    // composites a translucent window. Share the sample across RGB to keep it neutral.
    internal static double GradientNoise(int x, int y, double strength)
    {
        uint hash = PixelHash(x,y);
        return (((hash >> 22) + ((hash >> 12) & 1023)) / 1023d - 1) * strength;
    }
    internal static double Dither(int x, int y) => (PixelHash(x,y) >> 22) / 1024d;
    private static uint PixelHash(int x, int y)
    {
        uint hash = unchecked((uint)x * 747796405u + (uint)y * 2891336453u);
        hash = unchecked(((hash >> (int)((hash >> 28) + 4)) ^ hash) * 277803737u);
        return hash;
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
    internal static byte Quantize(double value, double noise, byte alpha = 255) =>
        (byte)Math.Clamp(value + noise + .5, 0, alpha);
}

// BitmapSource.Create copies the frame. Reuse the staging array instead of
// allocating a second multi-megabyte array on every resize or track change.
internal sealed class GradientBuffer(int width, int height) : IDisposable
{
    internal byte[] Pixels { get; } = System.Buffers.ArrayPool<byte>.Shared.Rent(checked(width * height * 4));
    internal BitmapSource Freeze(DpiScale dpi)
    {
        var image = BitmapSource.Create(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32, null, Pixels, width * 4);
        image.Freeze();
        return image;
    }
    public void Dispose() => System.Buffers.ArrayPool<byte>.Shared.Return(Pixels);
}
