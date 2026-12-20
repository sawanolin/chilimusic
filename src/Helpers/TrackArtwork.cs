using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChiliMusic;

// Recycled rows cancel work and clear images when they leave the visual tree.
public sealed class TrackArtwork : Border
{
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Track), typeof(TrackArtwork), new PropertyMetadata(null, (owner, _) => ((TrackArtwork)owner).Refresh()));
    public Track? Track { get => (Track?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    private CancellationTokenSource? _request;
    private readonly CenteredGlyph _fallback = new() { Text = "♪", FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    public TrackArtwork()
    {
        Child = _fallback;
        _fallback.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush"); SetResourceReference(BackgroundProperty, "SubtleBrush");
        Loaded += (_, _) => { if (_request == null) Refresh(); };
        IsVisibleChanged += (_, _) => Refresh();
        Unloaded += (_, _) => { Cancel(); SetResourceReference(BackgroundProperty, "SubtleBrush"); _fallback.Visibility = Visibility.Visible; };
    }
    private void Cancel() { _request?.Cancel(); _request?.Dispose(); _request = null; }
    private async void Refresh()
    {
        Cancel(); SetResourceReference(BackgroundProperty, "SubtleBrush"); _fallback.Visibility = Visibility.Visible;
        if (!IsLoaded || !IsVisible || Track is not Track track || Application.Current is not App { Vm: not null } app) return;
        var request = _request = new(); var token = request.Token;
        try
        {
            ImageSource? artwork;
            if (track.IsLocal) artwork = await app.Vm.Covers.LocalThumbnailAsync(track, token);
            else if (!string.IsNullOrEmpty(track.CoverArt)) artwork = await app.Vm.Covers.GetThumbnailAsync(track.CoverArt, app.Vm.Settings.CoverCacheMb, token, 96);
            else return;
            if (token.IsCancellationRequested || !ReferenceEquals(_request, request) || artwork == null) return;
            var brush = new ImageBrush(artwork) { Stretch = Stretch.UniformToFill }; brush.Freeze(); Background = brush; _fallback.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ApiException or NotSupportedException or System.Net.Http.HttpRequestException or FileFormatException) { }
    }
}
