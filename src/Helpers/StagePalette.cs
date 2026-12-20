using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChiliMusic;

// These four colours also travel with the wall state. The phone never has to
// download or decode a full-size cover to match the desktop.
internal readonly record struct StagePalette(Color Base, Color Top, Color Light, Color Low)
{
    internal string[] Web => [Hex(Base), Hex(Top), Hex(Light), Hex(Low)];
    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    internal static StagePalette Create(ArtworkPalette sample, Color background, bool hasArt)
    {
        bool dark = Theme.IsDark;
        if (SystemParameters.HighContrast) return new(background, background, background, background);
        // Distinguish a monochrome sleeve from a track with no cover.
        Color source = sample.Primary ?? (hasArt ? Colors.Gray : background);
        Color other = sample.Secondary ?? source;
        Color Tone(Color color, double level, double intensity)
        {
            CoverPalette.ToHsl(color, out var hue, out var saturation, out _);
            var tint = CoverPalette.FromHsl(hue, Math.Min(.86, saturation * .87 + (saturation > 0 ? .14 : 0)), .5);
            // Hold perceived brightness steady even for saturated yellow and blue.
            double luma = .213*tint.R + .715*tint.G + .072*tint.B;
            byte Channel(byte c) => (byte)Math.Clamp(Math.Round(level + (c-luma)*intensity), 0, 255);
            return Color.FromRgb(Channel(tint.R), Channel(tint.G), Channel(tint.B));
        }
        StagePalette normal = dark
            ? new(Tone(source, 19, .13), Tone(source, 47, .39), Tone(other, 63, .38), Tone(other, 27, .21))
            : new(Tone(source, 250, .09), Tone(source, 214, .42), Tone(other, 238, .33), Tone(other, 224, .31));
        return Blend(new(background, background, background, background), normal, Theme.GradientScale);
    }

    internal static StagePalette Blend(StagePalette a, StagePalette b, double t)
    {
        byte Mix(byte x, byte y) => (byte)Math.Clamp(Math.Round(x + (y-x)*t), 0, 255);
        Color Lerp(Color x, Color y) => Color.FromRgb(Mix(x.R,y.R), Mix(x.G,y.G), Mix(x.B,y.B));
        return new(Lerp(a.Base,b.Base), Lerp(a.Top,b.Top), Lerp(a.Light,b.Light), Lerp(a.Low,b.Low));
    }

    internal BitmapSource Render(int width, int height, DpiScale dpi)
    {
        using var buffer = new GradientBuffer(width, height);
        var pixels = buffer.Pixels;
        var columns = new (double Top, double Light, double Low)[width];
        static double Sq(double x) => x*x;
        static double Falloff(double x) { var t = Math.Max(0, 1-x); return t*t*t; }
        for (int x=0; x<width; x++)
        {
            double u=(x+.5)/width;
            columns[x]=(Sq((u-.52)/.98), Sq((u-.82)/.59), Sq((u-.30)/.86));
        }
        var (baseColor, top, light, low) = this;
        Parallel.For(0, height, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
        {
            double v=(y+.5)/height;
            double a=Sq((v-.17)/1.22), b=Sq((v-.36)/.78), c=Sq((v-1.06)/.91);
            for (int x=0; x<width; x++)
            {
                var column=columns[x];
                double l=Falloff(column.Light+b), k=Falloff(column.Low+c)*(1-l);
                double t=Falloff(column.Top+a)*(1-l-k), rest=1-l-k-t;
                double noise=CoverAtmosphere.GradientNoise(x,y,2.6);
                int i=(y*width+x)*4;
                pixels[i]=CoverAtmosphere.Quantize(baseColor.B*rest + top.B*t + light.B*l + low.B*k, noise);
                pixels[i+1]=CoverAtmosphere.Quantize(baseColor.G*rest + top.G*t + light.G*l + low.G*k, noise);
                pixels[i+2]=CoverAtmosphere.Quantize(baseColor.R*rest + top.R*t + light.R*l + low.R*k, noise);
                pixels[i+3]=255;
            }
        });
        return buffer.Freeze(dpi);
    }
}
