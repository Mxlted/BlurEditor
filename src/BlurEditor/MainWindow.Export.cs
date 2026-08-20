using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BlurEditor.Models;
using BlurEditor.Services;
using Microsoft.Win32;

namespace BlurEditor;

/// <summary>Export flow (Export As / Quick Export / quality menu), progress, and the complete/error state panel.</summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- export menu

    private void ExportMenu_Click(object sender, RoutedEventArgs e)
    {
        ExportAsItem.IsEnabled = ExportButton.IsEnabled;
        QuickExportItem.IsEnabled = ExportButton.IsEnabled;
        SyncQualityMenu();
        ExportMenu.PlacementTarget = ExportMenuButton;
        ExportMenu.IsOpen = true;
    }

    private void Quality_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<ExportQuality>(tag, out var quality)) return;
        _settings.ExportQuality = quality;
        SettingsService.Save(_settings);
        SyncQualityMenu();
        StatusText.Text = $"Export quality: {QualityLabel(quality)}";
    }

    /// <summary>Radio-style check state for the quality submenu, mirrored from settings.</summary>
    private void SyncQualityMenu()
    {
        foreach (var item in QualityMenu.Items.OfType<MenuItem>())
            item.IsChecked = string.Equals(item.Tag?.ToString(), _settings.ExportQuality.ToString(), StringComparison.OrdinalIgnoreCase);
        QualityMenu.Header = $"Quality: {QualityLabel(_settings.ExportQuality)}";
    }

    private static string QualityLabel(ExportQuality quality) => quality switch
    {
        ExportQuality.Smaller => "Smaller file",
        ExportQuality.Balanced => "Balanced",
        ExportQuality.High => "High",
        ExportQuality.VeryHigh => "Very high",
        _ => quality.ToString()
    };

    // ---------------------------------------------------------------- export flow

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_session.Video is null) return;
        var suggested = OutputFilenameService.SuggestedPath(_session.Video.Path, _settings.LastExportDirectory);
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
        if (dialog.ShowDialog(this) == true) await ExportAsync(dialog.FileName);
    }

    private async void QuickExport_Click(object sender, RoutedEventArgs e) => await QuickExportAsync();

    private async Task QuickExportAsync()
    {
        if (_session.Video is null) return;
        await ExportAsync(OutputFilenameService.UniquePath(OutputFilenameService.SuggestedPath(_session.Video.Path)));
    }

    private async Task ExportAsync(string outputPath)
    {
        if (_session.Video is null || _ffmpeg is null || _exportCancellation is not null) return;

        if (!_session.Regions.Any(r => r.Enabled))
        {
            MessageBox.Show(this, "At least one blur mask must be enabled to export.",
                "No masks enabled", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!File.Exists(_session.Video.Path))
        {
            ShowError("Source video is missing", "The source file was moved or deleted after it was opened.", _session.Video.Path);
            return;
        }

        NvencText.Text = "Verifying encoder…";
        try
        {
            _nvencStatus = await new NvencCapabilityService(_ffmpeg).CheckAsync();
        }
        catch (Exception exception)
        {
            _nvencStatus = new NvencStatus(false, "Encoder check failed", exception.ToString());
        }
        if (!_nvencStatus.Available)
        {
            NvencText.Text = _nvencStatus.Summary;
            NvencDot.Fill = FindBrush("DangerBrush");
            ShowError("NVIDIA HEVC unavailable", _nvencStatus.Summary, _nvencStatus.Details);
            return;
        }
        NvencText.Text = _nvencStatus.Summary;
        NvencDot.Fill = FindBrush("SuccessBrush");

        var regions = _session.Regions.Select(region => region.Clone()).ToArray();
        foreach (var region in regions) region.NormalizeTiming(_session.Video.Duration);
        var request = new ExportRequest(_session.Video.Path, Path.GetFullPath(outputPath), _session.Video, regions, _settings.ExportQuality);
        _exportCancellation = new CancellationTokenSource();
        SetEditingEnabled(false);
        ExportStatePanel.Visibility = Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Visible;
        CompletePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        ExportProgressBar.Value = 0;
        ProgressText.Text = "0%";
        ProgressDetailText.Text = "Starting FFmpeg…";
        StatusText.Text = "Exporting…";

        var progress = new Progress<ExportProgress>(value =>
        {
            ExportProgressBar.Value = value.Percent;
            ProgressText.Text = $"{value.Percent}%";
            var speed = value.Elapsed.TotalSeconds > 0 ? value.Processed.TotalSeconds / value.Elapsed.TotalSeconds : 0;
            var speedText = speed > 0 ? $"{speed:F1}× speed" : string.Empty;
            ProgressDetailText.Text = $"Processed {Timecode.Format(value.Processed)} / {Timecode.Format(_session.Video.Duration)}  ·  {speedText}  ·  {value.Elapsed:mm\\:ss} elapsed";
        });
        var exporter = new VideoExporter(_ffmpeg, new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
        var result = await exporter.ExportAsync(request, progress, _exportCancellation.Token);
        _exportCancellation.Dispose();
        _exportCancellation = null;
        SetEditingEnabled(true);

        if (result.Success)
        {
            _completedOutput = request.OutputPath;
            ProgressPanel.Visibility = Visibility.Collapsed;
            CompletePanel.Visibility = Visibility.Visible;
            CompletedPathText.Text = request.OutputPath;
            var fileInfo = new FileInfo(request.OutputPath);
            var sizeInMB = fileInfo.Exists ? fileInfo.Length / (1024.0 * 1024.0) : 0;
            StatusText.Text = sizeInMB > 0 ? $"Export complete — {sizeInMB:F1} MB" : "Export complete";
            if (_settings.RememberFolders) _settings.LastExportDirectory = Path.GetDirectoryName(request.OutputPath);
            SettingsService.Save(_settings);
            if (_settings.AutomaticallyShowOutputFolder) ShowInExplorer(request.OutputPath);
        }
        else if (result.Cancelled)
        {
            ExportStatePanel.Visibility = Visibility.Collapsed;
            StatusText.Text = "Export cancelled — incomplete file removed";
        }
        else
        {
            var details = result.TechnicalDetails;
            if (_settings.ShowFfmpegCommand && !string.IsNullOrWhiteSpace(result.Command))
                details = $"FFmpeg command:{Environment.NewLine}{result.Command}{Environment.NewLine}{Environment.NewLine}{details}";
            ShowError("Export failed", result.ErrorMessage ?? "FFmpeg could not complete the export.", details);
            StatusText.Text = "Export failed";
        }
    }

    private void SetEditingEnabled(bool enabled)
    {
        VideoEditor.IsEnabled = enabled;
        OpenButton.IsEnabled = enabled;
        RecentButton.IsEnabled = enabled;
        ExportMenuButton.IsEnabled = enabled;
        ExportButton.IsEnabled = enabled && _session.HasVideo && _nvencStatus?.Available == true && _session.HasEnabledRegions;
        MaskList.IsEnabled = enabled;
        Inspector.IsEnabled = enabled;
        Timeline.IsEnabled = enabled;
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e)
    {
        ProgressDetailText.Text = "Cancelling and removing the incomplete file…";
        _exportCancellation?.Cancel();
    }

    private void RefreshExportAvailability()
    {
        var hasBlurMasks = _session.HasEnabledRegions;
        ExportButton.IsEnabled = _session.HasVideo && _nvencStatus?.Available == true && _exportCancellation is null && hasBlurMasks;
        if (_session.HasVideo && !hasBlurMasks && _exportCancellation is null)
            StatusText.Text = "Add at least one blur mask to export";
    }

    // ---------------------------------------------------------------- state panel

    private void OpenOutput_Click(object sender, RoutedEventArgs e) { if (_completedOutput is not null) Process.Start(new ProcessStartInfo(_completedOutput) { UseShellExecute = true }); }
    private void ShowOutput_Click(object sender, RoutedEventArgs e) { if (_completedOutput is not null) ShowInExplorer(_completedOutput); }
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

    private void ShowError(string title, string message, string details)
    {
        ExportStatePanel.Visibility = Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Collapsed;
        CompletePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorTitleText.Text = title;
        ErrorMessageText.Text = message;
        ErrorDetailsText.Text = details;
        ErrorDetailsText.Visibility = Visibility.Collapsed;
        ShowDetailsButton.Visibility = string.IsNullOrWhiteSpace(details) ? Visibility.Collapsed : Visibility.Visible;
        ShowDetailsButton.Content = "Show details";
    }
}
