using System.Windows;
using System.Windows.Input;
using BlurEditor.Services;

namespace BlurEditor;

/// <summary>MediaElement control: play/pause, seeking, the tick timer, transport buttons and the seek slider.</summary>
public partial class MainWindow
{
    private const string PlayGlyph = "";
    private const string PauseGlyph = "";

    private bool _scrubbing;
    private bool _resumeAfterScrub;
    private bool _syncingSlider;

    private void PlaybackTick()
    {
        if (VideoEditor.IsPlaying && !_scrubbing) UpdatePlayhead(VideoEditor.Position);
        PlayButton.Content = VideoEditor.IsPlaying ? PauseGlyph : PlayGlyph;
    }

    private void OnPlaybackEnded()
    {
        PlayButton.Content = PlayGlyph;
        UpdatePlayhead(_session.Video?.Duration ?? TimeSpan.Zero);
    }

    private void OnPreviewOpened()
    {
        VideoEditor.HideBusy();
        StatusText.Text = "Drag on the video to add a blur";
        UpdatePlayhead(TimeSpan.Zero);
    }

    private void VideoEditor_MediaFailed(object? sender, ExceptionRoutedEventArgs e) =>
        _ = HandlePreviewFailureAsync(e.ErrorException.ToString());

    /// <summary>Shared by MediaFailed and the open watchdog: try the compatibility proxy once, then show an inline error.</summary>
    private async Task HandlePreviewFailureAsync(string details)
    {
        if (_proxyAttempted || _session.Video is null || _proxyService is null)
        {
            VideoEditor.HideBusy();
            ShowError("Preview could not play this video", "The export backend recognizes the file, but Windows playback and the compatibility preview both failed.", details);
            return;
        }
        _proxyAttempted = true;
        VideoEditor.ShowBusy("Preparing a compatible preview…");
        StatusText.Text = "Creating a local preview proxy…";
        try
        {
            var proxy = await _proxyService.CreateAsync(_session.Video.Path, _openCancellation?.Token ?? CancellationToken.None);
            VideoEditor.LoadMedia(proxy);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            VideoEditor.HideBusy();
            ShowError("Preview could not be prepared", "FFmpeg could read the source but could not create a Windows-compatible local preview.", exception.ToString());
        }
    }

    // ---------------------------------------------------------------- transport

    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayback();
    private void SeekBack_Click(object sender, RoutedEventArgs e) => SeekBy(TimeSpan.FromSeconds(-1));
    private void SeekForward_Click(object sender, RoutedEventArgs e) => SeekBy(TimeSpan.FromSeconds(1));
    private void SeekStart_Click(object sender, RoutedEventArgs e) => SeekTo(TimeSpan.Zero);
    private void SeekEnd_Click(object sender, RoutedEventArgs e) { if (_session.Video is not null) SeekTo(_session.Video.Duration); }

    private void TogglePlayback()
    {
        if (!_session.HasVideo) return;
        VideoEditor.TogglePlayback();
        PlayButton.Content = VideoEditor.IsPlaying ? PauseGlyph : PlayGlyph;
    }

    private void SeekBy(TimeSpan delta)
    {
        if (_session.Video is null || !VideoEditor.IsMediaOpened) return;
        SeekTo(VideoEditor.Position + delta);
    }

    private void SeekTo(TimeSpan target)
    {
        if (_session.Video is null || !VideoEditor.IsMediaOpened) return;
        target = Clamp(target, TimeSpan.Zero, _session.Video.Duration);
        VideoEditor.Position = target;
        UpdatePlayhead(target);
    }

    private void Timeline_SeekRequested(object? sender, TimeSpan time) => SeekTo(time);

    // ---------------------------------------------------------------- seek slider

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _scrubbing = true;
        _resumeAfterScrub = VideoEditor.IsPlaying;
        VideoEditor.Pause();
    }

    private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_scrubbing) return;
        VideoEditor.Position = TimeSpan.FromSeconds(SeekSlider.Value);
        _scrubbing = false;
        if (_resumeAfterScrub) VideoEditor.Play();
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSlider || !_scrubbing) return;
        var value = TimeSpan.FromSeconds(e.NewValue);
        VideoEditor.Position = value;
        UpdatePlayhead(value, updateSlider: false);
    }

    private void SeekSlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SeekBy(TimeSpan.FromSeconds(e.Delta > 0 ? .1 : -.1));
        e.Handled = true;
    }

    // ---------------------------------------------------------------- playhead

    private void UpdatePlayhead(TimeSpan value, bool updateSlider = true)
    {
        if (_session.Video is null) return;
        value = Clamp(value, TimeSpan.Zero, _session.Video.Duration);
        _session.CurrentTime = value;
        VideoEditor.SetPlayhead(value);
        Timeline.Position = value;
        CurrentTimeText.Text = Timecode.Format(value);
        if (!updateSlider) return;
        _syncingSlider = true;
        SeekSlider.Value = value.TotalSeconds;
        _syncingSlider = false;
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;
}
