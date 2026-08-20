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
/// file open + recent files, drag/drop and keyboard routing. Playback, mask editing and export
/// live in the sibling partial files (MainWindow.Playback.cs, MainWindow.Masks.cs, MainWindow.Export.cs).
/// </summary>
public partial class MainWindow : Window
{
    private const int MaxRecentFiles = 8;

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
    private bool _proxyAttempted;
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
        VideoEditor.RegionDoubleClicked += (_, region) => { _session.SelectedRegion = region; Inspector.FocusName(); };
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
        _playbackTimer.Tick += (_, _) => PlaybackTick();
        SyncQualityMenu();
        SyncSelectionUi();
    }

    // ---------------------------------------------------------------- lifecycle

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

        _openCancellation?.Cancel();
        _exportCancellation?.Cancel();
        _playbackTimer.Stop();
        VideoEditor.Pause();
        // The proxy service is disposed only here, at app close, so a proxy that is still playing is never deleted mid-session.
        _proxyService?.Dispose();
        _proxyService = null;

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
        // Swap the service without disposing the previous one: media (possibly a proxy it created) may still be open.
        _proxyService ??= new PreviewProxyService(installation);
        if (!string.Equals(_proxyService.FfmpegPath, installation.FfmpegPath, StringComparison.OrdinalIgnoreCase))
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

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var oldPath = _settings.FfmpegOverride;
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        ThemeService.Apply(_settings.Theme);
        WindowChromeService.Apply(this, ThemeService.IsDark(_settings.Theme));
        VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
        SyncQualityMenu();
        if (!string.Equals(oldPath, _settings.FfmpegOverride, StringComparison.OrdinalIgnoreCase)) await InitializeToolsAsync();
    }

    // ---------------------------------------------------------------- open + recent files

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
        // Open/Recent are disabled during an export, but drag & drop is not: loading another video mid-export
        // would clear the masks and re-point the progress callback at a different duration.
        if (_exportCancellation is not null)
        {
            StatusText.Text = "Finish or cancel the export before opening another video";
            return;
        }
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
        RecentButton.IsEnabled = false;
        StatusText.Text = "Opening video…";
        DismissError_Click(this, new RoutedEventArgs());
        try
        {
            var fullPath = Path.GetFullPath(path);
            var metadata = await new FfprobeService(_ffmpeg).ProbeAsync(fullPath, token);
            _session.Load(metadata);
            _history.Clear();
            _pendingEdit = null;
            _proxyAttempted = false;
            VideoEditor.DefaultStrength = _settings.DefaultBlurStrength;
            SeekSlider.Maximum = Math.Max(0.001, metadata.Duration.TotalSeconds);
            SeekSlider.Value = 0;
            Timeline.Duration = metadata.Duration;
            Timeline.Position = TimeSpan.Zero;
            Inspector.Duration = metadata.Duration;
            Inspector.Video = metadata;
            DurationText.Text = Timecode.Format(metadata.Duration);
            CurrentTimeText.Text = Timecode.Format(TimeSpan.Zero);
            FileNameText.Text = Path.GetFileName(fullPath);
            MetadataText.Text = $"{metadata.ResolutionLabel}  ·  {metadata.FrameRateLabel}  ·  {metadata.VideoCodec.ToUpperInvariant()}  ·  {(metadata.HasAudio ? metadata.AudioCodec!.ToUpperInvariant() : "NO AUDIO")}";
            VideoEditor.LoadMedia(fullPath);
            if (_settings.RememberFolders) _settings.LastOpenDirectory = Path.GetDirectoryName(fullPath);
            AddRecentFile(fullPath);
            StatusText.Text = "Drag on the video to add a blur";
            SyncSelectionUi();
            RefreshExportAvailability();
            _ = WatchPreviewOpenAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            VideoEditor.HideBusy();
            ShowError("Could not open video", exception.Message, exception.ToString());
            AppLogger.Error("Open failed", exception);
        }
        finally
        {
            OpenButton.IsEnabled = true;
            RecentButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// MediaElement occasionally raises neither MediaOpened nor MediaFailed. Don't leave the busy overlay up forever:
    /// after a grace period, fall back to the compatibility proxy once, then to an inline error.
    /// </summary>
    private async Task WatchPreviewOpenAsync(CancellationToken token)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(12), token); }
        catch (OperationCanceledException) { return; }
        if (VideoEditor.IsMediaOpened || _session.Video is null) return;
        AppLogger.Info("Preview did not open in time; falling back.");
        await HandlePreviewFailureAsync("The Windows media pipeline raised neither MediaOpened nor MediaFailed within 12 seconds.");
    }

    private void AddRecentFile(string fullPath)
    {
        _settings.RecentFiles.RemoveAll(existing => string.Equals(existing, fullPath, StringComparison.OrdinalIgnoreCase));
        _settings.RecentFiles.Insert(0, fullPath);
        if (_settings.RecentFiles.Count > MaxRecentFiles)
            _settings.RecentFiles.RemoveRange(MaxRecentFiles, _settings.RecentFiles.Count - MaxRecentFiles);
        SettingsService.Save(_settings);
    }

    private void RemoveRecentFile(string path)
    {
        if (_settings.RecentFiles.RemoveAll(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)) > 0)
            SettingsService.Save(_settings);
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RecentButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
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
                    Header = new TextBlock { Text = Path.GetFileName(path), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 },
                    ToolTip = path,
                    Tag = path
                };
                item.Click += RecentItem_Click;
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear recent" };
            clear.Click += (_, _) => { _settings.RecentFiles.Clear(); SettingsService.Save(_settings); StatusText.Text = "Recent files cleared"; };
            menu.Items.Add(clear);
        }
        menu.IsOpen = true;
    }

    private async void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string path }) return;
        if (!File.Exists(path))
        {
            RemoveRecentFile(path);
            StatusText.Text = $"{Path.GetFileName(path)} is no longer available — removed from recent files";
            return;
        }
        await OpenVideoAsync(path);
    }

    // ---------------------------------------------------------------- drag & drop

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

    // ---------------------------------------------------------------- keyboard routing

    /// <summary>Tab/Shift+Tab cycle masks only while focus is inside the stage or the mask list, never from other controls.</summary>
    private bool CanCycleMasksWithTab => VideoEditor.IsKeyboardFocusWithin || MaskList.IsKeyboardFocusWithin;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox or ComboBox or PasswordBox) return;
        var modifiers = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Alt combinations belong to Windows (Alt+Space opens the system menu, Alt+F4 closes) — never to editing.
        if (modifiers.HasFlag(ModifierKeys.Alt)) return;
        // A focused check box or segmented radio owns Space (toggle) and the arrows (group navigation).
        if (Keyboard.FocusedElement is ToggleButton && modifiers == ModifierKeys.None &&
            key is Key.Space or Key.Left or Key.Right or Key.Up or Key.Down) return;

        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.E) { _ = QuickExportAsync(); e.Handled = true; return; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.Z) { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.O) { Open_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key is Key.E or Key.S) { Export_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.Z) { Undo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.Y) { Redo(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.D) { DuplicateSelectedMask(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.Control && key == Key.C) { CopyCurrentTimecode(); e.Handled = true; return; }
        if (modifiers == ModifierKeys.None && key == Key.F2)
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

        var seekAmount = modifiers.HasFlag(ModifierKeys.Control)
            ? TimeSpan.FromSeconds(1 / Math.Max(1, _session.Video?.FrameRate ?? 30))
            : modifiers.HasFlag(ModifierKeys.Shift) ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(1);
        // Seeking accepts Shift (5 s) and Ctrl (one frame); every other shortcut below is unmodified only.
        var plain = modifiers == ModifierKeys.None;
        switch (key)
        {
            case Key.Space when plain: TogglePlayback(); e.Handled = true; break;
            case Key.Left: SeekBy(-seekAmount); e.Handled = true; break;
            case Key.Right: SeekBy(seekAmount); e.Handled = true; break;
            case Key.Home when plain: SeekTo(TimeSpan.Zero); e.Handled = true; break;
            case Key.End when plain: SeekTo(_session.Video!.Duration); e.Handled = true; break;
            case Key.Delete or Key.Back when plain: DeleteSelectedMask(); e.Handled = true; break;
            case Key.Escape when plain: _session.SelectedRegion = null; e.Handled = true; break;
            case Key.B when plain: VideoEditor.Focus(); StatusText.Text = "Blur tool active — drag on the video"; e.Handled = true; break;
            case Key.I when plain: SetSelectedStart(); e.Handled = true; break;
            case Key.O when plain: SetSelectedEnd(); e.Handled = true; break;
            case Key.Tab when modifiers == ModifierKeys.Shift && CanCycleMasksWithTab: SelectPreviousMask(); e.Handled = true; break;
            case Key.Tab when modifiers == ModifierKeys.None && CanCycleMasksWithTab: SelectNextMask(); e.Handled = true; break;
        }
    }

    // ---------------------------------------------------------------- helpers

    private Brush FindBrush(string name) => (Brush)FindResource(name);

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

    /// <summary>Shows a recoverable UI fault in the status line (already logged by App).</summary>
    public void ReportNonFatalError(Exception exception)
    {
        StatusText.Text = $"Something went wrong ({exception.GetType().Name}) — details in the local log";
        StatusText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        var reset = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        reset.Tick += (_, _) => { reset.Stop(); StatusText.SetResourceReference(ForegroundProperty, "MutedTextBrush"); };
        reset.Start();
    }
}
