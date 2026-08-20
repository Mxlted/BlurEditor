using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BlurEditor.Models;

namespace BlurEditor.Controls;

/// <summary>
/// Compact multi-lane timeline: a time ruler on top and one lane per <see cref="BlurRegion"/> below.
/// The selected lane exposes drag handles (when the region uses a custom range) that mutate
/// <see cref="BlurRegion.Start"/>/<see cref="BlurRegion.End"/> directly, bracketed by
/// <see cref="EditStarting"/>/<see cref="EditCompleted"/> so the host can record undo snapshots.
/// </summary>
public sealed partial class MaskTimeline : UserControl
{
    private const double LaneHeight = 18;
    private const double BarInset = 3;
    private const double HandleWidth = 8;
    private const double HandleHitSlop = 4;
    private static readonly TimeSpan MinimumLength = TimeSpan.FromSeconds(0.1);

    private enum DragMode { None, Move, ResizeStart, ResizeEnd }

    public static readonly DependencyProperty RegionsProperty = DependencyProperty.Register(
        nameof(Regions), typeof(IEnumerable<BlurRegion>), typeof(MaskTimeline),
        new PropertyMetadata(null, OnRegionsChanged));

    public static readonly DependencyProperty SelectedRegionProperty = DependencyProperty.Register(
        nameof(SelectedRegion), typeof(BlurRegion), typeof(MaskTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MaskTimeline)d).Redraw()));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(TimeSpan), typeof(MaskTimeline),
        new PropertyMetadata(TimeSpan.Zero, (d, _) => ((MaskTimeline)d).Redraw()));

    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(TimeSpan), typeof(MaskTimeline),
        new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MaskTimeline)d).UpdatePlayhead()));

    private readonly List<BlurRegion> _subscribed = [];
    private INotifyCollectionChanged? _observed;
    private DragMode _dragMode;
    private BlurRegion? _dragRegion;
    private TimeSpan _dragOriginalStart;
    private TimeSpan _dragOriginalEnd;
    private double _dragStartX;
    private bool _dragChanged;
    private bool _rulerScrubbing;

    public MaskTimeline()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
        // The scrollbar appearing or disappearing changes the usable track width; redraw only then, never on
        // a plain scroll, so this cannot turn into a layout loop.
        LaneScroller.ScrollChanged += (_, args) => { if (args.ViewportWidthChange != 0) Redraw(); };
    }

    public IEnumerable<BlurRegion>? Regions
    {
        get => (IEnumerable<BlurRegion>?)GetValue(RegionsProperty);
        set => SetValue(RegionsProperty, value);
    }

    public BlurRegion? SelectedRegion
    {
        get => (BlurRegion?)GetValue(SelectedRegionProperty);
        set => SetValue(SelectedRegionProperty, value);
    }

    public TimeSpan Duration
    {
        get => (TimeSpan)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public TimeSpan Position
    {
        get => (TimeSpan)GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    /// <summary>Fired once at mouse-down on a handle or bar, before any mutation.</summary>
    public event EventHandler? EditStarting;
    /// <summary>Fired once at mouse-up after a drag that actually changed a region.</summary>
    public event EventHandler? EditCompleted;
    /// <summary>Fired when the user clicks the ruler or an empty area; argument is the requested time.</summary>
    public event EventHandler<TimeSpan>? SeekRequested;

    // ---------------------------------------------------------------- subscriptions

    private static void OnRegionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var timeline = (MaskTimeline)d;
        if (timeline._observed is not null) timeline._observed.CollectionChanged -= timeline.RegionsCollectionChanged;
        timeline._observed = e.NewValue as INotifyCollectionChanged;
        if (timeline._observed is not null) timeline._observed.CollectionChanged += timeline.RegionsCollectionChanged;
        timeline.ResyncSubscriptions();
        timeline.Redraw();
    }

    private void RegionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Reset (Clear) carries no OldItems, so always resync against the live collection.
        ResyncSubscriptions();
        Redraw();
    }

    private void ResyncSubscriptions()
    {
        foreach (var region in _subscribed) region.PropertyChanged -= RegionChanged;
        _subscribed.Clear();
        if (Regions is null) return;
        foreach (var region in Regions)
        {
            region.PropertyChanged += RegionChanged;
            _subscribed.Add(region);
        }
    }

    private void RegionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BlurRegion.Bounds) or nameof(BlurRegion.Strength)) return;
        Redraw();
    }

    // ---------------------------------------------------------------- geometry helpers

    /// <summary>
    /// Width of the time track. Once the lane scroller shows a vertical scrollbar (more than five masks) its
    /// viewport is narrower than the control, so the ruler, the lanes and the playhead all have to shrink with
    /// it — otherwise the right edge of every lane is clipped and the end handle of a mask that runs to the end
    /// of the video cannot be grabbed.
    /// </summary>
    private double TrackWidth
    {
        get
        {
            var viewport = LaneScroller?.ViewportWidth ?? 0;
            return Math.Max(1, viewport > 0 ? viewport : Root.ActualWidth);
        }
    }

    private double TotalSeconds => Math.Max(0.001, Duration.TotalSeconds);

    private double TimeToX(TimeSpan time) => Math.Clamp(time.TotalSeconds / TotalSeconds, 0, 1) * TrackWidth;
    private TimeSpan XToTime(double x) => TimeSpan.FromSeconds(Math.Clamp(x / TrackWidth, 0, 1) * TotalSeconds);

    private List<BlurRegion> RegionList => Regions?.ToList() ?? [];

    private (double Start, double End) BarExtent(BlurRegion region) =>
        region.TimingMode == MaskTimingMode.EntireVideo
            ? (0, TrackWidth)
            : (TimeToX(region.Start), TimeToX(region.End));

    // ---------------------------------------------------------------- rendering

    private void Redraw()
    {
        if (Ruler is null || Lanes is null) return;
        DrawRuler();
        DrawLanes();
        UpdatePlayhead();
    }

    private void DrawRuler()
    {
        Ruler.Children.Clear();
        var width = TrackWidth;
        var baseline = new Rectangle { Width = width, Height = 1 };
        baseline.SetResourceReference(Shape.FillProperty, "BorderBrush");
        Canvas.SetTop(baseline, Ruler.Height - 1);
        Ruler.Children.Add(baseline);

        var total = TotalSeconds;
        if (Duration <= TimeSpan.Zero || width < 40) return;

        var step = ChooseTickStep(total);
        for (var t = 0d; t <= total + 1e-6; t += step)
        {
            var x = Math.Round(t / total * width);
            var tick = new Rectangle { Width = 1, Height = 5 };
            tick.SetResourceReference(Shape.FillProperty, "MutedTextBrush");
            Canvas.SetLeft(tick, Math.Min(x, width - 1));
            Canvas.SetTop(tick, Ruler.Height - 6);
            Ruler.Children.Add(tick);

            var label = new TextBlock { Text = FormatTick(t), FontSize = 10 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var labelX = x + 3;
            if (labelX + label.DesiredSize.Width > width) labelX = x - label.DesiredSize.Width - 3;
            if (labelX < 0) continue;
            Canvas.SetLeft(label, labelX);
            Canvas.SetTop(label, 0);
            Ruler.Children.Add(label);
        }

        // Minor ticks between labels.
        var minor = step / (step >= 60 ? 4 : 5);
        for (var t = minor; t < total; t += minor)
        {
            if (Math.Abs(t % step) < 1e-6 || Math.Abs(step - t % step) < 1e-6) continue;
            var tick = new Rectangle { Width = 1, Height = 2, Opacity = 0.7 };
            tick.SetResourceReference(Shape.FillProperty, "MutedTextBrush");
            Canvas.SetLeft(tick, Math.Round(t / total * width));
            Canvas.SetTop(tick, Ruler.Height - 3);
            Ruler.Children.Add(tick);
        }
    }

    private static double ChooseTickStep(double totalSeconds)
    {
        double[] candidates = [0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200];
        foreach (var candidate in candidates)
        {
            var count = totalSeconds / candidate;
            if (count <= 8) return candidate;
        }
        return candidates[^1] * Math.Ceiling(totalSeconds / (candidates[^1] * 8));
    }

    private static string FormatTick(double seconds)
    {
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }

    private void DrawLanes()
    {
        Lanes.Children.Clear();
        var regions = RegionList;
        var width = TrackWidth;
        Lanes.Width = width;
        Lanes.Height = Math.Max(1, regions.Count) * LaneHeight;

        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            var top = index * LaneHeight;
            var selected = ReferenceEquals(region, SelectedRegion);

            // Lane separator.
            var separator = new Rectangle { Width = width, Height = 1, Opacity = 0.5 };
            separator.SetResourceReference(Shape.FillProperty, "BorderBrush");
            Canvas.SetTop(separator, top + LaneHeight - 1);
            Lanes.Children.Add(separator);

            if (selected)
            {
                var highlight = new Rectangle { Width = width, Height = LaneHeight, Opacity = 0.08 };
                highlight.SetResourceReference(Shape.FillProperty, "AccentBrush");
                Canvas.SetTop(highlight, top);
                Lanes.Children.Add(highlight);
            }

            var (startX, endX) = BarExtent(region);
            var barWidth = Math.Max(2, endX - startX);
            var entire = region.TimingMode == MaskTimingMode.EntireVideo;

            var bar = new Border
            {
                Width = barWidth,
                Height = LaneHeight - BarInset * 2,
                CornerRadius = new CornerRadius(3),
                ClipToBounds = true,
                Opacity = region.Enabled ? (entire ? 0.75 : 1) : 0.4,
                BorderThickness = new Thickness(selected ? 0 : 1),
                Tag = region
            };
            bar.SetResourceReference(Border.BackgroundProperty, selected ? "AccentBrush" : (entire ? "TimelineHatchBrush" : "SurfaceRaisedBrush"));
            bar.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            if (selected && entire) bar.Background = BuildSelectedHatch();

            var label = new TextBlock
            {
                Text = region.Name,
                FontSize = 10.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(selected && !entire ? HandleWidth + 3 : 6, 0, 4, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            if (selected) label.Foreground = Brushes.White;
            else label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            bar.Child = label;

            Canvas.SetLeft(bar, startX);
            Canvas.SetTop(bar, top + BarInset);
            Lanes.Children.Add(bar);

            if (!selected || entire) continue;

            foreach (var (x, left) in new[] { (startX, true), (endX - HandleWidth, false) })
            {
                var handle = new Border
                {
                    Width = HandleWidth,
                    Height = LaneHeight - BarInset * 2,
                    Background = Brushes.White,
                    Opacity = 0.92,
                    CornerRadius = left ? new CornerRadius(3, 0, 0, 3) : new CornerRadius(0, 3, 3, 0),
                    Cursor = Cursors.SizeWE
                };
                handle.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                handle.BorderThickness = new Thickness(1);
                var grip = new Rectangle { Width = 1.5, Height = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                grip.SetResourceReference(Shape.FillProperty, "AccentBrush");
                handle.Child = grip;
                Canvas.SetLeft(handle, Math.Clamp(x, 0, width - HandleWidth));
                Canvas.SetTop(handle, top + BarInset);
                Lanes.Children.Add(handle);
            }
        }
    }

    private Brush BuildSelectedHatch()
    {
        var accent = TryFindResource("AccentBrush") as SolidColorBrush;
        var color = accent?.Color ?? Color.FromRgb(0x6D, 0x8D, 0xFF);
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(color) { Opacity = 0.65 }, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush(Colors.White) { Opacity = 0.35 }, 1.5), Geometry.Parse("M -2,8 L 8,-2 M 2,10 L 10,2")));
        var brush = new DrawingBrush(group) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    private void UpdatePlayhead()
    {
        if (PlayheadLayer is null || Playhead is null || Root is null) return;
        var visible = Duration > TimeSpan.Zero && Root.ActualWidth > 0;
        Playhead.Visibility = PlayheadCap.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        var x = Math.Round(TimeToX(Position));
        var height = Math.Max(0, Ruler.ActualHeight + LaneScroller.ActualHeight);
        Playhead.Height = height;
        Canvas.SetLeft(Playhead, Math.Clamp(x - 1, 0, Math.Max(0, TrackWidth - 2)));
        Canvas.SetTop(Playhead, 0);
        Canvas.SetLeft(PlayheadCap, Math.Clamp(x - 4, 0, Math.Max(0, TrackWidth - 8)));
        Canvas.SetTop(PlayheadCap, 0);
    }

    // ---------------------------------------------------------------- ruler interaction

    private void Ruler_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Duration <= TimeSpan.Zero) return;
        _rulerScrubbing = true;
        Ruler.CaptureMouse();
        SeekRequested?.Invoke(this, Snap(XToTime(e.GetPosition(Root).X)));
        e.Handled = true;
    }

    private void Ruler_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_rulerScrubbing || e.LeftButton != MouseButtonState.Pressed) return;
        SeekRequested?.Invoke(this, Snap(XToTime(e.GetPosition(Root).X)));
    }

    private void Ruler_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_rulerScrubbing) return;
        _rulerScrubbing = false;
        Ruler.ReleaseMouseCapture();
    }

    // ---------------------------------------------------------------- lane interaction

    private void Lanes_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(Lanes);
        var regions = RegionList;
        var index = (int)Math.Floor(point.Y / LaneHeight);
        if (index < 0 || index >= regions.Count)
        {
            if (Duration > TimeSpan.Zero) SeekRequested?.Invoke(this, Snap(XToTime(point.X)));
            return;
        }

        var region = regions[index];
        var wasSelected = ReferenceEquals(region, SelectedRegion);
        if (!wasSelected) SelectedRegion = region;

        var (startX, endX) = BarExtent(region);
        var mode = DragMode.None;
        if (region.TimingMode == MaskTimingMode.CustomRange && Duration > TimeSpan.Zero)
        {
            if (point.X >= startX - HandleHitSlop && point.X <= startX + HandleWidth + HandleHitSlop) mode = DragMode.ResizeStart;
            else if (point.X >= endX - HandleWidth - HandleHitSlop && point.X <= endX + HandleHitSlop) mode = DragMode.ResizeEnd;
            else if (point.X > startX && point.X < endX) mode = DragMode.Move;
        }

        if (mode == DragMode.None)
        {
            // Click outside the bar on a lane: select + seek.
            var inside = point.X >= startX && point.X <= endX;
            if (!inside && Duration > TimeSpan.Zero) SeekRequested?.Invoke(this, Snap(XToTime(point.X)));
            e.Handled = true;
            return;
        }

        _dragMode = mode;
        _dragRegion = region;
        _dragOriginalStart = region.Start;
        _dragOriginalEnd = region.End;
        _dragStartX = point.X;
        _dragChanged = false;
        EditStarting?.Invoke(this, EventArgs.Empty);
        Lanes.CaptureMouse();
        e.Handled = true;
    }

    private void Lanes_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(Lanes);
        if (_dragMode == DragMode.None)
        {
            Lanes.Cursor = HoverCursor(point);
            return;
        }
        if (_dragRegion is null) return;

        var snap = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var deltaSeconds = (point.X - _dragStartX) / TrackWidth * TotalSeconds;
        var duration = Duration;
        var length = _dragOriginalEnd - _dragOriginalStart;
        TimeSpan newStart = _dragOriginalStart, newEnd = _dragOriginalEnd;

        switch (_dragMode)
        {
            case DragMode.Move:
            {
                var start = _dragOriginalStart + TimeSpan.FromSeconds(deltaSeconds);
                start = snap ? SnapWhole(start) : MagnetMove(start, length);
                var maxStart = duration - length;
                if (maxStart < TimeSpan.Zero) maxStart = TimeSpan.Zero;
                start = Clamp(start, TimeSpan.Zero, maxStart);
                newStart = start;
                newEnd = start + length;
                break;
            }
            case DragMode.ResizeStart:
            {
                var start = _dragOriginalStart + TimeSpan.FromSeconds(deltaSeconds);
                start = snap ? SnapWhole(start) : Magnet(start);
                var maxStart = _dragOriginalEnd - MinimumLength;
                if (maxStart < TimeSpan.Zero) maxStart = TimeSpan.Zero;
                newStart = Clamp(start, TimeSpan.Zero, maxStart);
                break;
            }
            case DragMode.ResizeEnd:
            {
                var end = _dragOriginalEnd + TimeSpan.FromSeconds(deltaSeconds);
                end = snap ? SnapWhole(end) : Magnet(end);
                var minEnd = _dragOriginalStart + MinimumLength;
                if (minEnd > duration) minEnd = duration;
                newEnd = Clamp(end, minEnd, duration);
                break;
            }
        }

        if (newEnd < newStart) newEnd = newStart;
        if (newStart != _dragRegion.Start || newEnd != _dragRegion.End)
        {
            // Order the writes so Start <= End holds at every intermediate step.
            if (newStart > _dragRegion.End) { _dragRegion.End = newEnd; _dragRegion.Start = newStart; }
            else { _dragRegion.Start = newStart; _dragRegion.End = newEnd; }
            _dragChanged = true;
        }
    }

    private void Lanes_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode == DragMode.None) return;
        Lanes.ReleaseMouseCapture();
        // Releasing capture normally raises LostMouseCapture; finish here too in case the capture was never
        // acquired, otherwise the drag would stay live and keep resizing the region with no button pressed.
        FinishDrag();
        e.Handled = true;
    }

    private void Lanes_LostMouseCapture(object sender, MouseEventArgs e) => FinishDrag();

    private void FinishDrag()
    {
        if (_dragMode == DragMode.None) return;
        var changed = _dragChanged && _dragRegion is not null &&
                      (_dragRegion.Start != _dragOriginalStart || _dragRegion.End != _dragOriginalEnd);
        _dragMode = DragMode.None;
        _dragRegion = null;
        _dragChanged = false;
        Lanes.Cursor = Cursors.Arrow;
        if (changed) EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    private Cursor HoverCursor(Point point)
    {
        var regions = RegionList;
        var index = (int)Math.Floor(point.Y / LaneHeight);
        if (index < 0 || index >= regions.Count) return Cursors.Arrow;
        var region = regions[index];
        if (!ReferenceEquals(region, SelectedRegion) || region.TimingMode != MaskTimingMode.CustomRange) return Cursors.Hand;
        var (startX, endX) = BarExtent(region);
        if (point.X >= startX - HandleHitSlop && point.X <= startX + HandleWidth + HandleHitSlop) return Cursors.SizeWE;
        if (point.X >= endX - HandleWidth - HandleHitSlop && point.X <= endX + HandleHitSlop) return Cursors.SizeWE;
        if (point.X > startX && point.X < endX) return Cursors.SizeAll;
        return Cursors.Hand;
    }

    // ---------------------------------------------------------------- time helpers

    private TimeSpan Snap(TimeSpan time) =>
        (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? Clamp(SnapWhole(time), TimeSpan.Zero, Duration) : time;

    private static TimeSpan SnapWhole(TimeSpan time) => TimeSpan.FromSeconds(Math.Round(time.TotalSeconds));

    private const double MagnetPixels = 7;

    /// <summary>Snaps <paramref name="time"/> to the playhead when within a few pixels of it.</summary>
    private TimeSpan Magnet(TimeSpan time) =>
        Math.Abs(TimeToX(time) - TimeToX(Position)) <= MagnetPixels ? Position : time;

    /// <summary>For a whole-bar move: snap whichever edge (start or end) is closest to the playhead.</summary>
    private TimeSpan MagnetMove(TimeSpan start, TimeSpan length)
    {
        var snappedStart = Magnet(start);
        if (snappedStart != start) return snappedStart;
        var snappedEnd = Magnet(start + length);
        return snappedEnd - length;
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;
}
