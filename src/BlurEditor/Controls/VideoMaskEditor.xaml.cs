using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.ViewModels;

namespace BlurEditor.Controls;

public partial class VideoMaskEditor : UserControl
{
    private enum DragMode { None, Draw, Move, Resize }
    private enum Handle { None, NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }

    /// <summary>Cached live-preview visuals for one region; rebuilt only when the style/strength changes.</summary>
    private sealed class PreviewVisual
    {
        public required Border Container { get; init; }
        public required VisualBrush? Brush { get; init; }
        public required CensorStyle Style { get; init; }
        public required BlurStrength Strength { get; init; }
    }

    private EditorSessionViewModel? _session;
    private readonly List<BlurRegion> _subscribed = [];
    private readonly Dictionary<Guid, PreviewVisual> _previews = [];
    private DragMode _dragMode;
    private Handle _handle;
    private DisplayPoint _startNormalized;
    private NormalizedRect _originalBounds;
    private NormalizedRect? _draft;
    private bool _interactionStarted;
    private bool _isPlaying;
    private bool _mediaOpened;
    private TimeSpan _previewTime;

    public VideoMaskEditor()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
    }

    public BlurStrength DefaultStrength { get; set; } = BlurStrength.High;
    public bool IsPlaying => _isPlaying;
    public bool IsMediaOpened => _mediaOpened;
    public TimeSpan Position
    {
        get => Player.Position;
        set { if (_mediaOpened) Player.Position = value < TimeSpan.Zero ? TimeSpan.Zero : value; }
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
            var before = ActiveSignature();
            _previewTime = value;
            if (before != ActiveSignature()) Redraw();
        }
    }

    public event EventHandler? MediaOpened;
    public event EventHandler<ExceptionRoutedEventArgs>? MediaFailed;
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
        _session = session;
        _session.Regions.CollectionChanged += RegionsChanged;
        _session.PropertyChanged += SessionChanged;
        ResyncSubscriptions();
        Redraw();
    }

    public void LoadMedia(string path)
    {
        _mediaOpened = false;
        _isPlaying = false;
        Player.Stop();
        Player.Close();                       // a second Source on a Manual MediaElement never re-raises MediaOpened without this
        Player.Source = new Uri(path, UriKind.Absolute);
        Player.Play();                        // Manual mode: kick the pipeline so MediaOpened fires; paused again in Player_MediaOpened
        EmptyState.Visibility = Visibility.Collapsed;
        ToolHint.Visibility = Visibility.Visible;
    }

    public void ClearMedia()
    {
        Player.Stop();
        Player.Source = null;
        _mediaOpened = false;
        _isPlaying = false;
        EmptyState.Visibility = Visibility.Visible;
        ToolHint.Visibility = Visibility.Collapsed;
        Redraw();
    }

    public void Play() { if (!_mediaOpened) return; Player.Play(); _isPlaying = true; }
    public void Pause() { if (!_mediaOpened) return; Player.Pause(); _isPlaying = false; }
    public void TogglePlayback() { if (_isPlaying) Pause(); else Play(); }
    public void ShowBusy(string message) { BusyText.Text = message; BusyState.Visibility = Visibility.Visible; }
    public void HideBusy() => BusyState.Visibility = Visibility.Collapsed;
    public void SetPlayhead(TimeSpan time)
    {
        if (_session is not null) _session.CurrentTime = time;
        PreviewTime = time;
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        _mediaOpened = true;
        Player.Play();
        Player.Pause();
        Player.Position = TimeSpan.Zero;
        MediaOpened?.Invoke(this, EventArgs.Empty);
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _isPlaying = false;
        PlaybackEnded?.Invoke(this, EventArgs.Empty);
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _mediaOpened = false;
        _isPlaying = false;
        MediaFailed?.Invoke(this, e);
    }

    private void RegionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Reset (Clear) carries no OldItems, so resync against the live collection every time.
        ResyncSubscriptions();
        PruneStalePreviews();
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

    private void PruneStalePreviews()
    {
        if (_session is null) { _previews.Clear(); return; }
        var live = _session.Regions.Select(r => r.Id).ToHashSet();
        foreach (var id in _previews.Keys.Where(id => !live.Contains(id)).ToList()) _previews.Remove(id);
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSessionViewModel.SelectedRegion))
        {
            Redraw();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RegionChanged(object? sender, PropertyChangedEventArgs e) => Redraw();

    private DisplayRect Viewport => VideoCoordinateMapper.CalculateViewport(
        Overlay.ActualWidth, Overlay.ActualHeight, _session?.Video?.DisplayAspectRatio ?? 16d / 9d);

    private void Overlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_session?.Video is null) return;
        Focus();
        var position = e.GetPosition(Overlay);
        var point = new DisplayPoint(position.X, position.Y);

        if (e.ClickCount == 2)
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
            _session.SelectedRegion = null;
            return;
        }

        _handle = HitHandle(point);
        if (_handle != Handle.None && _session.SelectedRegion is not null)
        {
            BeginInteraction(DragMode.Resize, normalized, _session.SelectedRegion.Bounds);
        }
        else
        {
            var hit = HitRegion(point);
            if (hit is not null)
            {
                _session.SelectedRegion = hit;
                BeginInteraction(DragMode.Move, normalized, hit.Bounds);
            }
            else
            {
                _session.SelectedRegion = null;
                BeginInteraction(DragMode.Draw, normalized, default);
                _draft = new NormalizedRect(normalized.X, normalized.Y, 0, 0);
            }
        }
        Overlay.CaptureMouse();
        e.Handled = true;
    }

    private void BeginInteraction(DragMode mode, DisplayPoint normalized, NormalizedRect original)
    {
        _dragMode = mode;
        _startNormalized = normalized;
        _originalBounds = original;
        _interactionStarted = false;
    }

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_session?.Video is null) return;
        var position = e.GetPosition(Overlay);
        var point = new DisplayPoint(position.X, position.Y);

        // Update cursor based on what's under the mouse
        if (_dragMode == DragMode.None)
        {
            if (VideoCoordinateMapper.TryDisplayToNormalized(point, Viewport, out _))
            {
                var handle = HitHandle(point);
                if (handle != Handle.None)
                {
                    Overlay.Cursor = handle switch
                    {
                        Handle.NorthWest or Handle.SouthEast => Cursors.SizeNWSE,
                        Handle.NorthEast or Handle.SouthWest => Cursors.SizeNESW,
                        Handle.North or Handle.South => Cursors.SizeNS,
                        Handle.East or Handle.West => Cursors.SizeWE,
                        _ => Cursors.Arrow
                    };
                }
                else if (HitRegion(point) is not null)
                {
                    Overlay.Cursor = Cursors.SizeAll;
                }
                else
                {
                    Overlay.Cursor = Cursors.Cross;
                }
            }
            else
            {
                Overlay.Cursor = Cursors.Arrow;
            }
        }

        if (_dragMode == DragMode.None) return;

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
            EditStarting?.Invoke(this, EventArgs.Empty);
        }

        switch (_dragMode)
        {
            case DragMode.Draw:
                var left = Math.Min(_startNormalized.X, normalized.X);
                var top = Math.Min(_startNormalized.Y, normalized.Y);
                _draft = new NormalizedRect(left, top,
                    Math.Abs(normalized.X - _startNormalized.X), Math.Abs(normalized.Y - _startNormalized.Y));
                break;
            case DragMode.Move when _session.SelectedRegion is not null:
                var x = Math.Clamp(_originalBounds.X + normalized.X - _startNormalized.X, 0, 1 - _originalBounds.Width);
                var y = Math.Clamp(_originalBounds.Y + normalized.Y - _startNormalized.Y, 0, 1 - _originalBounds.Height);
                _session.SelectedRegion.Bounds = _originalBounds with { X = x, Y = y };
                break;
            case DragMode.Resize when _session.SelectedRegion is not null:
                _session.SelectedRegion.Bounds = Resize(_originalBounds, normalized, _handle);
                break;
        }
        Redraw();
    }

    private void Overlay_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => FinishInteraction();
    private void Overlay_MouseLeave(object sender, MouseEventArgs e) { if (e.LeftButton == MouseButtonState.Released) FinishInteraction(); }

    private void FinishInteraction()
    {
        if (_dragMode == DragMode.None) return;
        Overlay.ReleaseMouseCapture();
        Overlay.Cursor = Cursors.Arrow;
        if (_dragMode == DragMode.Draw && _draft is { } draft && draft.Width >= 0.01 && draft.Height >= 0.01)
            _session?.AddRegion(draft, DefaultStrength);
        _draft = null;
        _dragMode = DragMode.None;
        _handle = Handle.None;
        if (_interactionStarted) EditCommitted?.Invoke(this, EventArgs.Empty);
        _interactionStarted = false;
        Redraw();
    }

    private static NormalizedRect Resize(NormalizedRect original, DisplayPoint point, Handle handle)
    {
        const double minimum = 0.01;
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

    private BlurRegion? HitRegion(DisplayPoint point)
    {
        if (_session is null) return null;
        for (var index = _session.Regions.Count - 1; index >= 0; index--)
            if (VideoCoordinateMapper.NormalizedToDisplay(_session.Regions[index].Bounds, Viewport).Contains(point))
                return _session.Regions[index];
        return null;
    }

    private Handle HitHandle(DisplayPoint point)
    {
        if (_session?.SelectedRegion is null) return Handle.None;
        var rect = VideoCoordinateMapper.NormalizedToDisplay(_session.SelectedRegion.Bounds, Viewport);
        var handles = HandlePoints(rect);
        foreach (var (handle, location) in handles)
            if (Math.Abs(point.X - location.X) <= 8 && Math.Abs(point.Y - location.Y) <= 8) return handle;
        return Handle.None;
    }

    private static IEnumerable<(Handle Handle, DisplayPoint Point)> HandlePoints(DisplayRect rect)
    {
        var centerX = rect.X + rect.Width / 2;
        var centerY = rect.Y + rect.Height / 2;
        yield return (Handle.NorthWest, new DisplayPoint(rect.X, rect.Y));
        yield return (Handle.North, new DisplayPoint(centerX, rect.Y));
        yield return (Handle.NorthEast, new DisplayPoint(rect.Right, rect.Y));
        yield return (Handle.East, new DisplayPoint(rect.Right, centerY));
        yield return (Handle.SouthEast, new DisplayPoint(rect.Right, rect.Bottom));
        yield return (Handle.South, new DisplayPoint(centerX, rect.Bottom));
        yield return (Handle.SouthWest, new DisplayPoint(rect.X, rect.Bottom));
        yield return (Handle.West, new DisplayPoint(rect.X, centerY));
    }

    // ---------------------------------------------------------------- rendering

    private bool IsActive(BlurRegion region) =>
        region.Enabled && (region.TimingMode == MaskTimingMode.EntireVideo ||
                           (_previewTime >= region.Start && _previewTime <= region.End));

    /// <summary>Bitmask of which regions are active at the current preview time; used to skip no-op redraws on tick.</summary>
    private ulong ActiveSignature()
    {
        if (_session is null) return 0;
        ulong signature = 0;
        for (var index = 0; index < _session.Regions.Count; index++)
            if (IsActive(_session.Regions[index])) signature ^= 1UL << (index % 64);
        return signature;
    }

    private void Redraw()
    {
        if (Overlay is null) return;
        Overlay.Children.Clear();
        if (_session?.Video is null) return;
        var viewport = Viewport;
        Overlay.Clip = new RectangleGeometry(new Rect(viewport.X, viewport.Y, viewport.Width, viewport.Height));
        var selectedRect = default(DisplayRect);
        var hasSelected = false;

        // Pass 1: live previews (underneath every outline so labels/handles stay readable).
        foreach (var region in _session.Regions)
        {
            if (!IsActive(region)) continue;
            var rect = VideoCoordinateMapper.NormalizedToDisplay(region.Bounds, viewport);
            var preview = GetPreview(region);
            LayoutPreview(preview, rect);
            Overlay.Children.Add(preview.Container);
        }

        // Pass 2: outlines + labels.
        foreach (var region in _session.Regions)
        {
            var selected = ReferenceEquals(region, _session.SelectedRegion);
            var rect = VideoCoordinateMapper.NormalizedToDisplay(region.Bounds, viewport);
            AddOutline(region, rect, selected, IsActive(region));
            if (selected) { selectedRect = rect; hasSelected = true; }
        }
        if (_draft is { } draft)
        {
            var rect = VideoCoordinateMapper.NormalizedToDisplay(draft, viewport);
            AddOutline(null, rect, true, true);
            selectedRect = rect; hasSelected = true;
        }

        // Pass 3: handles on top of everything.
        if (hasSelected) AddHandles(selectedRect);
    }

    private PreviewVisual GetPreview(BlurRegion region)
    {
        if (_previews.TryGetValue(region.Id, out var existing) &&
            existing.Style == region.Style && existing.Strength == region.Strength)
            return existing;

        var created = BuildPreview(region.Style, region.Strength);
        _previews[region.Id] = created;
        return created;
    }

    private PreviewVisual BuildPreview(CensorStyle style, BlurStrength strength)
    {
        var container = new Border { IsHitTestVisible = false, ClipToBounds = true, CornerRadius = new CornerRadius(2) };
        VisualBrush? brush = null;

        switch (style)
        {
            case CensorStyle.Solid:
                container.Child = new Rectangle { Fill = Brushes.Black };
                break;

            case CensorStyle.Pixelate:
            {
                brush = CreatePlayerBrush();
                var grid = new Grid();
                var sample = new Rectangle { Fill = brush, Effect = new BlurEffect { Radius = 4, KernelType = KernelType.Box, RenderingBias = RenderingBias.Performance } };
                RenderOptions.SetBitmapScalingMode(sample, BitmapScalingMode.NearestNeighbor);
                RenderOptions.SetEdgeMode(sample, EdgeMode.Aliased);
                var checker = new Rectangle();
                checker.SetResourceReference(Shape.FillProperty, "PixelateCheckerBrush");
                grid.Children.Add(sample);
                grid.Children.Add(checker);
                container.Child = grid;
                break;
            }

            default:
            {
                brush = CreatePlayerBrush();
                var radius = strength switch { BlurStrength.Low => 6, BlurStrength.Medium => 12, _ => 20 };
                container.Child = new Rectangle
                {
                    Fill = brush,
                    Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance }
                };
                break;
            }
        }

        return new PreviewVisual { Container = container, Brush = brush, Style = style, Strength = strength };
    }

    private VisualBrush CreatePlayerBrush() => new()
    {
        Visual = Player,
        ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
        ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
        Viewport = new Rect(0, 0, 1, 1),
        Stretch = Stretch.Fill,
        AutoLayoutContent = false
    };

    /// <summary>
    /// Positions a cached preview over <paramref name="rect"/> and points its VisualBrush at the matching
    /// slice of the Player. The Player fills the whole stage (letterboxed internally), so the viewbox is the
    /// display rect expressed relative to the stage, not the region's video-normalized bounds.
    /// </summary>
    private void LayoutPreview(PreviewVisual preview, DisplayRect rect)
    {
        var width = Math.Max(1, rect.Width);
        var height = Math.Max(1, rect.Height);
        preview.Container.Width = width;
        preview.Container.Height = height;
        Canvas.SetLeft(preview.Container, rect.X);
        Canvas.SetTop(preview.Container, rect.Y);

        if (preview.Brush is null) return;
        var stageWidth = Math.Max(1, Player.ActualWidth);
        var stageHeight = Math.Max(1, Player.ActualHeight);
        preview.Brush.Viewbox = new Rect(
            Math.Clamp(rect.X / stageWidth, 0, 1), Math.Clamp(rect.Y / stageHeight, 0, 1),
            Math.Clamp(width / stageWidth, 0, 1), Math.Clamp(height / stageHeight, 0, 1));
    }

    private void AddOutline(BlurRegion? region, DisplayRect rect, bool selected, bool active)
    {
        var border = new Border
        {
            Width = Math.Max(1, rect.Width), Height = Math.Max(1, rect.Height),
            CornerRadius = new CornerRadius(3), IsHitTestVisible = false, ClipToBounds = true
        };

        if (active)
        {
            border.BorderThickness = new Thickness(selected ? 2 : 1.25);
            border.BorderBrush = selected ? FindBrush("AccentBrush") : new SolidColorBrush(Color.FromArgb(210, 225, 232, 244));
            if (region is null) border.Background = new SolidColorBrush(Color.FromArgb(50, 109, 141, 255));
        }
        else
        {
            // Inactive (disabled or playhead outside range): thin dashed outline only, no preview.
            border.BorderThickness = new Thickness(0);
            var dashed = new Rectangle
            {
                StrokeThickness = selected ? 1.5 : 1,
                StrokeDashArray = [4, 3],
                Stroke = selected ? FindBrush("AccentBrush") : new SolidColorBrush(Color.FromArgb(150, 225, 232, 244)),
                RadiusX = 3, RadiusY = 3, IsHitTestVisible = false
            };
            border.Child = dashed;
            border.Opacity = 0.85;
        }

        if (region is not null)
        {
            var label = new TextBlock
            {
                Text = region.Name, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(7, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .8 }
            };
            if (border.Child is null) border.Child = label;
            else
            {
                var existing = border.Child;
                border.Child = null;
                var grid = new Grid();
                grid.Children.Add(existing);
                grid.Children.Add(label);
                border.Child = grid;
            }
        }

        Canvas.SetLeft(border, rect.X); Canvas.SetTop(border, rect.Y); Overlay.Children.Add(border);
    }

    private void AddHandles(DisplayRect rect)
    {
        foreach (var (_, point) in HandlePoints(rect))
        {
            var handle = new Ellipse
            {
                Width = 10, Height = 10, Fill = Brushes.White, Stroke = FindBrush("AccentBrush"),
                StrokeThickness = 2, IsHitTestVisible = false
            };
            Canvas.SetLeft(handle, point.X - 5); Canvas.SetTop(handle, point.Y - 5); Overlay.Children.Add(handle);
        }
    }

    private Brush FindBrush(string key) => (Brush)FindResource(key);
}
