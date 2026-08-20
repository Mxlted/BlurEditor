using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;
using BlurEditor.ViewModels;
using Microsoft.Win32;

namespace BlurEditor;

public sealed class BooleanToOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.4;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotImplementedException();
}

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly string? _initialPath;
    private readonly EditorSessionViewModel _session = new();
    private readonly UndoRedoService _history = new();
    private readonly FfmpegLocator _locator = new();
    private readonly DispatcherTimer _playbackTimer;
    private FfmpegInstallation? _ffmpeg;
    private NvencStatus? _nvencStatus;
    private PreviewProxyService? _proxyService;
    private CancellationTokenSource? _openCancellation;
    private CancellationTokenSource? _exportCancellation;
    private EditorSnapshot? _pendingEdit;
    private bool _syncingInspector;
    private bool _syncingTimeline;
    private bool _scrubbing;
    private bool _resumeAfterScrub;
    private bool _proxyAttempted;
    private string? _completedOutput;
    private enum TimelineHandle { None, Start, End, Range }
    private TimelineHandle _timelineDragHandle;
    private double _timelineDragStartX;
    private TimeSpan _timelineDragOriginalStart;
    private TimeSpan _timelineDragOriginalEnd;

    public MainWindow(AppSettings settings, string? initialPath)
    {
        InitializeComponent();
        _settings = settings;
        _initialPath = initialPath;
        DataContext = _session;
        VideoEditor.Attach(_session);
        VideoEditor.DefaultStrength = settings.DefaultBlurStrength;
        VideoEditor.EditStarting += (_, _) => _pendingEdit = _session.Capture();
        VideoEditor.EditCommitted += (_, _) => CommitPendingEdit();
        VideoEditor.SelectionChanged += (_, _) => SyncInspector();
        VideoEditor.MediaOpened += (_, _) => OnPreviewOpened();
        VideoEditor.MediaFailed += VideoEditor_MediaFailed;
        VideoEditor.PlaybackEnded += (_, _) => { PlayButton.Content = "\uE768"; UpdatePlayhead(_session.Video?.Duration ?? TimeSpan.Zero); };
        _session.PropertyChanged += Session_PropertyChanged;

        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (settings.WindowLeft is { } left && settings.WindowTop is { } top && IsOnScreen(left, top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;

        _playbackTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _playbackTimer.Tick += (_, _) =>
        {
            if (VideoEditor.IsPlaying && !_scrubbing) UpdatePlayhead(VideoEditor.Position);
            PlayButton.Content = VideoEditor.IsPlaying ? "\uE769" : "\uE768";
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        WindowChromeService.Apply(this, ThemeService.IsDark(_settings.Theme));
        _playbackTimer.Start();
        AppLogger.Info($"BlurEditor {Assembly.GetExecutingAssembly().GetName().Version} started");
        await InitializeToolsAsync();
        if (!string.IsNullOrWhiteSpace(_initialPath) && File.Exists(_initialPath)) await OpenVideoAsync(_initialPath);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _openCancellation?.Cancel();
        _exportCancellation?.Cancel();
        _playbackTimer.Stop();
        VideoEditor.Pause();
        _proxyService?.Dispose();

        // Prompt user if export is in progress
        if (_exportCancellation is not null)
        {
            var result = MessageBox.Show(this, "Export is in progress. Closing will cancel the export. Continue?",
                "Export in progress", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        SettingsService.Save(_settings);
    }

    private async Task InitializeToolsAsync()
    {
        ExportButton.IsEnabled = false;
        NvencText.Text = "Checking encoder…";
        NvencDot.Fill = FindBrush("MutedTextBrush");
        var location = _locator.Locate(_settings.FfmpegOverride);
        if (!location.Success)
        {
            _ffmpeg = null;
            _nvencStatus = null;
            NvencText.Text = "FFmpeg missing";
            NvencDot.Fill = FindBrush("DangerBrush");
            ShowError("FFmpeg is required", location.Error!, string.Empty);
            return;
        }

        var installation = location.Installation!;
        _ffmpeg = installation;
        _proxyService?.Dispose();
        _proxyService = new PreviewProxyService(installation);
        AppLogger.Info($"Using FFmpeg: {installation.FfmpegPath} (bundled={installation.IsBundled})");
        try
        {
            _nvencStatus = await new NvencCapabilityService(installation).CheckAsync();
            NvencText.Text = _nvencStatus.Summary;
            NvencDot.Fill = FindBrush(_nvencStatus.Available ? "SuccessBrush" : "DangerBrush");
            if (!_nvencStatus.Available)
                ShowError("NVIDIA HEVC unavailable", _nvencStatus.Summary, _nvencStatus.Details);
        }
        catch (Exception exception)
        {
            _nvencStatus = new NvencStatus(false, "Encoder check failed", exception.ToString());
            NvencText.Text = _nvencStatus.Summary;
            NvencDot.Fill = FindBrush("DangerBrush");
        }
        RefreshExportAvailability();
    }

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a video",
            Filter = "Video files|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.ts;*.mts|All files|*.*",
            CheckFileExists = true,
            InitialDirectory = _settings.RememberFolders && Directory.Exists(_settings.LastOpenDirectory) ? _settings.LastOpenDirectory : null
        };
        if (dialog.ShowDialog(this) == true) await OpenVideoAsync(dialog.FileName);
    }

    private async Task OpenVideoAsync(string path)
    {
        if (_ffmpeg is null)
        {
            ShowError("FFmpeg is required", "Install FFmpeg and ffprobe or configure their folder in Settings.", string.Empty);
            return;
        }
        if (_session.Regions.Count > 0 && !string.Equals(_session.Video?.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            var choice = MessageBox.Show(this, "Opening another video will clear the current blur masks. Continue?",
                "Open another video", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (choice != MessageBoxResult.Yes) return;
        }

        _openCancellation?.Cancel();
        _openCancellation = new CancellationTokenSource();
        var token = _openCancellation.Token;
        VideoEditor.Pause();
        VideoEditor.ShowBusy("Reading video details…");
        OpenButton.IsEnabled = false;
        StatusText.Text = "Opening video…";
        DismissError_Click(this, new RoutedEventArgs());
        try
        {
            var metadata = await new FfprobeService(_ffmpeg).ProbeAsync(path, token);
            _session.Load(metadata);
            _history.Clear();
            _proxyAttempted = false;
            VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
            SeekSlider.Maximum = Math.Max(0.001, metadata.Duration.TotalSeconds);
            SeekSlider.Value = 0;
            DurationText.Text = Timecode.Format(metadata.Duration);
            CurrentTimeText.Text = Timecode.Format(TimeSpan.Zero);
            FileNameText.Text = Path.GetFileName(path);
            MetadataText.Text = $"{metadata.ResolutionLabel}  ·  {metadata.FrameRateLabel}  ·  {metadata.VideoCodec.ToUpperInvariant()}  ·  {(metadata.HasAudio ? metadata.AudioCodec!.ToUpperInvariant() : "NO AUDIO")}";
            VideoEditor.LoadMedia(Path.GetFullPath(path));
            if (_settings.RememberFolders) _settings.LastOpenDirectory = Path.GetDirectoryName(path);
            StatusText.Text = "Drag on the video to add a blur";
            SyncInspector();
            RefreshExportAvailability();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            VideoEditor.HideBusy();
            ShowError("Could not open video", exception.Message, exception.ToString());
            AppLogger.Error("Open failed", exception);
        }
        finally { OpenButton.IsEnabled = true; }
    }

    private async void VideoEditor_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        if (_proxyAttempted || _session.Video is null || _proxyService is null)
        {
            VideoEditor.HideBusy();
            ShowError("Preview could not play this video", "The export backend recognizes the file, but Windows playback and the compatibility preview both failed.", e.ErrorException.ToString());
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

    private void OnPreviewOpened()
    {
        VideoEditor.HideBusy();
        StatusText.Text = "Drag on the video to add a blur";
        UpdatePlayhead(TimeSpan.Zero);
    }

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

    private async Task QuickExportAsync()
    {
        if (_session.Video is null) return;
        await ExportAsync(OutputFilenameService.UniquePath(OutputFilenameService.SuggestedPath(_session.Video.Path)));
    }

    private async Task ExportAsync(string outputPath)
    {
        if (_session.Video is null || _ffmpeg is null || _exportCancellation is not null) return;

        // Check if there are any enabled masks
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
            ShowError("Export failed", result.ErrorMessage ?? "FFmpeg could not complete the export.", result.TechnicalDetails);
            StatusText.Text = "Export failed";
        }
    }

    private void SetEditingEnabled(bool enabled)
    {
        VideoEditor.IsEnabled = enabled;
        OpenButton.IsEnabled = enabled;
        ExportButton.IsEnabled = enabled && _session.HasVideo && _nvencStatus?.Available == true;
        MaskList.IsEnabled = enabled;
    }

    private void CancelExport_Click(object sender, RoutedEventArgs e)
    {
        ProgressDetailText.Text = "Cancelling and removing the incomplete file…";
        _exportCancellation?.Cancel();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePlayback();
    private void TogglePlayback() { if (!_session.HasVideo) return; VideoEditor.TogglePlayback(); PlayButton.Content = VideoEditor.IsPlaying ? "\uE769" : "\uE768"; }
    private void SeekBack_Click(object sender, RoutedEventArgs e) => SeekBy(TimeSpan.FromSeconds(-1));
    private void SeekForward_Click(object sender, RoutedEventArgs e) => SeekBy(TimeSpan.FromSeconds(1));

    private void SeekBy(TimeSpan delta)
    {
        if (_session.Video is null || !VideoEditor.IsMediaOpened) return;
        var target = VideoEditor.Position + delta;
        target = target < TimeSpan.Zero ? TimeSpan.Zero : target > _session.Video.Duration ? _session.Video.Duration : target;
        VideoEditor.Position = target;
        UpdatePlayhead(target);
    }

    private void DuplicateSelectedMask()
    {
        if (_session.SelectedRegion is null) return;
        var original = _session.SelectedRegion;
        var bounds = original.Bounds;
    // Offset slightly so it's visible
        bounds = new NormalizedRect(
            Math.Min(bounds.X + 0.02, 0.95 - bounds.Width),
            Math.Min(bounds.Y + 0.02, 0.95 - bounds.Height),
            bounds.Width,
            bounds.Height);
        var before = _session.Capture();
        var duplicate = _session.AddRegion(bounds, original.Strength);
        duplicate.TimingMode = original.TimingMode;
        duplicate.Start = original.Start;
        duplicate.End = original.End;
        duplicate.Enabled = original.Enabled;
        _history.Record(before, _session.Capture());
        StatusText.Text = "Mask duplicated";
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

    private void CopyCurrentTimecode()
    {
        try
        {
            Clipboard.SetText(Timecode.Format(_session.CurrentTime));
            StatusText.Text = "Timecode copied to clipboard";
        }
        catch { StatusText.Text = "Could not copy to clipboard"; }
    }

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
        if (_syncingTimeline || !_scrubbing) return;
        var value = TimeSpan.FromSeconds(e.NewValue);
        VideoEditor.Position = value;
        UpdatePlayhead(value, false);
    }

    private void SeekSlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        SeekBy(TimeSpan.FromSeconds(e.Delta > 0 ? .1 : -.1));
        e.Handled = true;
    }

    private void UpdatePlayhead(TimeSpan value, bool updateSlider = true)
    {
        if (_session.Video is null) return;
        value = value < TimeSpan.Zero ? TimeSpan.Zero : value > _session.Video.Duration ? _session.Video.Duration : value;
        _session.CurrentTime = value;
        VideoEditor.SetPlayhead(value);
        CurrentTimeText.Text = Timecode.Format(value);
        if (updateSlider)
        {
            _syncingTimeline = true;
            SeekSlider.Value = value.TotalSeconds;
            _syncingTimeline = false;
        }
        UpdateTimelineScrubber();
    }

    private void DeleteMask_Click(object sender, RoutedEventArgs e) => DeleteSelectedMask();
    private void DuplicateMask_Click(object sender, RoutedEventArgs e) => DuplicateSelectedMask();
    private void DeleteSelectedMask()
    {
        if (_session.SelectedRegion is null) return;

        // Confirm deletion if mask has custom timing
        if (_session.SelectedRegion.TimingMode == MaskTimingMode.CustomRange)
        {
            var result = MessageBox.Show(this,
                $"Delete \"{_session.SelectedRegion.Name}\" with custom timing ({Timecode.Format(_session.SelectedRegion.Start)} – {Timecode.Format(_session.SelectedRegion.End)})?",
                "Delete mask", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;
        }

        var before = _session.Capture();
        _session.RemoveSelected();
        _history.Record(before, _session.Capture());
        SyncInspector();
        StatusText.Text = "Mask deleted";
    }

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSessionViewModel.SelectedRegion)) SyncInspector();
        if (e.PropertyName == nameof(EditorSessionViewModel.HasEnabledRegions)) RefreshExportAvailability();
    }

    private void SyncInspector()
    {
        _syncingInspector = true;
        var region = _session.SelectedRegion;
        NoSelectionPanel.Visibility = region is null ? Visibility.Visible : Visibility.Collapsed;
        SelectionPanel.Visibility = region is null ? Visibility.Collapsed : Visibility.Visible;
        if (region is not null)
        {
            EnabledCheck.IsChecked = region.Enabled;
            SelectTag(StrengthCombo, region.Strength.ToString());
            SelectTag(TimingCombo, region.TimingMode.ToString());
            CustomTimingPanel.Visibility = region.TimingMode == MaskTimingMode.CustomRange ? Visibility.Visible : Visibility.Collapsed;
            StartText.Text = Timecode.Format(region.Start);
            EndText.Text = Timecode.Format(region.End);
            UpdateTimelineScrubber();

            // Show timeline scrubber row when custom range is selected
            TimelineScrubberRow.Visibility = region.TimingMode == MaskTimingMode.CustomRange ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            TimelineScrubberRow.Visibility = Visibility.Collapsed;
        }
        DeleteButton.IsEnabled = region is not null;
        DuplicateButton.IsEnabled = region is not null;
        _syncingInspector = false;
    }

    private void StrengthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingInspector || _session.SelectedRegion is null) return;
        if (Enum.TryParse<BlurStrength>(SelectedTag(StrengthCombo), out var strength))
            CommitRegionChange(region => region.Strength = strength);
    }

    private void TimingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingInspector || _session.SelectedRegion is null) return;
        if (Enum.TryParse<MaskTimingMode>(SelectedTag(TimingCombo), out var mode))
        {
            CommitRegionChange(region =>
            {
                region.TimingMode = mode;
                if (mode == MaskTimingMode.CustomRange && region.End == TimeSpan.Zero) region.End = _session.Video?.Duration ?? TimeSpan.Zero;
            });
            SyncInspector();
        }
    }

    private void EnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingInspector || _session.SelectedRegion is null) return;
        CommitRegionChange(region => region.Enabled = EnabledCheck.IsChecked == true);
        RefreshExportAvailability();
    }

    private void TimeText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CommitTimeFields();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void TimeText_LostFocus(object sender, RoutedEventArgs e) { if (!_syncingInspector) CommitTimeFields(); }

    private void CommitTimeFields()
    {
        if (_session.SelectedRegion is null || _session.Video is null) return;
        if (!Timecode.TryParse(StartText.Text, out var start) || !Timecode.TryParse(EndText.Text, out var end))
        {
            StatusText.Text = "Use a time such as 00:00:03.200";
            SyncInspector();
            return;
        }
        start = start > _session.Video.Duration ? _session.Video.Duration : start;
        end = end > _session.Video.Duration ? _session.Video.Duration : end;
        if (start > end)
        {
            StatusText.Text = "Mask start must be at or before its end";
            SyncInspector();
            return;
        }
        CommitRegionChange(region => { region.Start = start; region.End = end; region.TimingMode = MaskTimingMode.CustomRange; });
        SyncInspector();
    }

    private void SetStart_Click(object sender, RoutedEventArgs e) => SetSelectedStart();
    private void SetEnd_Click(object sender, RoutedEventArgs e) => SetSelectedEnd();
    private void SetSelectedStart()
    {
        if (_session.SelectedRegion is null) return;
        var value = _session.CurrentTime > _session.SelectedRegion.End ? _session.SelectedRegion.End : _session.CurrentTime;
        CommitRegionChange(region => { region.Start = value; region.TimingMode = MaskTimingMode.CustomRange; });
        SyncInspector();
    }
    private void SetSelectedEnd()
    {
        if (_session.SelectedRegion is null) return;
        var value = _session.CurrentTime < _session.SelectedRegion.Start ? _session.SelectedRegion.Start : _session.CurrentTime;
        CommitRegionChange(region => { region.End = value; region.TimingMode = MaskTimingMode.CustomRange; });
        SyncInspector();
    }

    private void CommitRegionChange(Action<BlurRegion> change)
    {
        if (_session.SelectedRegion is null) return;
        var before = _session.Capture();
        change(_session.SelectedRegion);
        _history.Record(before, _session.Capture());
    }

    private void CommitPendingEdit()
    {
        if (_pendingEdit is null) return;
        _history.Record(_pendingEdit, _session.Capture());
        _pendingEdit = null;
        SyncInspector();
        var count = _session.Regions.Count;
        StatusText.Text = count == 0 ? "All masks removed" : $"{count} blur mask{(count == 1 ? string.Empty : "s")}";
    }

    private void Undo()
    {
        var snapshot = _history.Undo();
        if (snapshot is null) return;
        _session.Apply(snapshot);
        SyncInspector();
        StatusText.Text = "Undo";
    }
    private void Redo()
    {
        var snapshot = _history.Redo();
        if (snapshot is null) return;
        _session.Apply(snapshot);
        SyncInspector();
        StatusText.Text = "Redo";
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var oldPath = _settings.FfmpegOverride;
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        ThemeService.Apply(_settings.Theme);
        WindowChromeService.Apply(this, ThemeService.IsDark(_settings.Theme));
        VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
        if (!string.Equals(oldPath, _settings.FfmpegOverride, StringComparison.OrdinalIgnoreCase)) await InitializeToolsAsync();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox or ComboBox) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Control) && modifiers.HasFlag(ModifierKeys.Shift) && e.Key == Key.E)
        { _ = QuickExportAsync(); e.Handled = true; return; }
        if (modifiers.HasFlag(ModifierKeys.Control) && modifiers.HasFlag(ModifierKeys.Shift) && e.Key == Key.Z)
        { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key == Key.O) { Open_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key is Key.E or Key.S) { Export_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key == Key.Z) { Undo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key == Key.Y) { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key == Key.D) { DuplicateSelectedMask(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && e.Key == Key.C) { CopyCurrentTimecode(); e.Handled = true; return; }
        if (!_session.HasVideo) return;

        var seekAmount = modifiers.HasFlag(ModifierKeys.Control)
            ? TimeSpan.FromSeconds(1 / Math.Max(1, _session.Video?.FrameRate ?? 30))
            : modifiers.HasFlag(ModifierKeys.Shift) ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(1);
        switch (e.Key)
        {
            case Key.Space: TogglePlayback(); e.Handled = true; break;
            case Key.Left: SeekBy(-seekAmount); e.Handled = true; break;
            case Key.Right: SeekBy(seekAmount); e.Handled = true; break;
            case Key.Home: VideoEditor.Position = TimeSpan.Zero; UpdatePlayhead(TimeSpan.Zero); e.Handled = true; break;
            case Key.End when _session.Video is not null: VideoEditor.Position = _session.Video.Duration; UpdatePlayhead(_session.Video.Duration); e.Handled = true; break;
            case Key.Delete or Key.Back: DeleteSelectedMask(); e.Handled = true; break;
            case Key.Escape: _session.SelectedRegion = null; e.Handled = true; break;
            case Key.B: VideoEditor.Focus(); StatusText.Text = "Blur tool active — drag on the video"; e.Handled = true; break;
            case Key.I: SetSelectedStart(); e.Handled = true; break;
            case Key.O: SetSelectedEnd(); e.Handled = true; break;
            case Key.Tab when modifiers == ModifierKeys.Shift: SelectPreviousMask(); e.Handled = true; break;
            case Key.Tab when modifiers == ModifierKeys.None: SelectNextMask(); e.Handled = true; break;
        }
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.FirstOrDefault(File.Exists) is { } file)
            await OpenVideoAsync(file);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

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

    private void RefreshExportAvailability()
    {
        var hasBlurMasks = _session.HasEnabledRegions;
        ExportButton.IsEnabled = _session.HasVideo && _nvencStatus?.Available == true && _exportCancellation is null && hasBlurMasks;
        if (_session.HasVideo && !hasBlurMasks && _exportCancellation is null)
        {
            StatusText.Text = "Add at least one blur mask to export";
        }
    }
    private Brush FindBrush(string name) => (Brush)FindResource(name);
    private static string? SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString();
    private static void SelectTag(ComboBox box, string value) => box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));
    private static bool IsOnScreen(double left, double top) => left >= SystemParameters.VirtualScreenLeft - 100 && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && top >= SystemParameters.VirtualScreenTop - 100 && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

    private static void ShowInExplorer(string path)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        start.ArgumentList.Add("/select,");
        start.ArgumentList.Add(path);
        Process.Start(start);
    }

    private void UpdateTimelineScrubber()
    {
        if (_session.Video is null || _session.SelectedRegion is null || TimelineScrubber.ActualWidth <= 0) return;

        var duration = _session.Video.Duration.TotalSeconds;
        if (duration <= 0) return;

        var width = TimelineScrubber.ActualWidth;
        var start = _session.SelectedRegion.Start.TotalSeconds;
        var end = _session.SelectedRegion.End.TotalSeconds;
        var current = _session.CurrentTime.TotalSeconds;

        var startX = (start / duration) * width;
        var endX = (end / duration) * width;
        var currentX = (current / duration) * width;

        // Position the active range
        Canvas.SetLeft(TimelineActiveRange, startX);
        TimelineActiveRange.Width = Math.Max(0, endX - startX);

        // Position the handles (centered on their position)
        Canvas.SetLeft(TimelineStartHandle, Math.Max(0, startX - 4));
        Canvas.SetLeft(TimelineEndHandle, Math.Min(width - 8, endX - 4));

        // Position the playhead
        Canvas.SetLeft(TimelinePlayhead, Math.Max(0, currentX - 1));

        // Update labels
        TimelineStartLabel.Text = Timecode.Format(_session.SelectedRegion.Start);
        TimelineEndLabel.Text = Timecode.Format(_session.SelectedRegion.End);
    }

    private void TimelineScrubber_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_session.Video is null || _session.SelectedRegion is null) return;

        var pos = e.GetPosition(TimelineScrubber);
        var width = TimelineScrubber.ActualWidth;
        var duration = _session.Video.Duration.TotalSeconds;

        var startX = (_session.SelectedRegion.Start.TotalSeconds / duration) * width;
        var endX = (_session.SelectedRegion.End.TotalSeconds / duration) * width;

        // Check if clicking on start handle (with expanded hit area)
        if (Math.Abs(pos.X - startX) <= 12)
        {
            _timelineDragHandle = TimelineHandle.Start;
            _timelineDragStartX = pos.X;
            _timelineDragOriginalStart = _session.SelectedRegion.Start;
            _timelineDragOriginalEnd = _session.SelectedRegion.End;
            TimelineScrubber.CaptureMouse();
            e.Handled = true;
            return;
        }

        // Check if clicking on end handle (with expanded hit area)
        if (Math.Abs(pos.X - endX) <= 12)
        {
            _timelineDragHandle = TimelineHandle.End;
            _timelineDragStartX = pos.X;
            _timelineDragOriginalStart = _session.SelectedRegion.Start;
            _timelineDragOriginalEnd = _session.SelectedRegion.End;
            TimelineScrubber.CaptureMouse();
            e.Handled = true;
            return;
        }

        // Check if clicking in the active range (to drag both handles)
        if (pos.X >= startX && pos.X <= endX)
        {
            _timelineDragHandle = TimelineHandle.Range;
            _timelineDragStartX = pos.X;
            _timelineDragOriginalStart = _session.SelectedRegion.Start;
            _timelineDragOriginalEnd = _session.SelectedRegion.End;
            TimelineScrubber.CaptureMouse();
            e.Handled = true;
            return;
        }

        _timelineDragHandle = TimelineHandle.None;
    }

    private void TimelineScrubber_MouseMove(object sender, MouseEventArgs e)
    {
        if (_timelineDragHandle == TimelineHandle.None || _session.Video is null || _session.SelectedRegion is null)
        {
            // Update cursor based on hover position
            if (_session.SelectedRegion is not null && _session.Video is not null)
            {
                var pos = e.GetPosition(TimelineScrubber);
                var width = TimelineScrubber.ActualWidth;
                var durationSeconds = _session.Video.Duration.TotalSeconds;
                var startX = (_session.SelectedRegion.Start.TotalSeconds / durationSeconds) * width;
                var endX = (_session.SelectedRegion.End.TotalSeconds / durationSeconds) * width;

                if (Math.Abs(pos.X - startX) <= 12 || Math.Abs(pos.X - endX) <= 12)
                {
                    TimelineScrubber.Cursor = Cursors.SizeWE;
                }
                else if (pos.X >= startX && pos.X <= endX)
                {
                    TimelineScrubber.Cursor = Cursors.SizeAll;
                }
                else
                {
                    TimelineScrubber.Cursor = Cursors.Arrow;
                }
            }
            return;
        }

        var position = e.GetPosition(TimelineScrubber);
        var scrubberWidth = TimelineScrubber.ActualWidth;
        var duration = _session.Video.Duration;
        var delta = position.X - _timelineDragStartX;
        var deltaTime = TimeSpan.FromSeconds((delta / scrubberWidth) * duration.TotalSeconds);

        // Check if Shift is held for snapping to playhead
        var snapToPlayhead = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var snapThreshold = TimeSpan.FromMilliseconds(500); // Snap if within 500ms

        switch (_timelineDragHandle)
        {
            case TimelineHandle.Start:
                var newStart = _timelineDragOriginalStart + deltaTime;
                newStart = newStart < TimeSpan.Zero ? TimeSpan.Zero : newStart;
                newStart = newStart > _session.SelectedRegion.End ? _session.SelectedRegion.End : newStart;

                // Snap to playhead if close enough
                if (snapToPlayhead && Math.Abs((newStart - _session.CurrentTime).TotalMilliseconds) < snapThreshold.TotalMilliseconds)
                {
                    newStart = _session.CurrentTime;
                    if (newStart > _session.SelectedRegion.End) newStart = _session.SelectedRegion.End;
                }

                _session.SelectedRegion.Start = newStart;
                StartText.Text = Timecode.Format(newStart);
                break;

            case TimelineHandle.End:
                var newEnd = _timelineDragOriginalEnd + deltaTime;
                newEnd = newEnd > duration ? duration : newEnd;
                newEnd = newEnd < _session.SelectedRegion.Start ? _session.SelectedRegion.Start : newEnd;

                // Snap to playhead if close enough
                if (snapToPlayhead && Math.Abs((newEnd - _session.CurrentTime).TotalMilliseconds) < snapThreshold.TotalMilliseconds)
                {
                    newEnd = _session.CurrentTime;
                    if (newEnd < _session.SelectedRegion.Start) newEnd = _session.SelectedRegion.Start;
                }

                _session.SelectedRegion.End = newEnd;
                EndText.Text = Timecode.Format(newEnd);
                break;

            case TimelineHandle.Range:
                var rangeDuration = _timelineDragOriginalEnd - _timelineDragOriginalStart;
                var rangeStart = _timelineDragOriginalStart + deltaTime;
                var rangeEnd = _timelineDragOriginalEnd + deltaTime;

                // Clamp to bounds
                if (rangeStart < TimeSpan.Zero)
                {
                    rangeStart = TimeSpan.Zero;
                    rangeEnd = rangeDuration;
                }
                else if (rangeEnd > duration)
                {
                    rangeEnd = duration;
                    rangeStart = duration - rangeDuration;
                }

                _session.SelectedRegion.Start = rangeStart;
                _session.SelectedRegion.End = rangeEnd;
                StartText.Text = Timecode.Format(rangeStart);
                EndText.Text = Timecode.Format(rangeEnd);
                break;
        }

        UpdateTimelineScrubber();

        // Show/hide snap hint
        if (snapToPlayhead && (_timelineDragHandle == TimelineHandle.Start || _timelineDragHandle == TimelineHandle.End))
        {
            TimelineHintText.Text = "⚡ Snapping";
            TimelineHintText.Foreground = FindBrush("AccentBrush");
        }
        else if (_timelineDragHandle != TimelineHandle.None)
        {
            TimelineHintText.Text = "Shift: snap";
            TimelineHintText.Foreground = FindBrush("MutedTextBrush");
        }
    }

    private void TimelineScrubber_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_timelineDragHandle != TimelineHandle.None && _session.SelectedRegion is not null)
        {
            // Commit the change to history
            CommitRegionChange(region =>
            {
                region.Start = _session.SelectedRegion.Start;
                region.End = _session.SelectedRegion.End;
                region.TimingMode = MaskTimingMode.CustomRange;
            });
        }

        _timelineDragHandle = TimelineHandle.None;
        TimelineScrubber.ReleaseMouseCapture();
        TimelineScrubber.Cursor = Cursors.Arrow;
    }

    private void TimelineScrubber_MouseLeave(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released)
        {
            _timelineDragHandle = TimelineHandle.None;
            TimelineScrubber.ReleaseMouseCapture();
            TimelineScrubber.Cursor = Cursors.Arrow;
        }
    }
}
