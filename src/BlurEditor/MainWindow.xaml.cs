using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;
using BlurEditor.ViewModels;
using Microsoft.Win32;

namespace BlurEditor;

/// <summary>
/// Composition root. This file owns construction/wiring, window lifecycle, settings, theme,
/// file open + recent files, drag/drop and keyboard routing. Playback, mask editing, clip editing and export
/// live in the sibling partial files (MainWindow.Playback.cs, MainWindow.Masks.cs, MainWindow.Clip.cs, MainWindow.Export.cs).
/// </summary>
public partial class MainWindow : Window
{
    private const string AppTitle = "BlurEditor";
    public const double MaskRowHeight = 34;
    private const double RecentMenuItemMaxWidth = 360;
    private static readonly TimeSpan PlaybackTickInterval = TimeSpan.FromMilliseconds(1000d / 30);
    private static readonly TimeSpan PreviewOpenTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan StatusErrorResetDelay = TimeSpan.FromSeconds(6);

    private readonly AppSettings _settings;
    private readonly string? _initialPath;
    private readonly EditorSessionViewModel _session = new();
    private readonly UndoRedoService _history = new();
    private readonly FfmpegLocator _locator = new();
    private readonly DispatcherTimer _playbackTimer;
    private readonly DispatcherTimer _statusResetTimer;
    // Services replaced by an FFmpeg-path change are kept alive (media may still be playing a proxy they made) and disposed at close.
    private readonly List<PreviewProxyService> _retiredProxyServices = [];
    private FfmpegInstallation? _ffmpeg;
    private NvencStatus? _nvencStatus;
    private PreviewProxyService? _proxyService;
    private CancellationTokenSource? _openCancellation;
    private CancellationTokenSource? _exportCancellation;
    private EditorSnapshot? _pendingEdit;
    /// <summary>Fingerprint of the masks and cuts in the last successful export of this video.</summary>
    private string? _exportedWork;
    private bool _proxyAttempted;
    private bool _proxyInProgress;
    private bool _openingVideo;
    private bool _closing;
    // True after Tab navigation until the next mouse press: a control reached by keyboard keeps the keys it uses itself
    // (Windows convention), one that was just clicked does not (Space must still play/pause).
    private bool _keyboardNavigating;
    private string? _completedOutput;

    public MainWindow(AppSettings settings, string? initialPath)
    {
        InitializeComponent();
        _settings = settings;
        _initialPath = initialPath;
        DataContext = _session;

        VideoEditor.Attach(_session);
        VideoEditor.DefaultStrength = settings.DefaultBlurStrength;
        VideoEditor.EditStarting += (_, _) => BeginPendingEdit();
        VideoEditor.EditCommitted += (_, _) => CommitPendingEdit();
        VideoEditor.SelectionChanged += (_, _) => SyncSelectionUi();
        VideoEditor.MediaOpened += (_, _) => OnPreviewOpened();
        VideoEditor.MediaFailed += VideoEditor_MediaFailed;
        VideoEditor.PlaybackEnded += (_, _) => OnPlaybackEnded();
        Timeline.ScrubStarted += Timeline_ScrubStarted;
        Timeline.ScrubCompleted += Timeline_ScrubCompleted;
        VideoEditor.RegionDoubleClicked += (_, region) => { _session.SelectedRegion = region; Inspector.FocusName(); };
        _session.PropertyChanged += Session_PropertyChanged;
        PreviewMouseDown += (_, _) => _keyboardNavigating = false;
        _session.Regions.CollectionChanged += (_, _) =>
        {
            Inspector.HasMasks = _session.Regions.Count > 0;
            // Reserve up to three full rows above the inspector. Larger lists scroll independently.
            MaskList.Height = Math.Min(3, _session.Regions.Count) * MaskRowHeight;
        };
        _session.Clip.Changed += Clip_Changed;
        _history.Changed += (_, _) => RefreshHistoryButtons();
        StartView.SetRecentFiles(settings.RecentFiles);
        WindowChromeService.Attach(this);

        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (settings.WindowLeft is { } left && settings.WindowTop is { } top && IsOnScreen(left, top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;

        _playbackTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = PlaybackTickInterval };
        _playbackTimer.Tick += (_, _) => PlaybackTick();
        _statusResetTimer = new DispatcherTimer { Interval = StatusErrorResetDelay };
        _statusResetTimer.Tick += (_, _) => { _statusResetTimer.Stop(); StatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush"); };
        SyncQualityMenu();
        SyncSelectionUi();
        RefreshHistoryButtons();
        RefreshExportAvailability();
    }

    private bool IsExporting => _exportCancellation is not null;

    // ---------------------------------------------------------------- lifecycle

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _playbackTimer.Start();
        AppLogger.Info($"BlurEditor {Assembly.GetExecutingAssembly().GetName().Version} started");
        // FFmpeg is located right away; only the encoder check takes a moment, and opening a video does not depend on it.
        var encoderCheck = InitializeToolsAsync();
        if (File.Exists(_initialPath)) await OpenVideoAsync(_initialPath);
        else if (!string.IsNullOrWhiteSpace(_initialPath))
            ShowError("Could not open video", "The file passed on the command line does not exist.", _initialPath);
        await encoderCheck;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (IsExporting)
        {
            if (_closeAfterExport) { e.Cancel = true; return; }
            var result = MessageBox.Show(this, "Export is in progress. Closing will cancel the export. Continue?",
                "Export in progress", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) { e.Cancel = true; return; }
            // The encoder can finish while the confirmation dialog runs its nested message loop.
            if (IsExporting)
            {
                e.Cancel = true;
                _closeAfterExport = true;
                RequestExportCancellation();
                return; // ExportAsync closes the window once FFmpeg and the staging file are released.
            }
        }
        else if (!_closeAfterExport && !ConfirmDiscardingWork("Close BlurEditor?", "Close anyway?"))
        {
            e.Cancel = true;
            return;
        }

        _closing = true;
        CancelOpenRequest();
        _exportCancellation?.Cancel();
        _playbackTimer.Stop();
        _pendingSeek = null;
        _statusResetTimer.Stop();
        // Release the media file first: a proxy that is still open in the MediaElement cannot be deleted.
        VideoEditor.ClearMedia();
        // Proxy services are disposed only here, at app close, so a proxy that is still playing is never deleted mid-session.
        _proxyService?.Dispose();
        _proxyService = null;
        foreach (var retired in _retiredProxyServices) retired.Dispose();
        _retiredProxyServices.Clear();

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
        _nvencStatus = null;
        SetEncoderStatus("Checking encoder…", "MutedTextBrush");
        var location = _locator.Locate(_settings.FfmpegOverride);
        if (!location.Success)
        {
            _ffmpeg = null;
            SetEncoderStatus("FFmpeg missing", "DangerBrush");
            ShowError("FFmpeg is required", location.Error!, string.Empty, showMediaSettings: true);
            RefreshExportAvailability();
            return;
        }

        var installation = location.Installation!;
        _ffmpeg = installation;
        RefreshExportAvailability();
        if (_proxyService is not null && !string.Equals(_proxyService.FfmpegPath, installation.FfmpegPath, StringComparison.OrdinalIgnoreCase))
        {
            _retiredProxyServices.Add(_proxyService);
            _proxyService = null;
        }
        _proxyService ??= new PreviewProxyService(installation);
        AppLogger.Info($"Using FFmpeg: {installation.FfmpegPath} (bundled={installation.IsBundled})");
        NvencStatus status;
        try
        {
            status = await new NvencCapabilityService(installation).CheckAsync();
        }
        catch (Exception exception)
        {
            status = new NvencStatus(false, "Encoder check failed", exception.ToString());
        }
        // A newer Settings change may have started a check of a different installation.
        if (_closing || !ReferenceEquals(_ffmpeg, installation)) return;
        ApplyEncoderStatus(status);
        RefreshExportAvailability();
    }

    private void ApplyEncoderStatus(NvencStatus status)
    {
        _nvencStatus = status;
        SetEncoderStatus(status.Summary, status.Available ? "SuccessBrush" : "DangerBrush");
        if (!status.Available)
            ShowError("NVIDIA HEVC unavailable", status.Summary, status.Details, showMediaSettings: true);
        else if (ErrorPanel.Visibility == Visibility.Visible && ConfigureToolsButton.Visibility == Visibility.Visible)
            HideExportPanel();
    }

    /// <summary>The encoder pill: a resource *reference* for the dot so a theme swap recolours it too. (Shapes is not imported: its Path would clash with System.IO.Path.)</summary>
    private void SetEncoderStatus(string text, string brushKey)
    {
        NvencText.Text = text;
        NvencDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, brushKey);
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var oldPath = _settings.FfmpegOverride;
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (ReferenceEquals(sender, ConfigureToolsButton))
            dialog.Loaded += (_, _) => dialog.FocusMediaTools();
        if (dialog.ShowDialog() != true) return;
        ThemeService.Apply(_settings.Theme);   // raises ThemeService.Changed, which also repaints the title bars
        VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
        SyncQualityMenu();
        if (_ffmpeg is null || _nvencStatus is { Available: false } ||
            !string.Equals(oldPath, _settings.FfmpegOverride, StringComparison.OrdinalIgnoreCase))
            await InitializeToolsAsync();
    }

    // ---------------------------------------------------------------- open + recent files

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        // Reached by Ctrl+O as well as the button, so the guard lives here and not on the button state.
        if (IsExporting)
        {
            SetStatus("An export is already running");
            return;
        }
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
        if (_closing) return;
        // Open/Recent are disabled during an export, but drag & drop is not: loading another video mid-export
        // would clear the masks and re-point the progress callback at a different duration.
        if (IsExporting)
        {
            SetStatus("Finish or cancel the export before opening another video");
            return;
        }
        if (_ffmpeg is null || _proxyService is not { } previewService)
        {
            ShowError("FFmpeg is required", "Choose the folder containing ffmpeg.exe and ffprobe.exe.", string.Empty, showMediaSettings: true);
            return;
        }
        if (!ConfirmDiscardingWork("Replace current edit?", "Open the other video anyway?")) return;

        VideoEditor.CancelInteraction();
        _scrubbing = false;
        _resumeAfterScrub = false;
        _pendingSeek = null;
        CancelOpenRequest();
        var request = new CancellationTokenSource();
        _openCancellation = request;
        var token = request.Token;
        _openingVideo = true;
        RefreshExportAvailability();
        _proxyInProgress = false;
        VideoEditor.Pause();
        VideoEditor.ShowBusy("Reading video details…");
        OpenButton.IsEnabled = false;
        RecentButton.IsEnabled = false;
        SetStatus("Opening video…");
        HideExportPanel();
        try
        {
            var fullPath = Path.GetFullPath(path);
            var metadata = await new FfprobeService(_ffmpeg).ProbeAsync(fullPath, token);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_openCancellation, request)) return;
            VideoEditor.ClearMedia();
            _hadExportableWork = false;   // a fresh session is not a "work removed" transition
            _session.Load(metadata);
            EditMode.IsChecked = true;
            _history.Clear();
            _pendingEdit = null;
            _exportedWork = null;
            _proxyAttempted = false;
            VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
            _syncingSlider = true;
            SeekSlider.Maximum = Math.Max(0.001, metadata.Duration.TotalSeconds);
            SeekSlider.Value = 0;
            _syncingSlider = false;
            Timeline.Duration = metadata.Duration;
            Timeline.Position = TimeSpan.Zero;
            Inspector.Duration = metadata.Duration;
            Inspector.Video = metadata;
            DurationText.Text = Timecode.Format(metadata.Duration);
            CurrentTimeText.Text = Timecode.Format(TimeSpan.Zero);
            FileNameText.Text = Path.GetFileName(fullPath);
            MetadataText.Text = $"{metadata.ResolutionLabel}  ·  {metadata.FrameRateLabel}  ·  {metadata.VideoCodec.ToUpperInvariant()}  ·  {metadata.AudioLabel}";
            UpdateWindowTitle();
            if (_settings.RememberFolders) _settings.LastOpenDirectory = Path.GetDirectoryName(fullPath);
            AddRecentFile(fullPath);
            SetStatus("Drag on the video to add a blur");
            SyncSelectionUi();
            RefreshExportAvailability();
#if DEBUG
            SeedSmokeSession();
#endif
            if (metadata.NeedsPreviewProxy)
            {
                // MediaElement cannot select a stream, and it misplaces frames in some files. Show the pictures, at the
                // times, that the export filters will receive.
                _ = PreparePreviewProxyAsync(metadata, previewService, request);
            }
            else
            {
                VideoEditor.LoadOriginal(metadata);
                _ = WatchPreviewOpenAsync(token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (!ReferenceEquals(_openCancellation, request)) return;
            VideoEditor.HideBusy();
            ShowError("Could not open video", exception.Message, exception.ToString());
            AppLogger.Error("Open failed", exception);
        }
        finally
        {
            if (ReferenceEquals(_openCancellation, request))
            {
                _openingVideo = false;
                OpenButton.IsEnabled = true;
                RecentButton.IsEnabled = true;
                RefreshExportAvailability();
            }
        }
    }

    /// <summary>Masks and cuts live only in this window. Asks before dropping any that were changed since the last successful export.</summary>
    private bool ConfirmDiscardingWork(string title, string question)
    {
        if (_session.Regions.Count == 0 && !ClipModel.HasEdits && !ClipModel.HasCuts) return true;
        if (_session.Capture().Fingerprint == _exportedWork) return true;
        return MessageBox.Show(this, $"Your masks and cuts have not been exported and will be lost. {question}", title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void CancelOpenRequest()
    {
        var request = _openCancellation;
        _openCancellation = null;
        request?.Cancel();
        request?.Dispose();
    }

    private void UpdateWindowTitle() =>
        Title = _session.Video is { } video ? $"{Path.GetFileName(video.Path)} — {AppTitle}" : AppTitle;

    /// <summary>
    /// MediaElement occasionally raises neither MediaOpened nor MediaFailed. Don't leave the busy overlay up forever:
    /// after a grace period, fall back to the compatibility proxy once, then to an inline error.
    /// </summary>
    private async Task WatchPreviewOpenAsync(CancellationToken token)
    {
        var watchingProxy = _proxyAttempted;
        try { await Task.Delay(PreviewOpenTimeout, token); }
        catch (OperationCanceledException) { return; }
        if (token.IsCancellationRequested || _closing || VideoEditor.IsMediaOpened || _session.Video is null || _proxyInProgress) return;
        if (watchingProxy != _proxyAttempted) return;   // the original failed in the meantime; its copy has a watch of its own
        await HandlePreviewFailureAsync($"The Windows media pipeline raised neither MediaOpened nor MediaFailed within {PreviewOpenTimeout.TotalSeconds:0} seconds.");
    }

    private void AddRecentFile(string fullPath)
    {
        _settings.RecentFiles.RemoveAll(existing => string.Equals(existing, fullPath, StringComparison.OrdinalIgnoreCase));
        _settings.RecentFiles.Insert(0, fullPath);
        if (_settings.RecentFiles.Count > AppSettings.MaxRecentFiles)
            _settings.RecentFiles.RemoveRange(AppSettings.MaxRecentFiles, _settings.RecentFiles.Count - AppSettings.MaxRecentFiles);
        SaveRecentFiles();
    }

    private void RemoveRecentFile(string path)
    {
        if (_settings.RecentFiles.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)) > 0)
            SaveRecentFiles();
    }

    private void ClearRecent_Click(object sender, RoutedEventArgs e)
    {
        _settings.RecentFiles.Clear();
        SaveRecentFiles();
        SetStatus("Recent videos cleared");
    }

    private void SaveRecentFiles()
    {
        StartView.SetRecentFiles(_settings.RecentFiles);
        SettingsService.Save(_settings);
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RecentButton, Placement = PlacementMode.Bottom };
        if (_settings.RecentFiles.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
        }
        else
        {
            foreach (var path in _settings.RecentFiles)
            {
                // Header is a TextBlock so underscores in file names are not treated as access keys.
                var item = new MenuItem
                {
                    Header = new TextBlock { Text = Path.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = RecentMenuItemMaxWidth },
                    ToolTip = path,
                    Tag = path
                };
                item.Click += RecentItem_Click;
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear recent videos" };
            clear.Click += ClearRecent_Click;
            menu.Items.Add(clear);
        }
        menu.IsOpen = true;
    }

    private async void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string path }) await OpenRecentAsync(path);
    }

    private async void StartView_RecentRequested(object? sender, string path) => await OpenRecentAsync(path);

    private async Task OpenRecentAsync(string path)
    {
        if (!File.Exists(path))
        {
            RemoveRecentFile(path);
            SetStatus($"{Path.GetFileName(path)} is no longer available — removed from recent files", isError: true);
            return;
        }
        await OpenVideoAsync(path);
    }

    // ---------------------------------------------------------------- drag & drop

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        if (files.FirstOrDefault(File.Exists) is not { } file)
        {
            SetStatus("Drop a video file, not a folder", isError: true);
            return;
        }
        // The window the file came from stays frozen until this handler returns, so let it finish before asking anything.
        await Dispatcher.Yield();
        await OpenVideoAsync(file);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !IsExporting && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // ---------------------------------------------------------------- keyboard routing

    /// <summary>Tab/Shift+Tab cycle masks only while focus is inside the stage or the mask list, never from other controls.</summary>
    private bool CanCycleMasksWithTab => _session.Regions.Count > 0 && (VideoEditor.IsKeyboardFocusWithin || MaskList.IsKeyboardFocusWithin);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab) _keyboardNavigating = true;
        var focused = Keyboard.FocusedElement;
        if (focused is TextBox or PasswordBox) return;
        if (IsInsideOpenDropDown(focused as DependencyObject)) return;
        var modifiers = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Alt combinations belong to Windows (Alt+Space opens the system menu, Alt+F4 closes) — never to editing.
        if (modifiers.HasFlag(ModifierKeys.Alt)) return;
        var plain = modifiers == ModifierKeys.None;
        // A control reached with Tab keeps the keys it uses itself: a drop-down all of them, a button Space, a check box or
        // segmented radio also the arrows (group navigation). After a mouse click they stay with the video: whoever clicks
        // Pixelate or Preview wants to press Space next. A slider always keeps the arrows and Home/End for its own value.
        if (_keyboardNavigating && focused is ComboBox) return;
        if (plain && _keyboardNavigating && focused is ButtonBase && key == Key.Space) return;
        if (plain && _keyboardNavigating && focused is ToggleButton && key is Key.Left or Key.Right or Key.Up or Key.Down) return;
        if (plain && focused is Slider && key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End) return;

        // One action per press for keys that toggle, create or delete: holding Delete would otherwise remove mask after mask.
        if (e.IsRepeat && key is Key.Space or Key.Delete or Key.Back or Key.C or Key.D or Key.E or Key.O or Key.P or Key.S) { e.Handled = true; return; }

        // Clipboard and transport work at all times — while exporting and while a drag is live.
        if (modifiers == ModifierKeys.Control && key == Key.C) { CopyCurrentTimecode(); e.Handled = true; return; }
        if (_session.HasVideo && HandlePlaybackKey(key, modifiers)) { e.Handled = true; return; }

        // Escape aborts a live stage drag; every other editing shortcut is ignored until the gesture (stage, timeline,
        // inspector slider — anything holding a pending snapshot or the mouse) has finished, or history would be corrupted.
        if (plain && key == Key.Escape && VideoEditor.IsInteracting) { VideoEditor.CancelInteraction(); e.Handled = true; return; }
        if (_pendingEdit is not null || VideoEditor.IsInteracting || Mouse.Captured is not null) return;

        // Open/export reach their handlers even during an export: they refuse with a status message instead of silence.
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.E) { _ = QuickExportAsync(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.O) { Open_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key is Key.E or Key.S) { Export_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (IsExporting) return;

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.Z) { Undo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.Y) { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.D) { DuplicateSelectedMask(); e.Handled = true; return; }
        if (plain && key == Key.F2)
        {
            if (_session.SelectedRegion is not null) Inspector.FocusName();
            e.Handled = true;
            return;
        }
        if (!_session.HasVideo) return;

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var (dx, dy) = key switch
            {
                Key.Left => (-1, 0),
                Key.Right => (1, 0),
                Key.Up => (0, -1),
                _ => (0, 1)
            };
            NudgeSelectedMask(dx, dy);
            e.Handled = true;
            return;
        }

        switch (key)
        {
            // A selected clip segment takes Delete; otherwise Delete removes the selected mask as before.
            case Key.Delete or Key.Back when plain && Timeline.SelectedClipSegment is not null: DeleteOrRestoreSelectedSegment(); e.Handled = true; break;
            case Key.Delete or Key.Back when plain: DeleteSelectedMask(); e.Handled = true; break;
            case Key.Escape when plain: _session.SelectedRegion = null; Timeline.SelectedSegment = null; e.Handled = true; break;
            case Key.C when plain: CutAtPlayhead(); e.Handled = true; break;
            case Key.OemOpenBrackets when plain: SetTrimStartToPlayhead(); e.Handled = true; break;
            case Key.OemCloseBrackets when plain: SetTrimEndToPlayhead(); e.Handled = true; break;
            case Key.B when plain: EditMode.IsChecked = true; VideoEditor.Focus(); SetStatus("Drag on the video to draw a mask"); e.Handled = true; break;
            case Key.P when plain:
                if (VideoEditor.CleanPreview) EditMode.IsChecked = true; else PreviewMode.IsChecked = true;
                VideoEditor.Focus();
                e.Handled = true;
                break;
            case Key.I when plain: SetSelectedStart(); e.Handled = true; break;
            case Key.O when plain: SetSelectedEnd(); e.Handled = true; break;
            case Key.Tab when modifiers == ModifierKeys.Shift && CanCycleMasksWithTab: SelectPreviousMask(); e.Handled = true; break;
            case Key.Tab when plain && CanCycleMasksWithTab: SelectNextMask(); e.Handled = true; break;
        }
    }

    /// <summary>Space, arrows (plain 1 s, Shift 5 s, Ctrl one frame), Home and End. Ctrl+Shift+arrows are a nudge, not a seek.</summary>
    private bool HandlePlaybackKey(Key key, ModifierKeys modifiers)
    {
        var plain = modifiers == ModifierKeys.None;
        var seekModifier = modifiers is ModifierKeys.None or ModifierKeys.Shift or ModifierKeys.Control;
        var seekAmount = SeekStep(modifiers);
        switch (key)
        {
            case Key.Space when plain: TogglePlayback(); return true;
            case Key.Left when seekModifier: SeekBy(-seekAmount); return true;
            case Key.Right when seekModifier: SeekBy(seekAmount); return true;
            case Key.Home when plain: SeekTo(TimeSpan.Zero); return true;
            case Key.End when plain: SeekTo(_session.Video!.Duration); return true;
            default: return false;
        }
    }

    /// <summary>An open combo dropdown owns Space/Escape/arrows; its items live in a popup, so walk the logical tree too.</summary>
    private static bool IsInsideOpenDropDown(DependencyObject? element)
    {
        for (var current = element; current is not null; current = LogicalTreeHelper.GetParent(current) ?? VisualTreeHelper.GetParent(current))
            if (current is ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    // ---------------------------------------------------------------- status line

    /// <summary>Single writer for the status line. Errors turn red and fade back to muted after a few seconds.</summary>
    private void SetStatus(string text, bool isError = false)
    {
        _statusResetTimer.Stop();
        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerBrush" : "MutedTextBrush");
        if (isError) _statusResetTimer.Start();
    }

    /// <summary>Shows a recoverable UI fault in the status line (already logged by App).</summary>
    public void ReportNonFatalError(Exception exception) =>
        SetStatus($"Something went wrong ({exception.GetType().Name}) — details in the local log", isError: true);

    // ---------------------------------------------------------------- helpers

    private static bool IsOnScreen(double left, double top) =>
        left >= SystemParameters.VirtualScreenLeft - 100 && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
        top >= SystemParameters.VirtualScreenTop - 100 && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

    private static void ShowInExplorer(string path)
    {
        var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        start.ArgumentList.Add("/select,");
        start.ArgumentList.Add(path);
        Process.Start(start);
    }

#if DEBUG
    /// <summary>
    /// Visual-test seed, Debug builds only. Automated screenshots cannot synthesise mouse drags, so with
    /// <c>BLUREDITOR_SMOKE=1</c> every opened video gets a representative session: three masks (one per style, one
    /// disabled, one with a custom range), a cut, and a selection. History is cleared so the seed is not undoable.
    /// </summary>
    private void SeedSmokeSession()
    {
        if (Environment.GetEnvironmentVariable("BLUREDITOR_SMOKE") != "1" || _session.Video is not { } video) return;
        var duration = video.Duration;

        var blur = _session.AddRegion(new NormalizedRect(0.10, 0.12, 0.28, 0.30), BlurStrength.High);
        blur.Name = "Blur 1";
        blur.Style = CensorStyle.Blur;

        var pixelate = _session.AddRegion(new NormalizedRect(0.55, 0.50, 0.25, 0.25), BlurStrength.Custom);
        pixelate.Name = "Blur 2";
        pixelate.Style = CensorStyle.Pixelate;
        pixelate.CustomStrength = 40;
        pixelate.SetRange(TimeSpan.FromSeconds(1).Clamp(TimeSpan.Zero, duration), TimeSpan.FromSeconds(3).Clamp(TimeSpan.Zero, duration));
        pixelate.TimingMode = MaskTimingMode.CustomRange;

        var solid = _session.AddRegion(new NormalizedRect(0.40, 0.70, 0.18, 0.15), BlurStrength.High);
        solid.Name = "Blur 3";
        solid.Style = CensorStyle.Solid;
        solid.SolidColor = 0x2266AA;
        solid.Enabled = false;

        var cut = TimeSpan.FromSeconds(2);
        if (ClipModel.CanCutAt(cut)) ClipModel.AddCut(cut);
        _session.SelectedRegion = pixelate;
        _history.Clear();
        AppLogger.Info("BLUREDITOR_SMOKE: seeded the session for visual tests");
    }
#endif
}
