using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BlurEditor.Models;
using BlurEditor.Services;
using BlurEditor.ViewModels;

namespace BlurEditor;

/// <summary>
/// Mask CRUD, selection, inspector/timeline wiring and the undo capture pattern:
/// <c>before = Capture(); mutate; Record(before, Capture())</c>. Gestures from the stage, timeline and inspector
/// use <see cref="BeginPendingEdit"/> (EditStarting) and <see cref="CommitPendingEdit"/> (EditCompleted) instead.
/// </summary>
public partial class MainWindow
{
    /// <summary>Normalized offset applied to a duplicate so it does not sit exactly on top of the original.</summary>
    private const double DuplicateOffset = 0.02;

    // ---------------------------------------------------------------- undo capture pattern

    private void BeginPendingEdit() => _pendingEdit = _session.Capture();

    private void CommitPendingEdit()
    {
        if (_pendingEdit is null) return;
        var clipChanged = _pendingEdit.Clip.Fingerprint != _session.Clip.Fingerprint;
        _history.Record(_pendingEdit, _session.Capture());
        _pendingEdit = null;
        if (clipChanged)
        {
            SetStatus($"Clip {Timecode.Format(_session.Clip.TrimStart)} – {Timecode.Format(_session.Clip.TrimEnd)} · output {Timecode.Format(_session.Clip.OutputDuration)}");
            return;
        }
        var count = _session.Regions.Count;
        SetStatus(count == 0 ? "All masks removed" : $"{count} mask{(count == 1 ? string.Empty : "s")}");
    }

    /// <summary>Applies one change to the selected mask as a single undo entry; captures <c>before</c> prior to mutating.</summary>
    private void CommitRegionChange(Action<BlurRegion> change)
    {
        if (_session.SelectedRegion is null) return;
        var before = _session.Capture();
        change(_session.SelectedRegion);
        _history.Record(before, _session.Capture());
    }

    private void Inspector_EditStarting(object? sender, EventArgs e) => BeginPendingEdit();
    private void Inspector_EditCompleted(object? sender, EventArgs e) => CommitPendingEdit();
    private void Timeline_EditStarting(object? sender, EventArgs e) => BeginPendingEdit();
    private void Timeline_EditCompleted(object? sender, EventArgs e) => CommitPendingEdit();
    private void RefreshHistoryButtons()
    {
        UndoButton.IsEnabled = !IsExporting && _history.CanUndo;
        RedoButton.IsEnabled = !IsExporting && _history.CanRedo;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void StageMode_Checked(object sender, RoutedEventArgs e)
    {
        if (VideoEditor is not null) VideoEditor.CleanPreview = ReferenceEquals(sender, PreviewMode);
    }
    private void Inspector_StatusMessage(object? sender, string message) => SetStatus(message);
    private void Inspector_SetToPlayheadRequested(object? sender, bool isStart) { if (isStart) SetSelectedStart(); else SetSelectedEnd(); }

    private void Undo()
    {
        VideoEditor.CancelInteraction();   // a live drag would otherwise commit on top of the restored snapshot
        var snapshot = _history.Undo();
        if (snapshot is null) return;
        _pendingEdit = null;
        _session.Apply(snapshot);
        SetStatus("Undo");
    }

    private void Redo()
    {
        VideoEditor.CancelInteraction();
        var snapshot = _history.Redo();
        if (snapshot is null) return;
        _pendingEdit = null;
        _session.Apply(snapshot);
        SetStatus("Redo");
    }

    // ---------------------------------------------------------------- selection sync

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSessionViewModel.SelectedRegion)) SyncSelectionUi();
        if (e.PropertyName == nameof(EditorSessionViewModel.HasEnabledRegions)) RefreshExportAvailability();
    }

    private void SyncSelectionUi()
    {
        var region = _session.SelectedRegion;
        if (region is not null) Timeline.SelectedSegment = null;
        Inspector.Region = region;
        DeleteButton.IsEnabled = region is not null && !IsExporting;
        DuplicateButton.IsEnabled = region is not null && !IsExporting;
    }

    private void MaskList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_session.SelectedRegion is not null) Inspector.FocusName();
    }

    private void MaskEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (IsExporting || sender is not CheckBox { DataContext: BlurRegion region, IsChecked: bool enabled }) return;
        var before = _session.Capture();
        region.Enabled = enabled;
        _history.Record(before, _session.Capture());
    }

    private void SelectNextMask()
    {
        if (_session.Regions.Count == 0) return;
        var index = _session.SelectedRegion is null ? 0 : _session.Regions.IndexOf(_session.SelectedRegion) + 1;
        _session.SelectedRegion = _session.Regions[index % _session.Regions.Count];
        SetStatus($"Selected {_session.SelectedRegion.Name}");
    }

    private void SelectPreviousMask()
    {
        if (_session.Regions.Count == 0) return;
        var index = _session.SelectedRegion is null ? _session.Regions.Count - 1 : _session.Regions.IndexOf(_session.SelectedRegion) - 1;
        if (index < 0) index = _session.Regions.Count - 1;
        _session.SelectedRegion = _session.Regions[index];
        SetStatus($"Selected {_session.SelectedRegion.Name}");
    }

    // ---------------------------------------------------------------- create / duplicate / delete

    private void DeleteMask_Click(object sender, RoutedEventArgs e) => DeleteSelectedMask();
    private void DuplicateMask_Click(object sender, RoutedEventArgs e) => DuplicateSelectedMask();

    private void DuplicateSelectedMask()
    {
        if (_session.SelectedRegion is not { } original) return;
        var before = _session.Capture();
        var duplicate = original.CloneWithNewId();
        var bounds = original.Bounds;
        duplicate.Bounds = new NormalizedRect(
            Math.Max(0, Math.Min(bounds.X + DuplicateOffset, 1 - bounds.Width)),
            Math.Max(0, Math.Min(bounds.Y + DuplicateOffset, 1 - bounds.Height)),
            bounds.Width,
            bounds.Height);
        _session.Regions.Add(duplicate);
        _session.SelectedRegion = duplicate;
        _history.Record(before, _session.Capture());
        SetStatus($"Duplicated as {duplicate.Name}");
    }

    private void DeleteSelectedMask()
    {
        if (_session.SelectedRegion is not { } region) return;
        if (region.TimingMode == MaskTimingMode.CustomRange)
        {
            var result = MessageBox.Show(this,
                $"Delete \"{region.Name}\" with custom timing ({Timecode.Format(region.Start)} – {Timecode.Format(region.End)})?",
                "Delete mask", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;
        }

        var before = _session.Capture();
        _session.RemoveSelected();
        _history.Record(before, _session.Capture());
        SetStatus("Mask deleted");
    }

    // ---------------------------------------------------------------- nudge

    /// <summary>Moves the selected mask by one display pixel per axis step; one undo entry per keypress.</summary>
    private void NudgeSelectedMask(int dx, int dy)
    {
        if (_session.SelectedRegion is null || _session.Video is not { } video) return;
        var stepX = video.DisplayPixelWidth > 0 ? 1.0 / video.DisplayPixelWidth : 0.001;
        var stepY = video.DisplayPixelHeight > 0 ? 1.0 / video.DisplayPixelHeight : 0.001;
        CommitRegionChange(region =>
        {
            var b = region.Bounds;
            var x = Math.Clamp(b.X + dx * stepX, 0, 1 - b.Width);
            var y = Math.Clamp(b.Y + dy * stepY, 0, 1 - b.Height);
            region.Bounds = new NormalizedRect(x, y, b.Width, b.Height);
        });
    }

    // ---------------------------------------------------------------- timing (I / O / set-to-playhead)

    private void SetSelectedStart()
    {
        if (_session.SelectedRegion is not { } region || _session.Video is not { } video) return;
        var end = region.TimingMode == MaskTimingMode.CustomRange && region.End > TimeSpan.Zero ? region.End : video.Duration;
        var latestStart = end - BlurRegion.MinimumRangeLength;
        if (latestStart < TimeSpan.Zero) latestStart = TimeSpan.Zero;
        var start = _session.CurrentTime > latestStart ? latestStart : _session.CurrentTime;
        CommitRegionChange(r =>
        {
            r.SetRange(start, end);
            r.TimingMode = MaskTimingMode.CustomRange;
        });
        SetStatus($"Start set to {Timecode.Format(start)}");
    }

    private void SetSelectedEnd()
    {
        if (_session.SelectedRegion is not { } region || _session.Video is not { } video) return;
        var earliestEnd = region.Start + BlurRegion.MinimumRangeLength;
        if (earliestEnd > video.Duration) earliestEnd = video.Duration;
        var end = _session.CurrentTime < earliestEnd ? earliestEnd : _session.CurrentTime;
        CommitRegionChange(r =>
        {
            r.SetRange(r.Start > end ? end : r.Start, end);
            r.TimingMode = MaskTimingMode.CustomRange;
        });
        SetStatus($"End set to {Timecode.Format(end)}");
    }

    private void CopyCurrentTimecode()
    {
        try
        {
            Clipboard.SetText(Timecode.Format(_session.CurrentTime));
            SetStatus("Timecode copied to clipboard");
        }
        catch { SetStatus("Could not copy to clipboard", isError: true); }
    }
}
