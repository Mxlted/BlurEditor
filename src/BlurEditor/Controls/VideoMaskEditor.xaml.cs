using System.Buffers;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.ViewModels;

namespace BlurEditor.Controls;

public partial class VideoMaskEditor : UserControl
{
    private enum DragMode { None, Draw, Move, Resize }
    private enum Handle { None, NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }

    private const int HandleCount = 8;
    private const double HandleSize = 10;
    private const double HandleHitSlop = 8;
    /// <summary>Below this size (DIP) a mask is "tiny": the inside is always Move and handles are grabbed from outside.</summary>
    private const double TinyRectSize = 12;
    /// <summary>The overlay clip is inflated by this much so handles on an edge-touching mask are not cut in half.</summary>
    private const double ClipInflate = HandleSize / 2 + 1;
    private const double MinimumDraftSize = 0.01;

    /// <summary>Cached live-preview visuals for one region; rebuilt only when the style/strength/colour changes.</summary>
    private sealed class PreviewVisual
    {
        public required Border Container { get; init; }
        public required VisualBrush? Brush { get; init; }
        public required CensorStyle Style { get; init; }
        public required BlurStrength Strength { get; init; }
        public required int CustomStrength { get; init; }
        public required uint SolidColor { get; init; }
        public Image? PixelImage { get; init; }
        /// <summary>Several points of every block, as the player shows them.</summary>
        public RenderTargetBitmap? PixelPoints { get; set; }
        /// <summary>Their averages, one pixel for each block.</summary>
        public WriteableBitmap? PixelBitmap { get; set; }
        public DrawingVisual PixelDrawing { get; } = new();
    }

    /// <summary>Cached outline + label for one region (or the draw draft); only repositioned/restyled on redraw.</summary>
    private sealed class OutlineVisual
    {
        public required Border Border { get; init; }
        public required Rectangle Dashed { get; init; }
        public required TextBlock Label { get; init; }
        public bool? Selected { get; set; }
        public bool? Active { get; set; }
    }

    private static readonly SolidColorBrush ActiveOutlineBrush = Frozen(Color.FromArgb(210, 225, 232, 244));
    private static readonly SolidColorBrush InactiveOutlineBrush = Frozen(Color.FromArgb(150, 225, 232, 244));
    private static readonly SolidColorBrush DraftFillBrush = Frozen(Color.FromArgb(50, 183, 165, 250));
    private static readonly SolidColorBrush DimLabelBrush = Frozen(Color.FromArgb(180, 255, 255, 255));
    private static readonly DropShadowEffect LabelShadow = FrozenShadow();
    private static readonly DoubleCollection DashPattern = FrozenDashes();

    private EditorSessionViewModel? _session;
    private readonly List<BlurRegion> _subscribed = [];
    private readonly Dictionary<Guid, PreviewVisual> _previews = [];
    private readonly Dictionary<Guid, OutlineVisual> _outlines = [];
    private readonly Ellipse[] _handles = new Ellipse[HandleCount];
    private readonly OutlineVisual _draftOutline;
    private readonly RectangleGeometry _clipGeometry = new();
    private readonly RectangleGeometry _screenClip = new();
    private DragMode _dragMode;
    private Handle _handle;
    private BlurRegion? _dragRegion;
    private DisplayPoint _startNormalized;
    private NormalizedRect _originalBounds;
    private NormalizedRect? _draft;
    private uint? _drawStartColor;
    private bool _interactionStarted;
    private bool _isPlaying;
    private bool _opening;
    private bool _mediaOpened;
    private TimeSpan _playerOffset;
    /// <summary>The video when its own file is playing; <c>null</c> for a converted copy.</summary>
    private VideoMetadata? _original;
    private PlayerPicture _picture = PlayerPicture.Upright;
    private TimeSpan _previewTime;
    private readonly MaskPreviewActivity _activity = new();
    private readonly StageGrab _grab = new();
    /// <summary>A mask outside its time range that was pressed: a click picks it, a drag draws a new mask over it.</summary>
    private BlurRegion? _pressed;
    private TimeSpan _nextPixelFrame;
    private bool _watchingFrames;
    private bool _handlesShown;

    public VideoMaskEditor()
    {
        InitializeComponent();
        _draftOutline = BuildOutline(withLabel: false);
        for (var index = 0; index < HandleCount; index++)
        {
            var handle = new Ellipse { Width = HandleSize, Height = HandleSize, Fill = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
            handle.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            _handles[index] = handle;
        }
        Overlay.Clip = _clipGeometry;
        Screen.Clip = _screenClip;
        SizeChanged += (_, _) => Layout();
        IsKeyboardFocusWithinChanged += (_, _) => UpdateFocusRing();
        Loaded += (_, _) => WatchFrames();
        Unloaded += (_, _) => WatchFrames();
    }

    /// <summary>
    /// The 1 px accent ring marks the stage as the keyboard target (B, Tab) so arrow-key nudges have a visible owner;
    /// a mouse click also focuses the stage but must not draw it, so the ring is gated on the most recent input device.
    /// </summary>
    private void UpdateFocusRing()
    {
        var show = IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        FocusRing.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    public BlurStrength DefaultStrength { get; set; } = BlurStrength.High;
    public bool IsPlaying => _isPlaying;
    public bool IsMediaOpened => _mediaOpened;
    public bool CleanPreview
    {
        get;
        set
        {
            if (field == value) return;
            CancelInteraction();
            field = value;
            Overlay.IsHitTestVisible = !value;
            UpdateToolHint();
            Redraw();
        }
    }
    /// <summary>Preview only: export retains the source timing.</summary>
    public double PlaybackSpeed
    {
        get => Player.SpeedRatio;
        set => Player.SpeedRatio = double.IsFinite(value) ? Math.Clamp(value, 0.5, 2) : 1;
    }
    /// <summary>
    /// Source time of the picture on screen, on the same timeline as the masks and the export. The player's own clock can run
    /// a few frames apart from it (see <see cref="VideoMetadata.PlayerOffset"/>), so nothing else may use Player.Position.
    /// </summary>
    public TimeSpan Position
    {
        get => TimeSpanExtensions.Max(TimeSpan.Zero, Player.Position - _playerOffset);
        set { if (_mediaOpened) Player.Position = TimeSpanExtensions.Max(TimeSpan.Zero, value + _playerOffset + FrameTiming.PreviewLead); }
    }

    /// <summary>
    /// Playhead time used to decide whether a custom-range mask is currently active (and therefore previewed).
    /// The host sets this on every playback tick; a redraw only happens when some mask's active state flips.
    /// </summary>
    public TimeSpan PreviewTime
    {
        get => _previewTime;
        set
        {
            if (_previewTime == value) return;
            _previewTime = value;
            RefreshActivity();
        }
    }

    private bool CanGrabSelected => _session?.SelectedRegion is { } selected && _grab.CanGrab(selected, _previewTime);

    /// <summary>After the playhead or a time range changed. Costs nothing while the same masks are showing.</summary>
    private void RefreshActivity()
    {
        if (_session is null) return;
        _grab.Update(_previewTime);
        if (_activity.Update(_session.Regions, _previewTime)) Redraw();
        else if (_handlesShown != CanGrabSelected) Layout();
    }

    public event EventHandler? MediaOpened;
    /// <summary>Windows cannot play the file, or not in a way that matches the export. Carries the details.</summary>
    public event EventHandler<string>? MediaFailed;
    public event EventHandler? PlaybackEnded;
    public event EventHandler? EditStarting;
    public event EventHandler? EditCommitted;
    public event EventHandler? SelectionChanged;
    /// <summary>Raised when a mask is double-clicked on the stage (host uses it to focus the name editor).</summary>
    public event EventHandler<BlurRegion>? RegionDoubleClicked;

    public void Attach(EditorSessionViewModel session)
    {
        if (_session is not null)
        {
            _session.Regions.CollectionChanged -= RegionsChanged;
            _session.PropertyChanged -= SessionChanged;
        }
        CancelInteraction();
        _session = session;
        _session.Regions.CollectionChanged += RegionsChanged;
        _session.PropertyChanged += SessionChanged;
        ResyncSubscriptions();
        PruneStaleVisuals();
        UpdateToolHint();
        Redraw();
    }

    /// <summary>Plays the file itself and makes up for what Windows' player does differently from the export.</summary>
    public void LoadOriginal(VideoMetadata video) => LoadMedia(video.Path, video);

    /// <summary>Plays a converted copy, which already has the pictures and times of the export.</summary>
    public void LoadCopy(string path) => LoadMedia(path, null);

    private void LoadMedia(string path, VideoMetadata? original)
    {
        CancelInteraction();
        _original = original;
        _playerOffset = original?.PlayerOffset ?? TimeSpan.Zero;
        _opening = true;
        _mediaOpened = false;
        _isPlaying = false;
        Player.Stop();
        Player.Close();                       // a second Source on a Manual MediaElement never re-raises MediaOpened without this
        Player.Source = new Uri(path, UriKind.Absolute);
        Player.Play();                        // Manual mode: kick the pipeline so MediaOpened fires; paused again in Player_MediaOpened
        UpdateToolHint();
    }

    public void ClearMedia()
    {
        CancelInteraction();
        Player.Stop();
        Player.Close();                       // releases the file handle so a temp proxy can actually be deleted
        Player.Source = null;
        _opening = false;
        _mediaOpened = false;
        _isPlaying = false;
        UpdateToolHint();
        Redraw();
    }

    public void Play() { if (!_mediaOpened) return; Player.Play(); _isPlaying = true; }
    public void Pause() { if (!_mediaOpened) return; Player.Pause(); _isPlaying = false; }
    public void TogglePlayback() { if (_isPlaying) Pause(); else Play(); }
    public void ShowBusy(string message) { BusyText.Text = message; BusyState.Visibility = Visibility.Visible; }
    public void HideBusy() => BusyState.Visibility = Visibility.Collapsed;
    /// <summary>Host-driven playhead; the host owns <see cref="EditorSessionViewModel.CurrentTime"/>, this only feeds <see cref="PreviewTime"/>.</summary>
    public void SetPlayhead(TimeSpan time) => PreviewTime = time;

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        int width = Player.NaturalVideoWidth, height = Player.NaturalVideoHeight;
        // If Windows can play only the sound of a file, it can report "failed" first and "opened" after that. By then the converted copy,
        // which always has a picture, may be loading.
        if (!_opening || _original is null && (width <= 0 || height <= 0)) return;
        _opening = false;
        var picture = _original is null ? PlayerPicture.Upright : PlayerPicture.Find(_original, width, height);
        if (picture is null)
        {
            ClearMedia();
            MediaFailed?.Invoke(this, $"Windows' player shows a picture of {width} × {height} pixels, which does not fit this video.");
            return;
        }
        _picture = picture.Value;
        Player.LayoutTransform = _picture.Turn == 0 ? Transform.Identity : new RotateTransform(_picture.Turn);
        _mediaOpened = true;
        Layout();
        Player.Play();
        Player.Pause();
        Position = TimeSpan.Zero;
        MediaOpened?.Invoke(this, EventArgs.Empty);
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _isPlaying = false;
        PlaybackEnded?.Invoke(this, EventArgs.Empty);
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _opening = false;
        _mediaOpened = false;
        _isPlaying = false;
        MediaFailed?.Invoke(this, e.ErrorException.ToString());
    }

    private void RegionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Reset (Clear) carries no OldItems, so resync against the live collection every time.
        ResyncSubscriptions();
        PruneStaleVisuals();
        // The region being dragged was removed underneath the drag (Delete/Undo mid-drag): abort rather than keep mutating it.
        if (_dragMode != DragMode.None && _dragRegion is not null && _session is not null && !_session.Regions.Contains(_dragRegion))
            CancelInteraction();
        UpdateToolHint();
        Redraw();
    }

    private void ResyncSubscriptions()
    {
        foreach (var region in _subscribed) region.PropertyChanged -= RegionChanged;
        _subscribed.Clear();
        if (_session is null) return;
        foreach (var region in _session.Regions)
        {
            region.PropertyChanged += RegionChanged;
            _subscribed.Add(region);
        }
    }

    private void PruneStaleVisuals()
    {
        if (_session is null) { _previews.Clear(); _outlines.Clear(); return; }
        var live = _session.Regions.Select(r => r.Id).ToHashSet();
        foreach (var id in _previews.Keys.Where(id => !live.Contains(id)).ToList()) _previews.Remove(id);
        foreach (var id in _outlines.Keys.Where(id => !live.Contains(id)).ToList()) _outlines.Remove(id);
    }

    private void UpdateToolHint()
    {
        if (ToolHint is null) return;
        var show = !CleanPreview && Player.Source is not null && (_session?.Regions.Count ?? 0) == 0;
        ToolHint.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSessionViewModel.Video))
        {
            // Load() clears the regions *before* assigning Video, so the redraw that clear triggers still sees no video and
            // leaves Overlay.Clip at Rect.Empty — which blocks hit-testing, so no mask can be drawn until a resize. Rebuild now.
            CancelInteraction();
            Redraw();
            return;
        }
        if (e.PropertyName != nameof(EditorSessionViewModel.SelectedRegion)) return;
        // Selection moved away from the region being dragged (Tab/Escape/Undo mid-drag): the drag no longer has a target.
        if (_dragMode != DragMode.None && !ReferenceEquals(_session?.SelectedRegion, _dragRegion)) CancelInteraction();
        _grab.Pick(_session?.SelectedRegion, _previewTime);
        Layout();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RegionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BlurRegion.Bounds) or nameof(BlurRegion.Name):
                Layout();
                break;
            case nameof(BlurRegion.Start) or nameof(BlurRegion.End) or nameof(BlurRegion.TimingMode):
                RefreshActivity();
                break;
            default:
                // Enabled / Style / Strength / CustomStrength / SolidColor: the preview visual itself may change.
                Redraw();
                break;
        }
    }

    private DisplayRect Viewport => VideoCoordinateMapper.CalculateViewport(
        Overlay.ActualWidth, Overlay.ActualHeight, _session?.Video?.DisplayAspectRatio ?? 16d / 9d);

    // ---------------------------------------------------------------- mouse interaction

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_session?.Video is null) return;
        Focus();
        FocusRing.Visibility = Visibility.Collapsed;   // focus taken with the mouse: no keyboard ring
        var position = e.GetPosition(Overlay);
        var point = new DisplayPoint(position.X, position.Y);
        // Shift forces a fresh draw: without it a mask that already covers the spot (say, a whole-frame blur) can only
        // be moved or resized, and there would be no way to add a second mask inside it.
        var forceDraw = IsForceDraw;
        _handle = forceDraw ? Handle.None : HitHandle(point);

        // Double-click renames, but a double-click that lands on a resize handle is just a resize.
        if (e.ClickCount == 2 && !forceDraw && _handle == Handle.None)
        {
            var target = HitRegion(point);
            if (target is not null)
            {
                _session.SelectedRegion = target;
                RegionDoubleClicked?.Invoke(this, target);
                e.Handled = true;
                return;
            }
        }

        if (!VideoCoordinateMapper.TryDisplayToNormalized(point, Viewport, out var normalized))
        {
            _handle = Handle.None;
            _session.SelectedRegion = null;
            return;
        }

        if (_handle != Handle.None && _session.SelectedRegion is { } selected)
        {
            BeginInteraction(DragMode.Resize, selected, normalized, point);
        }
        else
        {
            var hit = forceDraw ? null : HitRegion(point);
            if (hit is not null && _grab.CanGrab(hit, _previewTime))
            {
                _session.SelectedRegion = hit;
                BeginInteraction(DragMode.Move, hit, normalized, point);
            }
            else
            {
                if (hit is null) _session.SelectedRegion = null;
                BeginInteraction(DragMode.Draw, null, normalized, point);
                _pressed = hit;
                _draft = new NormalizedRect(normalized.X, normalized.Y, 0, 0);
            }
        }
        Overlay.CaptureMouse();
        e.Handled = true;
    }

    private void BeginInteraction(DragMode mode, BlurRegion? region, DisplayPoint normalized, DisplayPoint point)
    {
        _dragMode = mode;
        _dragRegion = region;
        _startNormalized = normalized;
        _originalBounds = region?.Bounds ?? default;
        _interactionStarted = false;
        // Sample at mouse-down, not mouse-up: playback or a backwards drag must not change the picked color.
        _drawStartColor = mode == DragMode.Draw ? SamplePlayerColor(point) : null;
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_session?.Video is null) return;
        var position = e.GetPosition(Overlay);
        var point = new DisplayPoint(position.X, position.Y);

        if (_dragMode == DragMode.None)
        {
            Overlay.Cursor = HoverCursor(point);
            return;
        }

        var viewport = Viewport;
        var normalized = new DisplayPoint(
            Math.Clamp((position.X - viewport.X) / viewport.Width, 0, 1),
            Math.Clamp((position.Y - viewport.Y) / viewport.Height, 0, 1));
        if (!_interactionStarted)
        {
            var distance = Math.Abs(normalized.X - _startNormalized.X) * viewport.Width +
                           Math.Abs(normalized.Y - _startNormalized.Y) * viewport.Height;
            if (distance < 3) return;
            _interactionStarted = true;
            if (_dragMode == DragMode.Draw) _session.SelectedRegion = null;
            EditStarting?.Invoke(this, EventArgs.Empty);
        }

        switch (_dragMode)
        {
            case DragMode.Draw:
                var left = Math.Min(_startNormalized.X, normalized.X);
                var top = Math.Min(_startNormalized.Y, normalized.Y);
                // Clamp() also turns NaN (a collapsed viewport mid-drag) into 0 instead of poisoning the draft.
                _draft = new NormalizedRect(left, top,
                    Math.Abs(normalized.X - _startNormalized.X), Math.Abs(normalized.Y - _startNormalized.Y)).Clamp();
                Layout();
                break;
            case DragMode.Move when _dragRegion is not null:
                var x = Math.Clamp(_originalBounds.X + normalized.X - _startNormalized.X, 0, 1 - _originalBounds.Width);
                var y = Math.Clamp(_originalBounds.Y + normalized.Y - _startNormalized.Y, 0, 1 - _originalBounds.Height);
                _dragRegion.Bounds = _originalBounds with { X = x, Y = y };   // Bounds change → RegionChanged → Layout
                break;
            case DragMode.Resize when _dragRegion is not null:
                _dragRegion.Bounds = Resize(_originalBounds, normalized, _handle);
                break;
        }
    }

    /// <summary>Shift held: the next press draws a new mask even on top of an existing one.</summary>
    private static bool IsForceDraw => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

    private Cursor HoverCursor(DisplayPoint point)
    {
        if (!VideoCoordinateMapper.TryDisplayToNormalized(point, Viewport, out _)) return Cursors.Arrow;
        if (IsForceDraw) return Cursors.Cross;
        var handle = HitHandle(point);
        if (handle != Handle.None)
        {
            return handle switch
            {
                Handle.NorthWest or Handle.SouthEast => Cursors.SizeNWSE,
                Handle.NorthEast or Handle.SouthWest => Cursors.SizeNESW,
                Handle.North or Handle.South => Cursors.SizeNS,
                _ => Cursors.SizeWE
            };
        }
        return HitRegion(point) is { } region && _grab.CanGrab(region, _previewTime) ? Cursors.SizeAll : Cursors.Cross;
    }

    /// <summary>True while a draw/move/resize drag is in progress on the stage.</summary>
    public bool IsInteracting => _dragMode != DragMode.None;

    /// <summary>
    /// Aborts the current drag (Escape, capture loss, or the host changing the session underneath it): a move/resize snaps
    /// back to the bounds it started from and a draw is discarded. Still raises <see cref="EditCommitted"/> when
    /// <see cref="EditStarting"/> was raised, so the host's pending snapshot is always consumed (a no-op edit is dropped by
    /// the fingerprint check).
    /// </summary>
    public void CancelInteraction()
    {
        if (_dragMode == DragMode.None) return;
        // Clear the drag state *before* releasing capture: ReleaseMouseCapture raises LostMouseCapture synchronously,
        // which re-enters FinishInteraction and must see an idle control.
        var mode = _dragMode;
        var region = _dragRegion;
        var started = _interactionStarted;
        ResetDragState();
        if (mode is DragMode.Move or DragMode.Resize && region is not null) region.Bounds = _originalBounds;
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        Overlay.Cursor = Cursors.Arrow;
        if (started) EditCommitted?.Invoke(this, EventArgs.Empty);
        Layout();
    }

    private void Overlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => FinishInteraction();
    private void Overlay_MouseLeave(object sender, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Released) FinishInteraction(); }
    /// <summary>Alt+Tab, a message box or a popup stealing capture ends the drag where it is instead of leaving it live.</summary>
    private void Overlay_LostMouseCapture(object sender, MouseEventArgs e) => FinishInteraction();

    private void FinishInteraction()
    {
        if (_dragMode == DragMode.None) return;
        // Stash and clear first (see CancelInteraction): releasing capture re-enters this method via LostMouseCapture.
        var mode = _dragMode;
        var draft = _draft;
        var started = _interactionStarted;
        var drawStartColor = _drawStartColor;
        var pressed = _pressed;
        ResetDragState();
        if (Overlay.IsMouseCaptured) Overlay.ReleaseMouseCapture();
        Overlay.Cursor = Cursors.Arrow;
        if (mode == DragMode.Draw && draft is { } rect && rect.Width >= MinimumDraftSize && rect.Height >= MinimumDraftSize)
        {
            if (_session?.AddRegion(rect, DefaultStrength) is { } created)
            {
                created.DrawStartColor = drawStartColor;
                created.SolidColor = drawStartColor ?? 0;
            }
        }
        if (started) EditCommitted?.Invoke(this, EventArgs.Empty);
        else if (pressed is not null && _session is not null)
        {
            _session.SelectedRegion = pressed;
            _grab.Pick(pressed, _previewTime);   // it may have been selected already
        }
        Layout();
    }

    private void ResetDragState()
    {
        _pressed = null;
        _dragMode = DragMode.None;
        _dragRegion = null;
        _handle = Handle.None;
        _draft = null;
        _drawStartColor = null;
        _interactionStarted = false;
    }

    private static NormalizedRect Resize(NormalizedRect original, DisplayPoint point, Handle handle)
    {
        const double minimum = MinimumDraftSize;
        var left = original.X;
        var top = original.Y;
        var right = original.X + original.Width;
        var bottom = original.Y + original.Height;
        if (handle is Handle.NorthWest or Handle.West or Handle.SouthWest) left = Math.Clamp(point.X, 0, right - minimum);
        if (handle is Handle.NorthEast or Handle.East or Handle.SouthEast) right = Math.Clamp(point.X, left + minimum, 1);
        if (handle is Handle.NorthWest or Handle.North or Handle.NorthEast) top = Math.Clamp(point.Y, 0, bottom - minimum);
        if (handle is Handle.SouthWest or Handle.South or Handle.SouthEast) bottom = Math.Clamp(point.Y, top + minimum, 1);
        return new NormalizedRect(left, top, right - left, bottom - top);
    }

    /// <summary>The topmost mask here that a drag would move, or else the topmost one that a click would pick.</summary>
    private BlurRegion? HitRegion(DisplayPoint point)
    {
        if (_session is null) return null;
        var viewport = Viewport;
        BlurRegion? outOfRange = null;
        for (var index = _session.Regions.Count - 1; index >= 0; index--)
        {
            var region = _session.Regions[index];
            if (!VideoCoordinateMapper.NormalizedToDisplay(region.Bounds, viewport).Contains(point)) continue;
            if (_grab.CanGrab(region, _previewTime)) return region;
            outOfRange ??= region;
        }
        return outOfRange;
    }

    private Handle HitHandle(DisplayPoint point)
    {
        if (!CanGrabSelected || _session?.SelectedRegion is null) return Handle.None;
        var rect = VideoCoordinateMapper.NormalizedToDisplay(_session.SelectedRegion.Bounds, Viewport);
        // A tiny mask must stay movable: anything strictly inside it is Move, handles are grabbed from the outside only.
        var tiny = rect.Width < TinyRectSize || rect.Height < TinyRectSize;
        if (tiny && point.X > rect.X && point.X < rect.Right && point.Y > rect.Y && point.Y < rect.Bottom) return Handle.None;
        var radius = HandleHitRadius(rect);
        Span<DisplayPoint> points = stackalloc DisplayPoint[HandleCount];
        FillHandlePoints(rect, points);
        for (var index = 0; index < HandleCount; index++)
            if (Math.Abs(point.X - points[index].X) <= radius && Math.Abs(point.Y - points[index].Y) <= radius)
                return (Handle)(index + 1);
        return Handle.None;
    }

    /// <summary>Hit radius shrinks with the mask so the eight handle boxes never swallow the whole rectangle.</summary>
    private static double HandleHitRadius(DisplayRect rect) =>
        Math.Max(2, Math.Min(HandleHitSlop, Math.Min(rect.Width, rect.Height) / 4));

    /// <summary>Handle centres in <see cref="Handle"/> order (index 0 = NorthWest … 7 = West).</summary>
    private static void FillHandlePoints(DisplayRect rect, Span<DisplayPoint> points)
    {
        var centerX = rect.X + rect.Width / 2;
        var centerY = rect.Y + rect.Height / 2;
        points[0] = new DisplayPoint(rect.X, rect.Y);
        points[1] = new DisplayPoint(centerX, rect.Y);
        points[2] = new DisplayPoint(rect.Right, rect.Y);
        points[3] = new DisplayPoint(rect.Right, centerY);
        points[4] = new DisplayPoint(rect.Right, rect.Bottom);
        points[5] = new DisplayPoint(centerX, rect.Bottom);
        points[6] = new DisplayPoint(rect.X, rect.Bottom);
        points[7] = new DisplayPoint(rect.X, centerY);
    }

    // ---------------------------------------------------------------- rendering

    private bool IsActive(BlurRegion region) => MaskPreviewActivity.IsActive(region, _previewTime);

    /// <summary>
    /// Rebuilds the overlay's child list from the cached visuals: previews for the masks active at the playhead, then one
    /// outline per mask, the draft outline and the handles. Needed only when that set changes (masks added/removed, a
    /// style/enabled change, the active-at-playhead set flipping); everything else goes through <see cref="Layout"/>.
    /// </summary>
    private void Redraw()
    {
        if (Overlay is null) return;
        Overlay.Children.Clear();
        WatchFrames();
        if (_session?.Video is null) { _activity.Clear(); return; }

        // Pass 1: live previews (underneath every outline so labels/handles stay readable).
        foreach (var region in _session.Regions)
            if (IsActive(region)) Overlay.Children.Add(GetPreview(region).Container);

        if (!CleanPreview)
        {
            foreach (var region in _session.Regions) Overlay.Children.Add(GetOutline(region).Border);
            Overlay.Children.Add(_draftOutline.Border);
            foreach (var handle in _handles) Overlay.Children.Add(handle);
        }

        _activity.Update(_session.Regions, _previewTime);
        Layout();
    }

    /// <summary>Positions and restyles the cached visuals without allocating; called on every bounds change and mouse move.</summary>
    private void Layout()
    {
        if (Overlay is null || _session?.Video is null) return;
        var viewport = Viewport;
        _clipGeometry.Rect = new Rect(viewport.X - ClipInflate, viewport.Y - ClipInflate,
            Math.Max(0, viewport.Width + ClipInflate * 2), Math.Max(0, viewport.Height + ClipInflate * 2));
        PlacePlayer(viewport);

        var selectedRect = default(DisplayRect);
        var hasSelected = false;
        _handlesShown = CanGrabSelected;
        foreach (var region in _session.Regions)
        {
            var active = IsActive(region);
            if (active && _previews.TryGetValue(region.Id, out var preview)) LayoutPreview(preview, region);
            if (CleanPreview) continue;
            var rect = VideoCoordinateMapper.NormalizedToDisplay(region.Bounds, viewport);
            var selected = ReferenceEquals(region, _session.SelectedRegion);
            if (_outlines.TryGetValue(region.Id, out var outline))
            {
                StyleOutline(outline, selected, active, isDraft: false);
                if (!ReferenceEquals(outline.Label.Text, region.Name)) outline.Label.Text = region.Name;
                PlaceOutline(outline, rect);
            }
            if (selected) { selectedRect = rect; hasSelected = _handlesShown; }
        }

        if (CleanPreview) return;
        if (_draft is { } draft)
        {
            var rect = VideoCoordinateMapper.NormalizedToDisplay(draft, viewport);
            StyleOutline(_draftOutline, selected: true, active: true, isDraft: true);
            PlaceOutline(_draftOutline, rect);
            _draftOutline.Border.Visibility = Visibility.Visible;
            selectedRect = rect; hasSelected = true;
        }
        else _draftOutline.Border.Visibility = Visibility.Collapsed;

        PlaceHandles(selectedRect, hasSelected);
    }

    /// <summary>Makes the video cover the viewport exactly, so that every mask lies on what it will hide in the export.</summary>
    private void PlacePlayer(DisplayRect viewport)
    {
        var sideways = _picture.Turn % 180 != 0;
        var video = new Rect(0, 0, sideways ? viewport.Height : viewport.Width, sideways ? viewport.Width : viewport.Height);
        Player.Width = video.Width / _picture.Width;
        Player.Height = video.Height / _picture.Height;
        // The canvas places the corner of the whole picture. Once turned, that corner can belong to the filling.
        var turn = Player.LayoutTransform;
        var offset = turn.TransformBounds(new Rect(0, 0, Player.Width, Player.Height)).TopLeft - turn.TransformBounds(video).TopLeft;
        Canvas.SetLeft(Player, viewport.X + offset.X);
        Canvas.SetTop(Player, viewport.Y + offset.Y);
        _screenClip.Rect = new Rect(viewport.X, viewport.Y, viewport.Width, viewport.Height);
    }

    private PreviewVisual GetPreview(BlurRegion region)
    {
        if (_previews.TryGetValue(region.Id, out var existing) &&
            existing.Style == region.Style && existing.Strength == region.Strength &&
            existing.CustomStrength == region.CustomStrength && existing.SolidColor == region.SolidColor)
            return existing;

        var created = BuildPreview(region.Style, region.Strength, region.CustomStrength, region.SolidColor);
        _previews[region.Id] = created;
        return created;
    }

    private OutlineVisual GetOutline(BlurRegion region)
    {
        if (_outlines.TryGetValue(region.Id, out var existing)) return existing;
        var created = BuildOutline(withLabel: true);
        _outlines[region.Id] = created;
        return created;
    }

    private PreviewVisual BuildPreview(CensorStyle style, BlurStrength strength, int customStrength, uint solidColor)
    {
        var container = new Border { IsHitTestVisible = false, ClipToBounds = true };
        VisualBrush? brush = null;
        Image? pixelImage = null;

        switch (style)
        {
            case CensorStyle.Solid:
                container.Child = new Rectangle
                {
                    Fill = Frozen(Color.FromRgb((byte)(solidColor >> 16), (byte)(solidColor >> 8), (byte)solidColor))
                };
                break;

            case CensorStyle.Pixelate:
            {
                brush = CreatePlayerBrush();
                pixelImage = new Image { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(pixelImage, BitmapScalingMode.NearestNeighbor);
                RenderOptions.SetEdgeMode(pixelImage, EdgeMode.Aliased);
                container.Background = Brushes.Black;
                container.Child = pixelImage;
                break;
            }

            default:
            {
                brush = CreatePlayerBrush();
                var sample = new Rectangle
                {
                    Fill = brush,
                    Effect = new BlurEffect
                    {
                        Radius = CensorStrength.PreviewBlurRadius(strength, customStrength),
                        KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance
                    }
                };
                container.Child = new Canvas { Children = { sample } };
                break;
            }
        }

        return new PreviewVisual
        {
            Container = container, Brush = brush, Style = style, Strength = strength, CustomStrength = customStrength, SolidColor = solidColor,
            PixelImage = pixelImage
        };
    }

    /// <summary>Samples the video alone, excluding mask outlines, fills and the mouse pointer.</summary>
    private uint? SamplePlayerColor(DisplayPoint point)
    {
        if (!_mediaOpened || Player.ActualWidth <= 0 || Player.ActualHeight <= 0) return null;
        try
        {
            // The brush uses stage coordinates, as in LayoutPreview. Stay inside the video at its right and bottom edges.
            var picture = Viewport;
            var brush = new VisualBrush(Player)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(
                    Math.Clamp(point.X, picture.X, Math.Max(picture.X, picture.Right - 1)),
                    Math.Clamp(point.Y, picture.Y, Math.Max(picture.Y, picture.Bottom - 1)), 1, 1),
                Stretch = Stretch.Fill,
                AutoLayoutContent = false
            };
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawRectangle(brush, null, new Rect(0, 0, 1, 1));
            var bitmap = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixel = new byte[4];
            bitmap.CopyPixels(pixel, 4, 0);
            // An unavailable frame can render transparent. Keep that distinct from a valid black sample.
            return pixel[3] == 255 ? (uint)(pixel[2] << 16 | pixel[1] << 8 | pixel[0]) : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private VisualBrush CreatePlayerBrush() => new()
    {
        Visual = Player,
        ViewboxUnits = BrushMappingMode.Absolute,
        ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
        Viewport = new Rect(0, 0, 1, 1),
        Stretch = Stretch.Fill,
        AutoLayoutContent = false
    };

    /// <summary>
    /// Positions a cached preview over the export-aligned region and points its VisualBrush at the matching
    /// slice of the Player. A VisualBrush of a live element renders it <em>with</em> its layout offset and layout
    /// transform (both belong to the element's own visual node), so an absolute viewbox is expressed in the
    /// coordinates of the Player's parent. That canvas covers the stage exactly like Overlay, so the viewbox is
    /// simply the display rect. The Player itself is smaller than the stage or, with filling, larger than the
    /// viewport (see <see cref="PlacePlayer"/>): translating into its local space, or dividing by its size or the
    /// stage's with a relative viewbox, samples the wrong slice, or nothing (a transparent preview that lets the
    /// raw video show through), as soon as the stage and the video differ in shape.
    /// </summary>
    private void LayoutPreview(PreviewVisual preview, BlurRegion region)
    {
        var video = _session!.Video!;
        var pixels = VideoCoordinateMapper.NormalizedToPixels(region.Bounds, video.DisplayPixelWidth, video.DisplayPixelHeight);
        // Use the export coverage (outward pixel alignment), so the preview never understates the masked rectangle.
        var rect = VideoCoordinateMapper.NormalizedToDisplay(new NormalizedRect(
            (double)pixels.X / video.DisplayPixelWidth, (double)pixels.Y / video.DisplayPixelHeight,
            (double)pixels.Width / video.DisplayPixelWidth, (double)pixels.Height / video.DisplayPixelHeight), Viewport);
        var width = Math.Max(1, rect.Width);
        var height = Math.Max(1, rect.Height);
        preview.Container.Width = width;
        preview.Container.Height = height;
        Canvas.SetLeft(preview.Container, rect.X);
        Canvas.SetTop(preview.Container, rect.Y);

        if (preview.Brush is null) return;
        preview.Brush.Viewbox = new Rect(rect.X, rect.Y, width, height);

        if (preview.PixelImage is not null)
        {
            var grid = CensorStrength.PixelGrid(pixels.Width, pixels.Height, region.Strength, region.CustomStrength);
            var points = CensorStrength.PreviewPointsPerBlock(pixels.Width, pixels.Height, grid);
            if (preview.PixelBitmap?.PixelWidth != grid.Width || preview.PixelBitmap.PixelHeight != grid.Height ||
                preview.PixelPoints?.PixelWidth != grid.Width * points)
            {
                preview.PixelPoints = new RenderTargetBitmap(grid.Width * points, grid.Height * points, 96, 96, PixelFormats.Pbgra32);
                preview.PixelBitmap = new WriteableBitmap(grid.Width, grid.Height, 96, 96, PixelFormats.Pbgra32, null);
                preview.PixelImage.Source = preview.PixelBitmap;
                using (var context = preview.PixelDrawing.RenderOpen())
                    context.DrawRectangle(preview.Brush, null, new Rect(0, 0, grid.Width * points, grid.Height * points));
                // Fill new surfaces immediately. Existing surfaces refresh once per preview frame, not per mouse event.
                RenderPixelPreview(preview);
            }
        }
        else if (preview.Container.Child is Canvas canvas && canvas.Children[0] is Rectangle sample && sample.Effect is BlurEffect blur)
        {
            blur.Radius = CensorStrength.PreviewBlurRadius(region.Strength, region.CustomStrength,
                Math.Max(width / pixels.Width, height / pixels.Height));
            // Mirror the crop into a padded surface before blurring. Otherwise WPF fades to transparent at
            // each edge, letting the unmasked video show through the supposedly blurred rectangle.
            var padding = Math.Ceiling(blur.Radius) + 1;
            preview.Brush.TileMode = TileMode.FlipXY;
            preview.Brush.ViewportUnits = BrushMappingMode.Absolute;
            preview.Brush.Viewport = new Rect(padding, padding, width, height);
            sample.Width = width + padding * 2;
            sample.Height = height + padding * 2;
            Canvas.SetLeft(sample, -padding);
            Canvas.SetTop(sample, -padding);
        }
    }

    /// <summary>WPF keeps composing every frame while anyone listens to Rendering, so listen only while a pixelated mask is showing.</summary>
    private void WatchFrames()
    {
        var needed = IsLoaded && _session?.Video is not null &&
                     _session.Regions.Any(region => region.Style == CensorStyle.Pixelate && IsActive(region));
        if (needed == _watchingFrames) return;
        _watchingFrames = needed;
        if (needed) CompositionTarget.Rendering += RefreshPixelPreviews;
        else CompositionTarget.Rendering -= RefreshPixelPreviews;
    }

    private void RefreshPixelPreviews(object? sender, EventArgs e)
    {
        if (!_mediaOpened || !IsVisible || e is not RenderingEventArgs frame || frame.RenderingTime < _nextPixelFrame) return;
        var started = Stopwatch.GetTimestamp();
        // Refresh even when paused: MediaElement completes seeks asynchronously. Reuse the small bitmaps.
        foreach (var region in _subscribed)
            if (region.Style == CensorStyle.Pixelate && IsActive(region) && _previews.TryGetValue(region.Id, out var preview))
                RenderPixelPreview(preview);
        // 30 times a second, but with many or very large masks no more than a third of the time: the window needs the rest.
        _nextPixelFrame = frame.RenderingTime + TimeSpanExtensions.Max(TimeSpan.FromMilliseconds(1000d / 30), Stopwatch.GetElapsedTime(started) * 3);
    }

    /// <summary>
    /// Gives every block the average of its picture, as the export does. WPF cannot do that itself: whatever the scaling mode, it draws
    /// a shrunken video from single points, which looks harsher than the export and flickers.
    /// </summary>
    private void RenderPixelPreview(PreviewVisual preview)
    {
        if (!_mediaOpened || preview.PixelPoints is not { } points || preview.PixelBitmap is not { } blocks) return;
        points.Clear();
        points.Render(preview.PixelDrawing);
        var stride = points.PixelWidth * 4;
        var pixels = ArrayPool<byte>.Shared.Rent(stride * points.PixelHeight);
        points.CopyPixels(pixels, stride, 0);
        PixelBlocks.Average(pixels, blocks.PixelWidth, blocks.PixelHeight, points.PixelWidth / blocks.PixelWidth);
        blocks.WritePixels(new Int32Rect(0, 0, blocks.PixelWidth, blocks.PixelHeight), pixels, blocks.PixelWidth * 4, 0);
        ArrayPool<byte>.Shared.Return(pixels);
    }

    private static OutlineVisual BuildOutline(bool withLabel)
    {
        var dashed = new Rectangle { StrokeDashArray = DashPattern, RadiusX = 3, RadiusY = 3, IsHitTestVisible = false };
        var label = new TextBlock
        {
            FontSize = 11, FontWeight = FontWeights.SemiBold,
            Background = Frozen(Color.FromArgb(175, 20, 20, 20)), Padding = new Thickness(3, 1, 3, 1),
            Margin = new Thickness(7, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            Effect = LabelShadow, Visibility = withLabel ? Visibility.Visible : Visibility.Collapsed
        };
        var grid = new Grid();
        grid.Children.Add(dashed);
        grid.Children.Add(label);
        var border = new Border { CornerRadius = new CornerRadius(3), IsHitTestVisible = false, ClipToBounds = true, Child = grid };
        return new OutlineVisual { Border = border, Dashed = dashed, Label = label };
    }

    private static void StyleOutline(OutlineVisual outline, bool selected, bool active, bool isDraft)
    {
        if (outline.Selected == selected && outline.Active == active) return;
        outline.Selected = selected;
        outline.Active = active;
        var border = outline.Border;
        if (active)
        {
            border.BorderThickness = new Thickness(selected ? 2 : 1.25);
            if (selected) border.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            else border.BorderBrush = ActiveOutlineBrush;
            border.Background = isDraft ? DraftFillBrush : null;
            border.Opacity = 1;
            outline.Dashed.Visibility = Visibility.Collapsed;
            outline.Label.Foreground = Brushes.White;
        }
        else
        {
            // Inactive (disabled or playhead outside range): thin dashed outline only, no preview.
            border.BorderThickness = new Thickness(0);
            border.BorderBrush = null;
            border.Background = null;
            border.Opacity = 0.85;
            outline.Dashed.Visibility = Visibility.Visible;
            outline.Dashed.StrokeThickness = selected ? 1.5 : 1;
            if (selected) outline.Dashed.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            else outline.Dashed.Stroke = InactiveOutlineBrush;
            outline.Label.Foreground = DimLabelBrush;
        }
    }

    private static void PlaceOutline(OutlineVisual outline, DisplayRect rect)
    {
        outline.Border.Width = Math.Max(1, rect.Width);
        outline.Border.Height = Math.Max(1, rect.Height);
        Canvas.SetLeft(outline.Border, rect.X);
        Canvas.SetTop(outline.Border, rect.Y);
    }

    private void PlaceHandles(DisplayRect rect, bool visible)
    {
        if (!visible)
        {
            foreach (var handle in _handles) handle.Visibility = Visibility.Collapsed;
            return;
        }
        Span<DisplayPoint> points = stackalloc DisplayPoint[HandleCount];
        FillHandlePoints(rect, points);
        for (var index = 0; index < HandleCount; index++)
        {
            var handle = _handles[index];
            handle.Visibility = Visibility.Visible;
            Canvas.SetLeft(handle, points[index].X - HandleSize / 2);
            Canvas.SetTop(handle, points[index].Y - HandleSize / 2);
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static DropShadowEffect FrozenShadow()
    {
        var effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .8 };
        effect.Freeze();
        return effect;
    }

    private static DoubleCollection FrozenDashes()
    {
        var dashes = new DoubleCollection([4, 3]);
        dashes.Freeze();
        return dashes;
    }
}
