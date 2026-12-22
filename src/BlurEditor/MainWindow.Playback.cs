using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Globalization;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;

namespace BlurEditor;

/// <summary>MediaElement control: play/pause, seeking, the tick timer, transport buttons and the seek slider.</summary>
public partial class MainWindow
{
    private const string PlayGlyph = "";
    private const string PauseGlyph = "";
    private static readonly TimeSpan WheelSeekStep = TimeSpan.FromSeconds(0.1);

    private bool _scrubbing;
    private bool _resumeAfterScrub;
    private bool _syncingSlider;
    private TimeSpan? _pendingSeek;

    private void PlaybackTick()
    {
        FlushPendingSeek();
        if (VideoEditor.IsPlaying && !_scrubbing) UpdatePlayhead(SkipRemovedDuringPlayback(VideoEditor.Position));
        SyncPlayButton();
    }

    /// <summary>Glyph and accessible name follow the real playback state (the button shows the action it will perform).</summary>
    private void SyncPlayButton()
    {
        var playing = VideoEditor.IsPlaying;
        var glyph = playing ? PauseGlyph : PlayGlyph;
        if (PlayButton.Content as string == glyph) return;
        PlayButton.Content = glyph;
        AutomationProperties.SetName(PlayButton, playing ? "Pause" : "Play");
    }

    private void OnPlaybackEnded()
    {
        SyncPlayButton();
        UpdatePlayhead(_session.Video?.Duration ?? TimeSpan.Zero);
    }

    private void OnPreviewOpened()
    {
        VideoEditor.HideBusy();
        SetStatus("Drag on the video to add a blur");
        UpdatePlayhead(TimeSpan.Zero);
    }

    private void VideoEditor_MediaFailed(object? sender, string details) => _ = HandlePreviewFailureAsync(details);

    /// <summary>Shared by MediaFailed and the open watchdog: try the compatibility proxy once, then show an inline error.</summary>
    private Task HandlePreviewFailureAsync(string details)
    {
        if (_closing || _openingVideo || _proxyInProgress) return Task.CompletedTask;
        if (_proxyAttempted || _session.Video is null || _proxyService is null || _openCancellation is null)
        {
            VideoEditor.HideBusy();
            ShowError("Preview could not play this video", "The export backend recognizes the file, but Windows playback and the compatibility preview both failed.", details);
            return Task.CompletedTask;
        }
        AppLogger.Info($"Converting the video for the preview. {details}");
        return PreparePreviewProxyAsync(_session.Video, _proxyService, _openCancellation);
    }

    private async Task PreparePreviewProxyAsync(VideoMetadata video, PreviewProxyService service, CancellationTokenSource request)
    {
        _proxyAttempted = true;
        var token = request.Token;
        const string preparing = "Preparing a compatible preview…";
        VideoEditor.ShowBusy(preparing);
        SetStatus("Creating a local preview proxy…");
        _proxyInProgress = true;
        var progress = new Progress<double>(fraction =>
        {
            if (_proxyInProgress && ReferenceEquals(request, _openCancellation)) VideoEditor.ShowBusy($"{preparing} {(int)(fraction * 100)}%");
        });
        try
        {
            var proxy = await service.CreateAsync(video, progress, token);
            token.ThrowIfCancellationRequested();
            if (_closing || !ReferenceEquals(request, _openCancellation)) return;
            _proxyInProgress = false;
            VideoEditor.LoadCopy(proxy);
            _ = WatchPreviewOpenAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (_closing || !ReferenceEquals(request, _openCancellation)) return;
            VideoEditor.HideBusy();
            ShowError("Preview could not be prepared", "FFmpeg could read the source but could not create a Windows-compatible local preview.", exception.ToString());
        }
        finally
        {
            if (ReferenceEquals(request, _openCancellation)) _proxyInProgress = false;
        }
    }

    // ---------------------------------------------------------------- transport

    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayback();
    private void SeekBack_Click(object sender, RoutedEventArgs e) => SeekBy(-SeekStep(Keyboard.Modifiers));
    private void SeekForward_Click(object sender, RoutedEventArgs e) => SeekBy(SeekStep(Keyboard.Modifiers));
    private void StepBackFrame_Click(object sender, RoutedEventArgs e) => SeekBy(-FrameStep());
    private void StepForwardFrame_Click(object sender, RoutedEventArgs e) => SeekBy(FrameStep());
    private void SeekStart_Click(object sender, RoutedEventArgs e) => SeekTo(TimeSpan.Zero);
    private void SeekEnd_Click(object sender, RoutedEventArgs e) { if (_session.Video is not null) SeekTo(_session.Video.Duration); }

    private void TogglePlayback()
    {
        if (!_session.HasVideo) return;
        if (_scrubbing) { _resumeAfterScrub = !_resumeAfterScrub; return; }
        RewindIfPastClipEnd();
        VideoEditor.TogglePlayback();
        // The player stops up to a frame away from the position it reports. Seek to that position, so that the picture,
        // the playhead and whatever is edited next all mean the same frame.
        if (!VideoEditor.IsPlaying) SeekTo(SkipRemovedDuringPlayback(VideoEditor.Position));
        SyncPlayButton();
    }

    private void SeekBy(TimeSpan delta)
    {
        if (_session.Video is null || !VideoEditor.IsMediaOpened) return;
        // Use the requested playhead, since MediaElement can still report an older position during a seek.
        SeekTo(_session.CurrentTime + delta);
    }

    private TimeSpan SeekStep(ModifierKeys modifiers) => modifiers.HasFlag(ModifierKeys.Control)
        ? FrameStep()
        : TimeSpan.FromSeconds(modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1);

    /// <summary>One frame at the probed average rate (30 fps when unknown); shared by Ctrl+Arrow and the frame-step buttons.</summary>
    private TimeSpan FrameStep() => _session.Video?.FrameDuration ?? TimeSpan.Zero;

    private void SeekTo(TimeSpan target)
    {
        if (_session.Video is null || !VideoEditor.IsMediaOpened) return;
        target = target.Clamp(TimeSpan.Zero, _session.Video.Duration);
        if (_scrubbing) _pendingSeek = target;
        else { _pendingSeek = null; VideoEditor.Position = target; }
        UpdatePlayhead(target);
    }

    private void Timeline_SeekRequested(object? sender, TimeSpan time) => SeekTo(time);
    private void Timeline_ScrubStarted(object? sender, EventArgs e) => BeginScrub();
    private void Timeline_ScrubCompleted(object? sender, EventArgs e) => FinishScrub();

    private void FlushPendingSeek()
    {
        if (_pendingSeek is not { } target) return;
        _pendingSeek = null;
        VideoEditor.Position = target;
    }

    private void PlaybackSpeed_Click(object sender, RoutedEventArgs e)
    {
        PlaybackSpeedButton.ContextMenu.PlacementTarget = PlaybackSpeedButton;
        PlaybackSpeedButton.ContextMenu.Placement = PlacementMode.Top;
        PlaybackSpeedButton.ContextMenu.IsOpen = true;
    }

    private void PlaybackSpeedItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || !double.TryParse(item.Tag as string, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var speed)) return;
        VideoEditor.PlaybackSpeed = speed;
        PlaybackSpeedButton.Content = item.Header;
        foreach (var option in PlaybackSpeedButton.ContextMenu.Items.OfType<MenuItem>())
            option.IsChecked = ReferenceEquals(option, item);
        SetStatus(speed == 1 ? "Preview speed 1×" : $"Preview speed {item.Header} · audio may be unavailable away from 1×");
    }

    // ---------------------------------------------------------------- seek slider

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        SeekSlider.Focus();
        BeginScrub();
    }

    private void BeginScrub()
    {
        if (_scrubbing || !VideoEditor.IsMediaOpened) return;
        _scrubbing = true;
        _resumeAfterScrub = VideoEditor.IsPlaying;
        VideoEditor.Pause();
        SyncPlayButton();
    }

    private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => FinishScrub();

    /// <summary>A popup or Alt+Tab can take the thumb's capture mid-drag; end the scrub there instead of leaving it stuck.</summary>
    private void SeekSlider_LostMouseCapture(object sender, MouseEventArgs e) => FinishScrub();

    private void FinishScrub()
    {
        if (!_scrubbing) return;
        // Flush the last requested position before resuming, including capture-loss paths.
        FlushPendingSeek();
        _scrubbing = false;
        if (_resumeAfterScrub) VideoEditor.Play();
        _resumeAfterScrub = false;
        SyncPlayButton();
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingSlider) return;
        SeekTo(TimeSpan.FromSeconds(e.NewValue));
    }

    private void SeekSlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SeekBy(e.Delta > 0 ? WheelSeekStep : -WheelSeekStep);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- playhead

    private void UpdatePlayhead(TimeSpan value, bool updateSlider = true)
    {
        if (_session.Video is null) return;
        value = value.Clamp(TimeSpan.Zero, _session.Video.Duration);
        _session.CurrentTime = value;
        VideoEditor.SetPlayhead(value);
        Timeline.Position = value;
        CurrentTimeText.Text = Timecode.Format(value);
        RefreshCutAvailability();
        if (!updateSlider) return;
        _syncingSlider = true;
        SeekSlider.Value = value.TotalSeconds;
        _syncingSlider = false;
    }
}
