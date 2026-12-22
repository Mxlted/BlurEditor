using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Threading;
using BlurEditor.Models;
using BlurEditor.Services;
using Microsoft.Win32;

namespace BlurEditor;

/// <summary>Export flow (Export as / Quick export / quality menu), progress, and the complete/error state panel.</summary>
public partial class MainWindow
{
    private const string ExportTooltip = "Export video (Ctrl+E) · Quick export: Ctrl+Shift+E";
    private const string NothingToExportHint = "Add a blur mask, or trim/cut the video, to export";

    private bool _hadExportableWork;
    private bool _cancelRequested;
    private bool _closeAfterExport;

    // ---------------------------------------------------------------- export menu

    /// <summary>The click only opens the menu; right-click and Shift+F10 open it too, so state is synced in Opened.</summary>
    private void ExportMenu_Click(object sender, RoutedEventArgs e)
    {
        ExportMenu.PlacementTarget = ExportMenuButton;
        ExportMenu.IsOpen = true;
    }

    /// <summary>Right-aligns the dropdown under the ▾ button (a Bottom placement left-aligns, which hangs the menu off the window edge).</summary>
    private void AlignExportMenu()
    {
        if (!ExportMenu.IsOpen) return;
        if (ExportMenu.ActualWidth <= 0)
        {
            Dispatcher.BeginInvoke(AlignExportMenu, DispatcherPriority.Loaded);
            return;
        }
        ExportMenu.HorizontalOffset = ExportMenuButton.ActualWidth - ExportMenu.ActualWidth;
    }

    private void ExportMenu_Opened(object sender, RoutedEventArgs e)
    {
        AlignExportMenu();
        var reason = ExportBlockedReason;
        ExportAsItem.IsEnabled = reason is null;
        QuickExportItem.IsEnabled = reason is null;
        ExportAsItem.ToolTip = reason ?? "Choose where to save the exported video";
        QuickExportItem.ToolTip = reason ?? "Saves beside the source with a collision-safe name";
        RemoveAudioItem.IsChecked = _settings.RemoveAudioOnExport;
        OmitMetadataItem.IsChecked = _settings.OmitSourceMetadata;
        SyncQualityMenu();
    }

    private void Quality_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<ExportQuality>(tag, out var quality)) return;
        _settings.ExportQuality = quality;
        SettingsService.Save(_settings);
        SyncQualityMenu();
        SetStatus($"Export quality: {QualityLabel(quality)}");
    }

    /// <summary>Radio-style check state for the quality submenu, mirrored from settings.</summary>
    private void SyncQualityMenu()
    {
        foreach (var item in QualityMenu.Items.OfType<MenuItem>())
            item.IsChecked = string.Equals(item.Tag?.ToString(), _settings.ExportQuality.ToString(), StringComparison.OrdinalIgnoreCase);
        QualityMenu.Header = $"Quality: {QualityLabel(_settings.ExportQuality)}";
    }

    private void RemoveAudio_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item) return;
        _settings.RemoveAudioOnExport = item.IsChecked;
        SettingsService.Save(_settings);
        SetStatus(_settings.RemoveAudioOnExport ? "Export will remove audio" : "Export will keep audio");
    }

    private void OmitMetadata_Click(object sender, RoutedEventArgs e)
    {
        _settings.OmitSourceMetadata = OmitMetadataItem.IsChecked;
        SettingsService.Save(_settings);
        SetStatus(_settings.OmitSourceMetadata ? "Source tags and chapters will be omitted" : "Source metadata will be copied where supported");
    }

    /// <summary>Display names for <see cref="ExportQuality"/>; the Settings window's combo uses the same strings.</summary>
    internal static string QualityLabel(ExportQuality quality) => quality switch
    {
        ExportQuality.Smaller => "Smaller file",
        ExportQuality.Balanced => "Balanced",
        ExportQuality.High => "High",
        ExportQuality.VeryHigh => "Very high",
        _ => quality.ToString()
    };

    // ---------------------------------------------------------------- export flow

    /// <summary>Why export is not possible right now, or <c>null</c>. Drives the button/menu enabled state and their tooltips.</summary>
    private string? ExportBlockedReason
    {
        get
        {
            if (IsExporting) return "An export is already running";
            if (_openingVideo) return "Wait for the video to open";
            if (!_session.HasVideo) return "Open a video to export";
            if (_ffmpeg is null) return "FFmpeg is required — set its folder in Settings";
            if (_nvencStatus is null) return "Checking the encoder…";
            if (!_nvencStatus.Available) return "NVIDIA HEVC encoder unavailable — save Media settings to check again";
            if (ClipModel.HasEdits && ClipModel.KeptRanges().Count == 0) return "Everything is removed — restore a segment to export";
            if (!HasExportableWork) return NothingToExportHint;
            return null;
        }
    }

    /// <summary>Shared guard for the buttons *and* the shortcuts, which bypass disabled buttons.</summary>
    private bool CanStartExport()
    {
        if (ExportBlockedReason is not { } reason) return true;
        SetStatus(reason, isError: IsExporting);
        return false;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartExport()) return;
        var suggested = OutputFilenameService.UniquePath(OutputFilenameService.SuggestedPath(_session.Video!.Path, _settings.LastExportDirectory));
        var dialog = new SaveFileDialog
        {
            Title = "Export blurred video",
            Filter = "MP4 video|*.mp4",
            DefaultExt = ".mp4",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileName(suggested),
            InitialDirectory = Path.GetDirectoryName(suggested)
        };
        if (dialog.ShowDialog(this) == true)
            await ExportAsync(dialog.FileName, File.Exists(dialog.FileName) ? OutputCollisionPolicy.Replace : OutputCollisionPolicy.Fail);
    }

    private async void QuickExport_Click(object sender, RoutedEventArgs e) => await QuickExportAsync();

    private async Task QuickExportAsync()
    {
        if (!CanStartExport()) return;
        await ExportAsync(OutputFilenameService.SuggestedPath(_session.Video!.Path), OutputCollisionPolicy.Number);
    }

    private async Task ExportAsync(string outputPath, OutputCollisionPolicy collisionPolicy)
    {
        if (_session.Video is not { } video || _ffmpeg is null || IsExporting || !HasExportableWork) return;
        if (!File.Exists(video.Path))
        {
            ShowError("Source video is missing", "The source file was moved or deleted after it was opened.", video.Path);
            return;
        }

        var regions = _session.Regions.Select(region => region.Clone()).ToArray();
        foreach (var region in regions) region.NormalizeTiming(video.Duration);
        var keptRanges = ClipModel.HasEdits ? ClipModel.KeptRanges() : null;
        var request = new ExportRequest(video.Path, Path.GetFullPath(outputPath), video, regions, _settings.ExportQuality,
            _settings.RemoveAudioOnExport, keptRanges, _settings.OmitSourceMetadata, collisionPolicy);
        using var cancellation = _exportCancellation = new CancellationTokenSource();
        _cancelRequested = false;
        var work = _session.Capture().Fingerprint;   // editing is locked until the export ends
        PowerService.KeepAwake(true);
        TaskbarProgress.ProgressState = TaskbarItemProgressState.Indeterminate;
        SetEditingEnabled(false);
        ExportStatePanel.Visibility = Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Visible;
        CompletePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        CancelExportButton.IsEnabled = true;
        ExportProgressBar.Value = 0;
        ProgressText.Text = "0%";
        ProgressDetailText.Text = "Verifying NVIDIA encoder…";
        SetStatus("Exporting…");

        var progress = new Progress<ExportProgress>(value =>
        {
            if (_cancelRequested || !ReferenceEquals(_exportCancellation, cancellation)) return;
            ExportProgressBar.Value = value.Percent;
            TaskbarProgress.ProgressState = TaskbarItemProgressState.Normal;
            TaskbarProgress.ProgressValue = value.Fraction;
            ProgressText.Text = $"{value.Percent}%";
            var speed = value.Elapsed.TotalSeconds > 0 ? value.Processed.TotalSeconds / value.Elapsed.TotalSeconds : 0;
            var parts = new List<string> { $"Processed {Timecode.Format(value.Processed)} / {Timecode.Format(request.OutputDuration)}" };
            if (speed > 0) parts.Add($"{speed:F1}× speed");
            if (value.Remaining is { } remaining) parts.Add($"{Timecode.FormatShort(remaining)} left");
            ProgressDetailText.Text = string.Join("  ·  ", parts);
        });

        ExportResult result;
        try
        {
            NvencStatus capability;
            try
            {
                capability = await new NvencCapabilityService(_ffmpeg).CheckAsync(cancellation.Token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                capability = new NvencStatus(false, "Encoder check failed", exception.ToString());
            }
            cancellation.Token.ThrowIfCancellationRequested();
            ApplyEncoderStatus(capability);
            if (!capability.Available)
            {
                SetStatus("Encoder unavailable", isError: true);
                return;
            }
            ProgressDetailText.Text = "Starting FFmpeg…";
            var exporter = new VideoExporter(_ffmpeg, new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
            result = await exporter.ExportAsync(request, progress, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            result = ExportResult.CancelledByUser();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Export failed unexpectedly", exception);
            result = ExportResult.Failed("The export stopped unexpectedly.", exception.ToString());
        }
        finally
        {
            _exportCancellation = null;
            PowerService.KeepAwake(false);
            TaskbarProgress.ProgressState = TaskbarItemProgressState.None;
            SetEditingEnabled(true);
            if (_closeAfterExport) _ = Dispatcher.BeginInvoke(Close);
        }

        if (_closeAfterExport) return;
        if (result.Success && result.OutputPath is { } finalPath)
        {
            _completedOutput = finalPath;
            _exportedWork = work;
            ProgressPanel.Visibility = Visibility.Collapsed;
            CompletePanel.Visibility = Visibility.Visible;
            CompletedPathText.Text = finalPath;
            var fileInfo = new FileInfo(finalPath);
            var sizeInMB = fileInfo.Exists ? fileInfo.Length / (1024.0 * 1024.0) : 0;
            SetStatus(sizeInMB > 0 ? $"Export complete — {sizeInMB:F1} MB" : "Export complete");
            if (_settings.RememberFolders) _settings.LastExportDirectory = Path.GetDirectoryName(finalPath);
            SettingsService.Save(_settings);
            if (_settings.AutomaticallyShowOutputFolder) ShowInExplorer(finalPath);
        }
        else if (result.Cancelled)
        {
            ExportStatePanel.Visibility = Visibility.Collapsed;
            SetStatus("Export cancelled — incomplete file removed");
        }
        else
        {
            var details = result.TechnicalDetails;
            if (_settings.ShowFfmpegCommand && !string.IsNullOrWhiteSpace(result.Command))
                details = $"FFmpeg command:{Environment.NewLine}{result.Command}{Environment.NewLine}{Environment.NewLine}{details}";
            ShowError("Export failed", result.ErrorMessage ?? "FFmpeg could not complete the export.", details);
            SetStatus("Export failed", isError: true);
        }
    }

    private void SetEditingEnabled(bool enabled)
    {
        VideoEditor.IsEnabled = enabled;
        StageTools.IsEnabled = enabled;
        SettingsButton.IsEnabled = enabled;
        OpenButton.IsEnabled = enabled;
        RecentButton.IsEnabled = enabled;
        ExportMenuButton.IsEnabled = enabled;
        MaskList.IsEnabled = enabled;
        Inspector.IsEnabled = enabled;
        Timeline.IsEnabled = enabled;
        RefreshClipUi();
        SyncSelectionUi();
        RefreshHistoryButtons();
        RefreshExportAvailability();
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e) => RequestExportCancellation();

    private void RequestExportCancellation()
    {
        if (_cancelRequested || !IsExporting) return;
        _cancelRequested = true;
        CancelExportButton.IsEnabled = false;
        ProgressDetailText.Text = "Cancelling and removing the incomplete file…";
        _exportCancellation?.Cancel();
    }

    /// <summary>
    /// Export button state + tooltip. The "nothing to export" hint goes to the status line only when work just
    /// disappeared (last mask deleted or disabled, clip reset, undo) — posted after the action's own message so it is
    /// the one that stays; it never overwrites the hint shown when a video has just opened.
    /// </summary>
    private void RefreshExportAvailability()
    {
        var hasWork = HasExportableWork;
        var reason = ExportBlockedReason;
        ExportButton.IsEnabled = reason is null;
        ExportButton.ToolTip = reason ?? ExportTooltip;
        if (_hadExportableWork && !hasWork && _session.HasVideo && !IsExporting)
            Dispatcher.BeginInvoke(() => { if (!HasExportableWork && _session.HasVideo && !IsExporting) SetStatus(NothingToExportHint); }, DispatcherPriority.Background);
        _hadExportableWork = hasWork;
    }

    // ---------------------------------------------------------------- state panel

    private void OpenOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!FindOutput(out var path)) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Win32Exception exception) { SetStatus($"Windows could not open the video: {exception.Message}", isError: true); }
    }

    private void ShowOutput_Click(object sender, RoutedEventArgs e) { if (FindOutput(out var path)) ShowInExplorer(path); }

    /// <summary>The exported file, unless it was moved or deleted after the export; then the status line says so.</summary>
    private bool FindOutput([NotNullWhen(true)] out string? path)
    {
        path = _completedOutput;
        if (File.Exists(path)) return true;
        SetStatus("The exported video was moved or deleted", isError: true);
        return false;
    }

    private void Done_Click(object sender, RoutedEventArgs e) => ExportStatePanel.Visibility = Visibility.Collapsed;

    private void ShowDetails_Click(object sender, RoutedEventArgs e)
    {
        ErrorDetailsText.Visibility = ErrorDetailsText.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        ShowDetailsButton.Content = ErrorDetailsText.Visibility == Visibility.Visible ? "Hide details" : "Show details";
    }

    private void DismissError_Click(object sender, RoutedEventArgs e)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;
        ErrorDetailsText.Visibility = Visibility.Collapsed;
        if (ProgressPanel.Visibility != Visibility.Visible && CompletePanel.Visibility != Visibility.Visible) ExportStatePanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>A new video starts with a clean panel: the previous export's result or error no longer applies.</summary>
    private void HideExportPanel()
    {
        _completedOutput = null;
        ExportStatePanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Collapsed;
        CompletePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        ErrorDetailsText.Visibility = Visibility.Collapsed;
    }

    private void ShowError(string title, string message, string details, bool showMediaSettings = false)
    {
        ExportStatePanel.Visibility = Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Collapsed;
        CompletePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorTitleText.Text = title;
        ErrorMessageText.Text = message;
        ConfigureToolsButton.Visibility = showMediaSettings ? Visibility.Visible : Visibility.Collapsed;
        ErrorDetailsText.Text = details;
        ErrorDetailsText.Visibility = Visibility.Collapsed;
        ShowDetailsButton.Visibility = string.IsNullOrWhiteSpace(details) ? Visibility.Collapsed : Visibility.Visible;
        ShowDetailsButton.Content = "Show details";
    }
}
