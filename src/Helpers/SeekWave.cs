using System.Windows;
using System.Windows.Media;

namespace ChiliMusic;

internal sealed class SeekWave : FrameworkElement
{
    private int[] _bins=[];
    private double _fraction;
    internal void Set(int[] bins,double fraction)
    {
        _bins=bins; _fraction=fraction;
        Height=bins.Length>0 ? 33 : 0;
        Width=bins.Length>0 ? 256 : 0;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        for(int i=0;i<_bins.Length;i++)
        {
            double h=Math.Max(1,ActualHeight*_bins[i]/100);
            dc.DrawRectangle(i<_bins.Length*_fraction ? Brushes.PaleTurquoise : Brushes.SlateGray,
                null,new Rect(i*2,(ActualHeight-h)/2,1.4,h));
        }
    }
}
