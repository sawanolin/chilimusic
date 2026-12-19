using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChiliMusic;

public static class GlassArtwork
{
    public static ImageBrush Feather { get; }
    public static ImageBrush Detail { get; }
    public static ImageBrush Reflection { get; }

    // One shared set of textures. Only the sleeve underneath them rotates.
    static GlassArtwork()
    {
        const int n = 768;
        var feather = new byte[n*n*4];
        var detail = new byte[n*n*4];
        var reflection = new byte[n*n*4];
        static double Sq(double x) => x*x;
        static double Fade(double t)
        {
            t = Math.Clamp(t, 0, 1);
            return 1 - t*t*(3-2*t);
        }
        for (int y=0; y<n; y++)
        {
            double v = (y+.5)*2/n-1;
            for (int x=0; x<n; x++)
            {
                int i = (y*n+x)*4;
                double u = (x+.5)*2/n-1;
                double r = Math.Sqrt(u*u+v*v);
                if (r >= 1) continue;
                double d = CoverAtmosphere.Dither(x,y);
                feather[i+3] = (byte)(255*Fade((r-.60)/.40)+d);
                detail[i+3] = (byte)(255*Fade((r-.70)/.28)+d);
                // Large, asymmetric softbox reflections and a diffuse shadow.
                // No constant-width rim or solid fill behind the cover.
                double a = .59*u + .807*v, b = .807*u - .59*v;
                double key = Math.Exp(-Sq((a+.71-.54*b*b)/.095)-Sq(b/.46));
                double fill = Math.Exp(-Sq((a+.59)/.30)-Sq(b/.61));
                double bounce = Math.Exp(-Sq((a-.73+.45*b*b)/.15)-Sq((b+.16)/.39));
                double shade = Math.Exp(-Sq((r-.73)/.17)) * Math.Max(0,v+.22);
                double light = .43*key + .10*fill + .24*bounce - .19*shade;
                byte alpha = (byte)(Math.Abs(light)*255+d);
                reflection[i+3] = alpha;
                if (light > 0) reflection[i] = reflection[i+1] = reflection[i+2] = alpha;
            }
        }
        Feather = Texture(feather);
        Detail = Texture(detail);
        Reflection = Texture(reflection);
        static ImageBrush Texture(byte[] pixels)
        {
            var bitmap = BitmapSource.Create(n,n,96,96,PixelFormats.Pbgra32,null,pixels,n*4);
            bitmap.Freeze();
            var brush = new ImageBrush(bitmap);
            brush.Freeze();
            return brush;
        }
    }
}
