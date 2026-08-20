using System.ComponentModel;
using System.Windows;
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
    private static readonly TimeSpan MinimumRangeLength = TimeSpan.FromSeconds(0.1);

    // ---------------------------------------------------------------- undo capture pattern

    private void BeginPendingEdit() => _pendingEdit = _session.Capture();

    private void CommitPendingEdit()
    {
        if (_pendingEdit is null) return;
        _history.Record(_pendingEdit, _session.Capture());
        _pendingEdit = null;
        var count = _session.Regions.Count;
        StatusText.Text = count == 0 ? "All masks removed" : $"{count} mask{(count == 1 ? string.Empty : "s")}";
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
    private void Inspector_StatusMessage(object? sender, string message) => StatusText.Text = message;
    private void Inspector_SetToPlayheadRequested(object? sender, bool isStart) { if (isStart) SetSelectedStart(); else SetSelectedEnd(); }

    private void Undo()
    {
        var snapshot = _history.Undo();
        if (snapshot is null) return;
        _pendingEdit = null;
        _session.Apply(snapshot);
        StatusText.Text = "Undo";
    }

    private void Redo()
    {
        var snapshot = _history.Redo();
        if (snapshot is null) return;
        _pendingEdit = null;
        _session.Apply(snapshot);
        StatusText.Text = "Redo";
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
        Inspector.Region = region;
        DeleteButton.IsEnabled = region is not null;
        DuplicateButton.IsEnabled = region is not null;
    }

    private void MaskList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_session.SelectedRegion is not null) Inspector.FocusName();
    }

    private void SelectNextMask()
    {
        if (_session.Regions.Count == 0) return;
        var index = _session.SelectedRegion is null ? 0 : _session.Regions.IndexOf(_session.SelectedRegion) + 1;
        _session.SelectedRegion = _session.Regions[index % _session.Regions.Count];
        StatusText.Text = $"Selected {_session.SelectedRegion.Name}";
    }

    private void SelectPreviousMask()
    {
        if (_session.Regions.Count == 0) return;
        var index = _session.SelectedRegion is null ? _session.Regions.Count - 1 : _session.Regions.IndexOf(_session.SelectedRegion) - 1;
        if (index < 0) index = _session.Regions.Count - 1;
        _session.SelectedRegion = _session.Regions[index];
        StatusText.Text = $"Selected {_session.SelectedRegion.Name}";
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
            Math.Max(0, Math.Min(bounds.X + 0.02, 1 - bounds.Width)),
            Math.Max(0, Math.Min(bounds.Y + 0.02, 1 - bounds.Height)),
            bounds.Width,
            bounds.Height);
        _session.Regions.Add(duplicate);
        _session.SelectedRegion = duplicate;
        _history.Record(before, _session.Capture());
        StatusText.Text = $"Duplicated as {duplicate.Name}";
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
        StatusText.Text = "Mask deleted";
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
        var latestStart = end - MinimumRangeLength;
        if (latestStart < TimeSpan.Zero) latestStart = TimeSpan.Zero;
        var start = _session.CurrentTime > latestStart ? latestStart : _session.CurrentTime;
        CommitRegionChange(r =>
        {
            r.Start = start;
            r.End = end;
            r.TimingMode = MaskTimingMode.CustomRange;
        });
        StatusText.Text = $"Start set to {Timecode.Format(start)}";
    }

    private void SetSelectedEnd()
    {
        if (_session.SelectedRegion is not { } region || _session.Video is not { } video) return;
        var earliestEnd = region.Start + MinimumRangeLength;
        if (earliestEnd > video.Duration) earliestEnd = video.Duration;
        var end = _session.CurrentTime < earliestEnd ? earliestEnd : _session.CurrentTime;
        CommitRegionChange(r =>
        {
            r.End = end;
            if (r.Start > r.End) r.Start = r.End;
            r.TimingMode = MaskTimingMode.CustomRange;
        });
        StatusText.Text = $"End set to {Timecode.Format(end)}";
    }

    private void CopyCurrentTimecode()
    {
        try
        {
            Clipboard.SetText(Timecode.Format(_session.CurrentTime));
            StatusText.Text = "Timecode copied to clipboard";
        }
        catch { StatusText.Text = "Could not copy to clipboard"; }
    }
}
