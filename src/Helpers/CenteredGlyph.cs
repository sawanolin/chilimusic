using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ChiliMusic;

// Center the ink, including its side bearings and baseline, inside the actual button.
public sealed class CenteredGlyph : System.Windows.Controls.Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(CenteredGlyph),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public CenteredGlyph() { Focusable = false; IsHitTestVisible = false; }
    protected override System.Windows.Size MeasureOverride(System.Windows.Size constraint) => new(FontSize, FontSize);

    // The broad left edge gives a triangle more weight there than at the tip.
    // Shift the mark slightly right to balance its visual weight.
    internal const double PlayShift = .105;

    protected override void OnRender(DrawingContext drawing)
    {
        if (string.IsNullOrEmpty(Text)) return;
        // Use a solid transport mark on every Windows icon font version.
        Geometry ink;
        if (Text is "\uE768" or "\uE769")
        {
            ink = Geometry.Parse(Text == "\uE768"
                ? "M 0,1 Q 0,-.45 1.25,.25 L 11,6 Q 12,6.6 11,7.2 L 1.25,12.95 Q 0,13.65 0,12.2 Z"
                : "M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z").Clone();
            ink.Transform = new ScaleTransform(FontSize / 16, FontSize / 16);
        }
        else
        {
            var label = new FormattedText(Text, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            ink = label.BuildGeometry(new Point());
        }
        var bounds = ink.Bounds;
        if (bounds.IsEmpty) return;
        double opticalX = Text == "\uE768" ? bounds.Width * PlayShift : 0;
        drawing.PushTransform(new TranslateTransform((ActualWidth - bounds.Width) / 2 - bounds.X + opticalX,
                                                     (ActualHeight - bounds.Height) / 2 - bounds.Y));
        drawing.DrawGeometry(Foreground, null, ink);
        drawing.Pop();
    }
}
