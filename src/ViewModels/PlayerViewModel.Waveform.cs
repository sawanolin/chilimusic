using NAudio.Wave;

namespace ChiliMusic;

public sealed partial class PlayerViewModel
{
    private Track? _waveTrack;
    private Task<int[]>? _waveTask;
    // A single analysis shared by all progress bars. Never resolve a stream URL here.
    internal Task<int[]> PreviewWaveAsync()
    {
        if (Current is not { } song || song.IsNetease) return Task.FromResult(Array.Empty<int>());
        if (_waveTrack==song && _waveTask!=null && !_waveTask.IsCanceled) return _waveTask;
        _waveTrack=song;
        var path=song.IsLocal ? song.LocalPath : Offline.GetPath(song);
        var ct=_playCts.Token;
        return _waveTask=Task.Run(async ()=>{
            if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || !File.Exists(path)) return [];
            try
            {
                await Task.Delay(160,ct);
                return AnalyseWave(path,song.StartOffset,song.EndOffset,ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { return []; } // Unsupported codecs keep time and timed lyrics.
        },ct);
    }
    internal static int[] AnalyseWave(string path,double start,double? end,CancellationToken token)
    {
        using var reader=new MediaFoundationReader(path);
        var format=reader.WaveFormat;
        double length=Math.Min(reader.TotalTime.TotalSeconds,end>start ? end.Value : double.MaxValue)-start;
        if (format.BitsPerSample!=16 || length is <=0 or >1200 || !double.IsFinite(length)) return [];
        if (start>0) reader.CurrentTime=TimeSpan.FromSeconds(start);
        var bins=new int[128];
        var buffer=new byte[format.BlockAlign*8192];
        long samples=(long)(length*format.SampleRate)*format.Channels, offset=0;
        int blocks=0;
        while(offset<samples)
        {
            token.ThrowIfCancellationRequested();
            int n=reader.Read(buffer,0,(int)Math.Min(buffer.Length,(samples-offset)*2));
            if(n<2)break;
            for(int j=0;j<n-1;j+=2,offset++)
            {
                int i=(int)(offset*bins.Length/samples);
                int peak=Math.Abs((int)BitConverter.ToInt16(buffer,j));
                if (peak>bins[i]) bins[i]=peak;
            }
            if(++blocks%16==0) Thread.Sleep(4);
        }
        if(offset<samples*.94)return [];
        int scale=Math.Max(1,bins.Max());
        return bins.Select(v=>(int)Math.Round(v*100d/scale)).ToArray();
    }
}
