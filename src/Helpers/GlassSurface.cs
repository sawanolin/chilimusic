using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MouseArgs = System.Windows.Input.MouseEventArgs;

namespace ChiliMusic;

// Paint inside the template, under the content. No adorner or input overlay
// is involved, and the animation clocks run only during the transition.
public sealed class GlassSurface : Border
{
    private RadialGradientBrush? _light;
    private LinearGradientBrush? _ribbon;
    private readonly TranslateTransform _flow = new();
    private Point Relative(Point p) => new(Math.Clamp(p.X/Math.Max(1,ActualWidth),0,1),
        Math.Clamp(p.Y/Math.Max(1,ActualHeight),0,1));

    protected override void OnMouseEnter(MouseArgs e)
    {
        base.OnMouseEnter(e);
        Illuminate(Relative(e.GetPosition(this)));
    }

    internal void Illuminate(Point p)
    {
        if (!IsEnabled || SystemParameters.HighContrast) return;
        _light ??= new RadialGradientBrush { RadiusX=.74, RadiusY=1.1 };
        _light.GradientStops.Clear();
        _light.GradientStops.Add(new(Color.FromArgb(Theme.IsDark ? (byte)53 : (byte)163,255,255,255),0));
        var neutral = TemplatedParent is Button;
        _light.GradientStops.Add(new(neutral ? Color.FromArgb(28,255,255,255) : Color.FromArgb(77,107,220,235),.49));
        _light.GradientStops.Add(new(neutral ? Colors.Transparent : Color.FromArgb(28,153,140,246),1));
        _light.BeginAnimation(Brush.OpacityProperty,null);
        _light.BeginAnimation(RadialGradientBrush.CenterProperty,null);
        _light.BeginAnimation(RadialGradientBrush.GradientOriginProperty,null);
        _light.Center = _light.GradientOrigin = p;
        _light.Opacity=1;
        _ribbon ??= new LinearGradientBrush { StartPoint=new(0,0), EndPoint=new(.63,.18), RelativeTransform=_flow };
        _ribbon.GradientStops.Clear();
        _ribbon.GradientStops.Add(new(Colors.Transparent,0));
        _ribbon.GradientStops.Add(new(Color.FromArgb(Theme.IsDark ? (byte)56 : (byte)125,255,255,255),.42));
        _ribbon.GradientStops.Add(new(Colors.Transparent,1));
        _flow.X=1.5;
        if (SystemParameters.ClientAreaAnimation)
        {
            _light.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)) { FillBehavior=FillBehavior.Stop });
            _flow.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-.85,1.5,TimeSpan.FromMilliseconds(840))
                { EasingFunction=new SineEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
        }
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseArgs e)
    {
        base.OnMouseMove(e);
        if (_light == null || !IsMouseOver || !SystemParameters.ClientAreaAnimation) return;
        var p = Relative(e.GetPosition(this));
        if ((_light.Center-p).LengthSquared < .0004) return;
        _light.Center = p;
        _light.BeginAnimation(RadialGradientBrush.GradientOriginProperty,
            new PointAnimation(p,TimeSpan.FromMilliseconds(125)) { EasingFunction=new QuadraticEase() });
    }

    protected override void OnMouseLeave(MouseArgs e)
    {
        base.OnMouseLeave(e);
        Extinguish();
    }

    internal void Extinguish()
    {
        if (_light == null) return;
        _flow.BeginAnimation(TranslateTransform.XProperty,null);
        double from = _light.Opacity;
        _light.Opacity=0;
        _light.BeginAnimation(Brush.OpacityProperty, SystemParameters.ClientAreaAnimation ?
            new DoubleAnimation(from,0,TimeSpan.FromMilliseconds(210)) { FillBehavior=FillBehavior.Stop } : null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var bounds = new Rect(RenderSize);
        double r = Math.Min(CornerRadius.TopLeft, Math.Min(bounds.Width, bounds.Height) / 2);
        if (TemplatedParent is System.Windows.Controls.Primitives.ButtonBase && !IsMouseOver) return;
        if (_light == null || !IsEnabled) return;
        dc.DrawRoundedRectangle(_light,null,bounds,r,r);
        dc.DrawRoundedRectangle(_ribbon,null,bounds,r,r);
    }
}
