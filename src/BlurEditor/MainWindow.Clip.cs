using System.Diagnostics;
using System.Windows;
using BlurEditor.Editing;
using BlurEditor.Services;

namespace BlurEditor;

/// <summary>
/// Whole-video trim and cut: the Cut / Delete segment / Reset buttons, the <c>C</c>, <c>[</c>, <c>]</c> keys,
/// skipping removed chunks during playback, and the output-length readout. Trim-handle drags come in through the
/// timeline's EditStarting/EditCompleted like mask drags; everything here uses the capture-before/record-after pattern.
/// </summary>
public partial class MainWindow
{
    private const string DeleteSegmentGlyph = "";
    private const string RestoreSegmentGlyph = "";
    private static readonly TimeSpan SkipSettleTime = TimeSpan.FromMilliseconds(400);

    private readonly Stopwatch _sinceLastSkip = Stopwatch.StartNew();
    private TimeSpan? _lastSkipTarget;
    private bool _canCut;

    private ClipEdit ClipModel => _session.Clip;

    /// <summary>Export is worthwhile when there is something to blur or the clip itself is shortened — and something is left to export.</summary>
    private bool HasExportableWork =>
        (_session.HasEnabledRegions || ClipModel.HasEdits) && (!ClipModel.HasEdits || ClipModel.KeptRanges().Count > 0);

    private void Clip_Changed(object? sender, EventArgs e)
    {
        RefreshClipUi();
        RefreshExportAvailability();
    }

    private void Timeline_SegmentSelectionChanged(object? sender, EventArgs e) => RefreshClipUi();

    private void RefreshClipUi()
    {
        var hasVideo = _session.Video is not null;
        RefreshCutAvailability();
        var segment = Timeline.SelectedClipSegment;
        DeleteSegmentButton.IsEnabled = segment is not null && !IsExporting;
        DeleteSegmentButton.Content = segment?.IsRemoved == true ? RestoreSegmentGlyph : DeleteSegmentGlyph;
        DeleteSegmentButton.ToolTip = segment?.IsRemoved == true
            ? "Restore the selected segment (Delete)"
            : "Delete the selected segment (Delete) — click a piece of the clip strip to select it";
        ResetClipButton.IsEnabled = hasVideo && (ClipModel.HasEdits || ClipModel.HasCuts) && !IsExporting;

        if (!hasVideo) return;
        var source = _session.Video!.Duration;
        OutputDurationText.Text = Timecode.Format(ClipModel.HasEdits ? ClipModel.OutputDuration : source);
    }

    /// <summary>The only writer of the Cut button state; called on every tick, but touches the button only when the answer changes.</summary>
    private void RefreshCutAvailability()
    {
        var canCut = _session.HasVideo && ClipModel.CanCutAt(_session.CurrentTime) && !IsExporting;
        if (canCut == _canCut && CutButton.IsEnabled == canCut) return;
        _canCut = canCut;
        CutButton.IsEnabled = canCut;
    }

    // ---------------------------------------------------------------- actions

    private void Cut_Click(object sender, RoutedEventArgs e) => CutAtPlayhead();
    private void DeleteSegment_Click(object sender, RoutedEventArgs e) => DeleteOrRestoreSelectedSegment();
    private void ResetClip_Click(object sender, RoutedEventArgs e) => ResetClip();

    private void CutAtPlayhead()
    {
        if (_session.Video is null) return;
        var time = _session.CurrentTime;
        if (!ClipModel.CanCutAt(time))
        {
            SetStatus(ClipModel.Cuts.Any(cut => (cut - time).Duration() < ClipEdit.MinimumSegment)
                ? "There is already a cut here"
                : $"Move the playhead at least {ClipEdit.MinimumSegment.TotalSeconds:0.#} s from an edge to cut");
            return;
        }
        var before = _session.Capture();
        ClipModel.AddCut(time);
        _history.Record(before, _session.Capture());
        SetStatus($"Cut at {Timecode.Format(time)} — click a piece of the clip strip, then press Delete");
    }

    private void DeleteOrRestoreSelectedSegment()
    {
        if (Timeline.SelectedClipSegment is not { } segment) return;
        var before = _session.Capture();
        var changed = segment.IsRemoved ? ClipModel.RestoreSegment(segment.Range) : ClipModel.RemoveSegment(segment.Range);
        if (!changed) return;
        _history.Record(before, _session.Capture());
        // The segment still exists (same boundaries), so keep it selected: pressing Delete again toggles it back.
        Timeline.SelectedSegment = segment.Range;
        var length = Timecode.Format(segment.Range.Length);
        if (ClipModel.KeptRanges().Count == 0)
            SetStatus("Everything is removed — restore a segment to export", isError: true);
        else
            SetStatus($"{(segment.IsRemoved ? "Restored" : "Removed")} {length} — output {Timecode.Format(ClipModel.OutputDuration)}");
    }

    private void ResetClip()
    {
        if (_session.Video is null || !(ClipModel.HasEdits || ClipModel.HasCuts)) return;
        var before = _session.Capture();
        ClipModel.Reset(_session.Video.Duration);
        _history.Record(before, _session.Capture());
        Timeline.SelectedSegment = null;
        SetStatus("Trim and cuts reset");
    }

    private void SetTrimStartToPlayhead()
    {
        if (_session.Video is null) return;
        var before = _session.Capture();
        if (!ClipModel.SetTrimStart(_session.CurrentTime)) return;
        _history.Record(before, _session.Capture());
        SetStatus($"Clip starts at {Timecode.Format(ClipModel.TrimStart)}");
    }

    private void SetTrimEndToPlayhead()
    {
        if (_session.Video is null) return;
        var before = _session.Capture();
        if (!ClipModel.SetTrimEnd(_session.CurrentTime)) return;
        _history.Record(before, _session.Capture());
        SetStatus($"Clip ends at {Timecode.Format(ClipModel.TrimEnd)}");
    }

    // ---------------------------------------------------------------- playback skipping

    /// <summary>
    /// Called on every playback tick. When the playhead sits in a trimmed/removed part, jump to the next kept range,
    /// or stop at the end of the last one. A keyframe-imprecise seek can land a few frames *before* the target; only
    /// that case (position still short of the last jump target, briefly after the jump) is left alone, so a kept range
    /// shorter than the settle time still gets its skip at the far end.
    /// </summary>
    private TimeSpan SkipRemovedDuringPlayback(TimeSpan position)
    {
        if (!ClipModel.HasEdits || ClipModel.IsKept(position)) return position;
        if (_lastSkipTarget is { } lastTarget && position < lastTarget && _sinceLastSkip.Elapsed < SkipSettleTime) return lastTarget;
        var next = ClipModel.NextKeptTime(position);
        _sinceLastSkip.Restart();
        if (next is { } target)
        {
            _lastSkipTarget = target;
            VideoEditor.Position = target;
            return target;
        }
        _lastSkipTarget = null;
        VideoEditor.Pause();
        var end = ClipModel.LastKeptTime;
        VideoEditor.Position = end;
        SyncPlayButton();
        return end;
    }

    /// <summary>
    /// Pressing play at or after the end of the playable range restarts from its first instant: the first kept range
    /// when the clip is edited, otherwise zero once the MediaElement sits within a frame of the end (where Play does nothing).
    /// </summary>
    private void RewindIfPastClipEnd()
    {
        if (VideoEditor.IsPlaying || !VideoEditor.IsMediaOpened || _session.Video is not { } video) return;
        // MediaElement can report a hair less than the probed duration after MediaEnded; the session playhead was set to the end.
        var position = TimeSpanExtensions.Max(VideoEditor.Position, _session.CurrentTime);
        if (ClipModel.HasEdits)
        {
            var kept = ClipModel.KeptRanges();
            if (kept.Count == 0) return;
            if (ClipModel.NextKeptTime(position) is null || position < kept[0].Start) SeekTo(kept[0].Start);
            return;
        }
        var frame = TimeSpan.FromSeconds(1 / Math.Max(1, video.FrameRate));
        if (position >= video.Duration - frame) SeekTo(TimeSpan.Zero);
    }
}
