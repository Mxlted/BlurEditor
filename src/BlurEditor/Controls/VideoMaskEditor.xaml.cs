using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.ViewModels;

namespace BlurEditor.Controls;

public partial class VideoMaskEditor : UserControl
{
    private enum DragMode { None, Draw, Move, Resize }
    private enum Handle { None, NorthWest, North, NorthEast, East, SouthEast, South, SouthWest, West }

    private EditorSessionViewModel? _session;
    private DragMode _dragMode;
    private Handle _handle;
    private DisplayPoint _startNormalized;
    private NormalizedRect _originalBounds;
    private NormalizedRect? _draft;
    private bool _interactionStarted;
    private bool _isPlaying;
    private bool _mediaOpened;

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

    public event EventHandler? MediaOpened;
    public event EventHandler<ExceptionRoutedEventArgs>? MediaFailed;
    public event EventHandler? PlaybackEnded;
    public event EventHandler? EditStarting;
    public event EventHandler? EditCommitted;
    public event EventHandler? SelectionChanged;

    public void Attach(EditorSessionViewModel session)
    {
        if (_session is not null)
        {
            _session.Regions.CollectionChanged -= RegionsChanged;
            _session.PropertyChanged -= SessionChanged;
            foreach (var region in _session.Regions) region.PropertyChanged -= RegionChanged;
        }
        _session = session;
        _session.Regions.CollectionChanged += RegionsChanged;
        _session.PropertyChanged += SessionChanged;
        foreach (var region in _session.Regions) region.PropertyChanged += RegionChanged;
        Redraw();
    }

    public void LoadMedia(string path)
    {
        _mediaOpened = false;
        _isPlaying = false;
        Player.Stop();
        Player.Source = new Uri(path, UriKind.Absolute);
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
    public void SetPlayhead(TimeSpan time) { if (_session is not null) _session.CurrentTime = time; Redraw(); }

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
        if (e.OldItems is not null) foreach (BlurRegion item in e.OldItems) item.PropertyChanged -= RegionChanged;
        if (e.NewItems is not null) foreach (BlurRegion item in e.NewItems) item.PropertyChanged += RegionChanged;
        Redraw();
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

    private void Redraw()
    {
        if (Overlay is null) return;
        Overlay.Children.Clear();
        if (_session?.Video is null) return;
        var viewport = Viewport;
        Overlay.Clip = new RectangleGeometry(new Rect(viewport.X, viewport.Y, viewport.Width, viewport.Height));
        foreach (var region in _session.Regions)
        {
            var selected = ReferenceEquals(region, _session.SelectedRegion);
            var active = region.Enabled && (region.TimingMode == MaskTimingMode.EntireVideo ||
                (_session.CurrentTime >= region.Start && _session.CurrentTime <= region.End));
            AddRegionVisual(region, VideoCoordinateMapper.NormalizedToDisplay(region.Bounds, viewport), selected, active);
        }
        if (_draft is { } draft)
            AddRegionVisual(null, VideoCoordinateMapper.NormalizedToDisplay(draft, viewport), true, true);
    }

    private void AddRegionVisual(BlurRegion? region, DisplayRect rect, bool selected, bool active)
    {
        var border = new Border
        {
            Width = Math.Max(1, rect.Width), Height = Math.Max(1, rect.Height),
            BorderThickness = new Thickness(selected ? 2 : 1.25),
            BorderBrush = selected ? FindBrush("AccentBrush") : new SolidColorBrush(Color.FromArgb(210, 225, 232, 244)),
            Background = CreateMaskBrush(active ? (byte)110 : (byte)45),
            CornerRadius = new CornerRadius(3), IsHitTestVisible = false,
            Child = region is null ? null : new TextBlock
            {
                Text = region.Name, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(7, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = .8 }
            }
        };
        if (!active)
        {
            border.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 225, 232, 244));
            border.Opacity = 0.6;
        }
        Canvas.SetLeft(border, rect.X); Canvas.SetTop(border, rect.Y); Overlay.Children.Add(border);
        if (!selected) return;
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

    private static Brush CreateMaskBrush(byte alpha)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(alpha, 48, 58, 74)), null,
            new RectangleGeometry(new Rect(0, 0, 12, 12))));
        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)Math.Min(200, alpha + 50), 215, 226, 244)), 2);
        group.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M -3,12 L 12,-3 M 3,15 L 15,3")));
        return new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 12, 12), ViewportUnits = BrushMappingMode.Absolute };
    }

    private Brush FindBrush(string key) => (Brush)FindResource(key);
}
