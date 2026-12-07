using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Controls;

/// <summary>
/// Compact multi-lane timeline: a time ruler on top, the clip strip (trim/cut) below it and one lane per
/// <see cref="BlurRegion"/> underneath. The selected lane exposes drag handles (when the region uses a custom range)
/// that mutate <see cref="BlurRegion.Start"/>/<see cref="BlurRegion.End"/> directly, bracketed by
/// <see cref="EditStarting"/>/<see cref="EditCompleted"/> so the host can record undo snapshots. Every
/// <see cref="EditStarting"/> is answered by exactly one <see cref="EditCompleted"/> (a no-op pair is dropped by the
/// host's fingerprint check), so the host's pending snapshot can never be left dangling.
/// </summary>
public sealed partial class MaskTimeline : UserControl
{
    public const double LaneHeight = 24;
    private const double BarInset = 3;
    private const double HandleWidth = 8;
    private const double HandleHitSlop = 4;
    private const double TrimHandleWidth = 9;
    private const double MagnetPixels = 7;

    private enum DragMode { None, Move, ResizeStart, ResizeEnd, TrimStart, TrimEnd }

    private static readonly SolidColorBrush WhiteBrush = Frozen(Colors.White, 1);
    private static readonly SolidColorBrush SelectedSegmentFill = Frozen(Colors.White, 0.18);

    public static readonly DependencyProperty RegionsProperty = DependencyProperty.Register(
        nameof(Regions), typeof(IEnumerable<BlurRegion>), typeof(MaskTimeline),
        new PropertyMetadata(null, OnRegionsChanged));

    public static readonly DependencyProperty SelectedRegionProperty = DependencyProperty.Register(
        nameof(SelectedRegion), typeof(BlurRegion), typeof(MaskTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedRegionChanged));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(TimeSpan), typeof(MaskTimeline),
        new PropertyMetadata(TimeSpan.Zero, (d, _) => ((MaskTimeline)d).Redraw()));

    public static readonly DependencyProperty ClipModelProperty = DependencyProperty.Register(
        nameof(ClipModel), typeof(ClipEdit), typeof(MaskTimeline),
        new PropertyMetadata(null, OnClipChanged));

    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        nameof(Position), typeof(TimeSpan), typeof(MaskTimeline),
        new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((MaskTimeline)d).UpdatePlayhead()));

    private readonly List<BlurRegion> _subscribed = [];
    /// <summary>Ruler labels measured once per distinct text; the ruler is rebuilt on every resize.</summary>
    private readonly Dictionary<string, (TextBlock Label, double Width)> _tickLabels = [];
    private INotifyCollectionChanged? _observed;
    /// <summary>Indexable view of <see cref="Regions"/> (the bound ObservableCollection is an IList; anything else is materialised).</summary>
    private IList<BlurRegion>? _regionList;
    private DragMode _dragMode;
    private BlurRegion? _dragRegion;
    private TimeSpan _dragOriginalStart;
    private TimeSpan _dragOriginalEnd;
    /// <summary>Source time under the cursor at mouse-down; deltas are re-derived from it with the current track width.</summary>
    private TimeSpan _dragAnchorTime;
    /// <summary><see cref="EditStarting"/> has been raised for the current drag, so <see cref="EditCompleted"/> is owed.</summary>
    private bool _dragStarted;
    /// <summary>Set around our own range writes so the resulting PropertyChanged pair does not redraw the lanes twice.</summary>
    private bool _selfMutating;
    private bool _rulerScrubbing;
    private TimeRange? _selectedSegment;
    private TimeSpan _trimOriginal;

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

    /// <summary>Whole-video trim/cut state drawn in the clip strip. Trim handles mutate it directly.</summary>
    public ClipEdit? ClipModel
    {
        get => (ClipEdit?)GetValue(ClipModelProperty);
        set => SetValue(ClipModelProperty, value);
    }

    /// <summary>The clip-strip segment the user clicked, or <c>null</c>. Cleared when a mask lane is clicked.</summary>
    public TimeRange? SelectedSegment
    {
        get => _selectedSegment;
        set
        {
            if (_selectedSegment == value) return;
            _selectedSegment = value;
            RedrawClipStrip();
            SegmentSelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The selected segment as it currently exists in <see cref="ClipModel"/> (revalidated after undo/redo), or <c>null</c>.</summary>
    public ClipSegment? SelectedClipSegment =>
        _selectedSegment is { } range && ClipModel is not null ? ClipModel.FindSegment(range) : null;

    /// <summary>Fired once per drag, immediately before the first change it makes to a region or the clip.</summary>
    public event EventHandler? EditStarting;
    /// <summary>Fired once when a drag that raised <see cref="EditStarting"/> ends (mouse-up, capture loss or cancel).</summary>
    public event EventHandler? EditCompleted;
    /// <summary>Fired when the user clicks the ruler or an empty area; argument is the requested time.</summary>
    public event EventHandler<TimeSpan>? SeekRequested;
    public event EventHandler? ScrubStarted;
    public event EventHandler? ScrubCompleted;
    /// <summary>Fired when <see cref="SelectedSegment"/> changes.</summary>
    public event EventHandler? SegmentSelectionChanged;

    // ---------------------------------------------------------------- subscriptions

    private static void OnRegionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var timeline = (MaskTimeline)d;
        if (timeline._observed is not null) timeline._observed.CollectionChanged -= timeline.RegionsCollectionChanged;
        timeline._observed = e.NewValue as INotifyCollectionChanged;
        if (timeline._observed is not null) timeline._observed.CollectionChanged += timeline.RegionsCollectionChanged;
        timeline.CancelLaneDrag();
        timeline.RefreshRegionList();
        timeline.ResyncSubscriptions();
        timeline.RedrawLanes();
    }

    private static void OnSelectedRegionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var timeline = (MaskTimeline)d;
        // Selection moved away from the lane being dragged (Escape/Tab/Undo mid-drag): the drag has no target any more.
        if (timeline._dragRegion is not null && !ReferenceEquals(e.NewValue, timeline._dragRegion)) timeline.CancelLaneDrag();
        timeline.RedrawLanes();
    }

    private static void OnClipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var timeline = (MaskTimeline)d;
        if (e.OldValue is ClipEdit old) old.Changed -= timeline.ClipChanged;
        if (e.NewValue is ClipEdit clip) clip.Changed += timeline.ClipChanged;
        timeline.FinishTrimDrag();
        timeline.SelectedSegment = null;      // through the setter so SegmentSelectionChanged fires
        timeline.RedrawClipStrip();
    }

    private void ClipChanged(object? sender, EventArgs e)
    {
        // A selected segment that no longer exists (undo, trim moved over it) must not linger as a stale target.
        if (_selectedSegment is { } range && ClipModel?.FindSegment(range) is null) SelectedSegment = null;   // redraws the strip
        else RedrawClipStrip();
    }

    private void RegionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Reset (Clear) carries no OldItems, so always resync against the live collection.
        RefreshRegionList();
        ResyncSubscriptions();
        // The lane being dragged was removed underneath the drag (Delete/Undo mid-drag): abort rather than keep mutating it.
        if (_dragRegion is not null && !_subscribed.Contains(_dragRegion)) CancelLaneDrag();
        RedrawLanes();
    }

    private void RefreshRegionList() => _regionList = Regions as IList<BlurRegion> ?? Regions?.ToList();

    private void ResyncSubscriptions()
    {
        foreach (var region in _subscribed) region.PropertyChanged -= RegionChanged;
        _subscribed.Clear();
        if (_regionList is null) return;
        foreach (var region in _regionList)
        {
            region.PropertyChanged += RegionChanged;
            _subscribed.Add(region);
        }
    }

    private void RegionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_selfMutating) return;
        // Only Name / Enabled / TimingMode / Start / End are drawn here.
        if (e.PropertyName is nameof(BlurRegion.Bounds) or nameof(BlurRegion.Strength) or nameof(BlurRegion.CustomStrength)
            or nameof(BlurRegion.Style) or nameof(BlurRegion.SolidColor)) return;
        RedrawLanes();
    }

    // ---------------------------------------------------------------- geometry helpers

    /// <summary>
    /// Width of the time track. Once the lane scroller shows a vertical scrollbar (more than six masks) its
    /// viewport is narrower than the control, so the ruler, the lanes and the playhead all have to shrink with
    /// it — otherwise the right edge of every lane is clipped and the end handle of a mask that runs to the end
    /// of the video cannot be grabbed.
    /// </summary>
    private double TrackWidth
    {
        get
        {
            var viewport = LaneScroller?.ViewportWidth ?? 0;
            return Math.Max(1, (viewport > 0 ? viewport : Root.ActualWidth) - LabelColumn.Width.Value);
        }
    }

    private double TotalSeconds => Math.Max(0.001, Duration.TotalSeconds);

    private double TimeToX(TimeSpan time) => Math.Clamp(time.TotalSeconds / TotalSeconds, 0, 1) * TrackWidth;
    private TimeSpan XToTime(double x) => TimeSpan.FromSeconds(Math.Clamp(x / TrackWidth, 0, 1) * TotalSeconds);

    private int RegionCount => _regionList?.Count ?? 0;
    private BlurRegion RegionAt(int index) => _regionList![index];

    private (double Start, double End) BarExtent(BlurRegion region) =>
        region.TimingMode == MaskTimingMode.EntireVideo
            ? (0, TrackWidth)
            : (TimeToX(region.Start), TimeToX(region.End));

    // ---------------------------------------------------------------- rendering

    private bool IsReady => Ruler is not null && ClipStrip is not null && Lanes is not null;

    /// <summary>Everything: size or duration changed.</summary>
    private void Redraw()
    {
        if (!IsReady) return;
        DrawRuler();
        DrawClipStrip();
        DrawLanes();
        UpdatePlayhead();
    }

    /// <summary>Clip strip only: trim/cut state or the selected segment changed.</summary>
    private void RedrawClipStrip()
    {
        if (!IsReady) return;
        DrawClipStrip();
        UpdatePlayhead();
    }

    /// <summary>Lanes only: a region, the region list or the mask selection changed.</summary>
    private void RedrawLanes()
    {
        if (!IsReady) return;
        DrawLanes();
        UpdatePlayhead();
    }

    // ---------------------------------------------------------------- clip strip rendering

    private void DrawClipStrip()
    {
        ClipStrip.Children.Clear();
        var width = TrackWidth;
        ClipStrip.Width = width;
        var height = ClipStrip.Height;
        var clip = ClipModel;

        // Track background (whole source).
        var track = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
        track.SetResourceReference(Border.BackgroundProperty, "SurfaceRaisedBrush");
        track.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        ClipStrip.Children.Add(track);
        if (clip is null || Duration <= TimeSpan.Zero || width < 20) return;

        var startX = TimeToX(clip.TrimStart);
        var endX = TimeToX(clip.TrimEnd);

        // Trimmed-away parts: hatched + dimmed.
        foreach (var (x0, x1) in new[] { (0d, startX), (endX, width) })
        {
            if (x1 - x0 < 0.5) continue;
            var trimmed = new Rectangle { Width = x1 - x0, Height = height, Opacity = 0.55 };
            trimmed.SetResourceReference(Shape.FillProperty, "TimelineHatchBrush");
            Canvas.SetLeft(trimmed, x0);
            ClipStrip.Children.Add(trimmed);
        }

        // Kept body.
        var body = new Border { Width = Math.Max(1, endX - startX), Height = height - 4, CornerRadius = new CornerRadius(3), Opacity = 0.85 };
        body.SetResourceReference(Border.BackgroundProperty, "ClipTrackBrush");
        Canvas.SetLeft(body, startX);
        Canvas.SetTop(body, 2);
        ClipStrip.Children.Add(body);

        // Segments: removed ones get a hatch + danger tint; the selected one a white outline.
        foreach (var segment in clip.Segments())
        {
            var x0 = TimeToX(segment.Range.Start);
            var x1 = TimeToX(segment.Range.End);
            var selected = _selectedSegment is { } sel && sel == segment.Range;
            if (segment.IsRemoved)
            {
                var removed = new Border { Width = Math.Max(1, x1 - x0), Height = height - 4, CornerRadius = new CornerRadius(2), Tag = segment };
                removed.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                Canvas.SetLeft(removed, x0);
                Canvas.SetTop(removed, 2);
                ClipStrip.Children.Add(removed);
                var hatch = new Rectangle { Width = Math.Max(1, x1 - x0), Height = height - 4, Opacity = 0.9 };
                hatch.SetResourceReference(Shape.FillProperty, "TimelineHatchBrush");
                Canvas.SetLeft(hatch, x0);
                Canvas.SetTop(hatch, 2);
                ClipStrip.Children.Add(hatch);
                var cross = new Rectangle { Width = Math.Max(1, x1 - x0), Height = 2, Opacity = 0.9 };
                cross.SetResourceReference(Shape.FillProperty, "DangerBrush");
                Canvas.SetLeft(cross, x0);
                Canvas.SetTop(cross, height / 2 - 1);
                ClipStrip.Children.Add(cross);
            }
            if (selected)
            {
                var outline = new Rectangle
                {
                    Width = Math.Max(2, x1 - x0), Height = height, Stroke = WhiteBrush, StrokeThickness = 2,
                    RadiusX = 3, RadiusY = 3, Fill = SelectedSegmentFill
                };
                Canvas.SetLeft(outline, x0);
                ClipStrip.Children.Add(outline);
            }
        }

        // Cut markers.
        foreach (var cut in clip.VisibleCuts)
        {
            var x = Math.Round(TimeToX(cut));
            var marker = new Rectangle { Width = 2, Height = height, Fill = WhiteBrush, Opacity = 0.95 };
            Canvas.SetLeft(marker, x - 1);
            ClipStrip.Children.Add(marker);
            var notch = new Polygon { Points = [new Point(0, 0), new Point(8, 0), new Point(4, 4)], Fill = WhiteBrush, Opacity = 0.95 };
            Canvas.SetLeft(notch, x - 4);
            ClipStrip.Children.Add(notch);
        }

        // Trim handles.
        foreach (var (x, left) in new[] { (startX, true), (endX - TrimHandleWidth, false) })
        {
            var handle = new Border
            {
                Width = TrimHandleWidth,
                Height = height,
                Background = WhiteBrush,
                CornerRadius = left ? new CornerRadius(4, 0, 0, 4) : new CornerRadius(0, 4, 4, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.SizeWE
            };
            handle.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            var grip = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            for (var i = 0; i < 2; i++)
            {
                var line = new Rectangle { Width = 1.5, Height = 9, Margin = new Thickness(0.75, 0, 0.75, 0) };
                line.SetResourceReference(Shape.FillProperty, "AccentBrush");
                grip.Children.Add(line);
            }
            handle.Child = grip;
            Canvas.SetLeft(handle, Math.Clamp(x, 0, Math.Max(0, width - TrimHandleWidth)));
            ClipStrip.Children.Add(handle);
        }
    }

    // ---------------------------------------------------------------- ruler rendering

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
        // Index-based so float accumulation cannot produce two ticks that round to the same label.
        var majorCount = (int)Math.Floor(total / step + 1e-6);
        for (var i = 0; i <= majorCount; i++)
        {
            var t = i * step;
            var x = Math.Round(t / total * width);
            var tick = new Rectangle { Width = 1, Height = 5 };
            tick.SetResourceReference(Shape.FillProperty, "MutedTextBrush");
            Canvas.SetLeft(tick, Math.Min(x, width - 1));
            Canvas.SetTop(tick, Ruler.Height - 6);
            Ruler.Children.Add(tick);

            var (label, labelWidth) = TickLabel(FormatTick(t, step));
            if (label.Parent is not null) continue;   // same text twice in one pass (cannot happen with index-based ticks, but never re-parent)
            var labelX = x + 3;
            if (labelX + labelWidth > width) labelX = x - labelWidth - 3;
            if (labelX < 0) continue;
            Canvas.SetLeft(label, labelX);
            Canvas.SetTop(label, 0);
            Ruler.Children.Add(label);
        }

        // Minor ticks between labels.
        var divisions = step >= 60 ? 4 : 5;
        var minor = step / divisions;
        var minorCount = (int)Math.Floor(total / minor + 1e-6);
        for (var i = 1; i <= minorCount; i++)
        {
            if (i % divisions == 0) continue;
            var t = i * minor;
            if (t >= total) break;
            var tick = new Rectangle { Width = 1, Height = 2, Opacity = 0.7 };
            tick.SetResourceReference(Shape.FillProperty, "MutedTextBrush");
            Canvas.SetLeft(tick, Math.Round(t / total * width));
            Canvas.SetTop(tick, Ruler.Height - 3);
            Ruler.Children.Add(tick);
        }
    }

    /// <summary>One measured TextBlock per distinct label text, reused across ruler rebuilds.</summary>
    private (TextBlock Label, double Width) TickLabel(string text)
    {
        if (_tickLabels.TryGetValue(text, out var cached)) return cached;
        var label = new TextBlock { Text = text, FontSize = 11 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var entry = (label, label.DesiredSize.Width);
        _tickLabels[text] = entry;
        return entry;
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

    /// <summary>
    /// Compact tick text: <c>m:ss</c> under an hour, <c>h:mm:ss</c> above, and tenths (<c>0:00.5</c>) when the
    /// tick step is finer than a second so short clips do not show the same label twice.
    /// </summary>
    private static string FormatTick(double seconds, double step)
    {
        var span = TimeSpan.FromSeconds(Math.Round(seconds, 3));
        var hours = (int)span.TotalHours;
        var body = hours >= 1
            ? $"{hours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"{span.Minutes}:{span.Seconds:00}";
        return step < 1 ? $"{body}.{span.Milliseconds / 100}" : body;
    }

    // ---------------------------------------------------------------- lane rendering

    private void DrawLanes()
    {
        Lanes.Children.Clear();
        var count = RegionCount;
        var width = TrackWidth;
        Lanes.Width = width;
        Lanes.Height = count * LaneHeight;

        for (var index = 0; index < count; index++)
        {
            var region = RegionAt(index);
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
                Opacity = region.Enabled ? 1 : 0.4,
                BorderThickness = new Thickness(selected ? 0 : 1),
                Tag = region
            };
            bar.SetResourceReference(Border.BackgroundProperty, selected ? "AccentBrush" : "AccentSoftBrush");
            bar.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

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
                    Background = WhiteBrush,
                    Opacity = 0.92,
                    CornerRadius = left ? new CornerRadius(3, 0, 0, 3) : new CornerRadius(0, 3, 3, 0),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.SizeWE
                };
                handle.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                var grip = new Rectangle { Width = 1.5, Height = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                grip.SetResourceReference(Shape.FillProperty, "AccentBrush");
                handle.Child = grip;
                Canvas.SetLeft(handle, Math.Clamp(x, 0, Math.Max(0, width - HandleWidth)));
                Canvas.SetTop(handle, top + BarInset);
                Lanes.Children.Add(handle);
            }
        }
    }

    private void TrackLabel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BlurRegion region }) SetCurrentValue(SelectedRegionProperty, region);
    }

    private void UpdatePlayhead()
    {
        if (PlayheadLayer is null || Playhead is null || Root is null) return;
        var visible = Duration > TimeSpan.Zero && Root.ActualWidth > 0;
        Playhead.Visibility = PlayheadCap.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        var x = Math.Round(TimeToX(Position));
        var height = Math.Max(0, Ruler.ActualHeight + ClipStrip.ActualHeight + ClipStrip.Margin.Top + ClipStrip.Margin.Bottom + LaneScroller.ActualHeight);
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
        ScrubStarted?.Invoke(this, EventArgs.Empty);
        SeekRequested?.Invoke(this, Snap(XToTime(e.GetPosition(Ruler).X)));
        e.Handled = true;
    }

    private void Ruler_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_rulerScrubbing || e.LeftButton != MouseButtonState.Pressed) return;
        SeekRequested?.Invoke(this, Snap(XToTime(e.GetPosition(Ruler).X)));
    }

    private void Ruler_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_rulerScrubbing) return;
        _rulerScrubbing = false;
        Ruler.ReleaseMouseCapture();
        ScrubCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void Ruler_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_rulerScrubbing) return;
        _rulerScrubbing = false;
        ScrubCompleted?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- clip strip interaction

    private DragMode TrimHitTest(double x)
    {
        if (ClipModel is null || Duration <= TimeSpan.Zero) return DragMode.None;
        var startX = TimeToX(ClipModel.TrimStart);
        var endX = TimeToX(ClipModel.TrimEnd);
        // When both handles sit on top of each other prefer the one on the side the pointer is on.
        var onStart = x >= startX - HandleHitSlop && x <= startX + TrimHandleWidth + HandleHitSlop;
        var onEnd = x >= endX - TrimHandleWidth - HandleHitSlop && x <= endX + HandleHitSlop;
        if (onStart && onEnd) return x < (startX + endX) / 2 ? DragMode.TrimStart : DragMode.TrimEnd;
        if (onStart) return DragMode.TrimStart;
        if (onEnd) return DragMode.TrimEnd;
        return DragMode.None;
    }

    private void ClipStrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ClipModel is null || Duration <= TimeSpan.Zero) return;
        var point = e.GetPosition(ClipStrip);
        var mode = TrimHitTest(point.X);
        if (mode != DragMode.None)
        {
            _dragMode = mode;
            _trimOriginal = mode == DragMode.TrimStart ? ClipModel.TrimStart : ClipModel.TrimEnd;
            _dragAnchorTime = XToTime(point.X);
            _dragStarted = false;             // EditStarting is deferred to the first move that asks for a new value
            ClipStrip.CaptureMouse();
            e.Handled = true;
            return;
        }

        // Click on a segment: select it (deselecting any mask) and park the playhead there.
        var time = XToTime(point.X);
        var segment = ClipModel.SegmentAt(time);
        if (segment is not null)
        {
            SelectedRegion = null;
            SelectedSegment = segment.Range;
        }
        SeekRequested?.Invoke(this, Snap(time));
        e.Handled = true;
    }

    private void ClipStrip_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(ClipStrip);
        if (_dragMode is not (DragMode.TrimStart or DragMode.TrimEnd))
        {
            ClipStrip.Cursor = TrimHitTest(point.X) != DragMode.None ? Cursors.SizeWE : Cursors.Hand;
            return;
        }
        if (ClipModel is null) return;
        var snap = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        var target = _trimOriginal + (XToTime(point.X) - _dragAnchorTime);
        target = snap ? SnapWhole(target) : Magnet(target);
        var isStart = _dragMode == DragMode.TrimStart;
        if (target == (isStart ? ClipModel.TrimStart : ClipModel.TrimEnd)) return;
        if (!_dragStarted)
        {
            // Raised before the first write so the host's snapshot still holds the untouched clip.
            _dragStarted = true;
            EditStarting?.Invoke(this, EventArgs.Empty);
        }
        if (isStart) ClipModel.SetTrimStart(target); else ClipModel.SetTrimEnd(target);
    }

    private void ClipStrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode is not (DragMode.TrimStart or DragMode.TrimEnd)) return;
        FinishTrimDrag();
        e.Handled = true;
    }

    /// <summary>Alt+Tab, a message box or a popup stealing capture ends the drag where it is instead of leaving it live.</summary>
    private void ClipStrip_LostMouseCapture(object sender, MouseEventArgs e) => FinishTrimDrag();

    private void FinishTrimDrag()
    {
        if (_dragMode is not (DragMode.TrimStart or DragMode.TrimEnd)) return;
        // Clear the state *before* releasing capture: ReleaseMouseCapture raises LostMouseCapture synchronously,
        // which re-enters this method and must see an idle control.
        var started = _dragStarted;
        _dragMode = DragMode.None;
        _dragStarted = false;
        if (ClipStrip.IsMouseCaptured) ClipStrip.ReleaseMouseCapture();
        ClipStrip.Cursor = Cursors.Hand;
        if (started) EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- lane interaction

    /// <summary>
    /// Which part of a custom-range bar is under <paramref name="x"/>. When the bar is so short that both handle
    /// zones overlap, the pointer's side of the midpoint decides (same rule as the clip strip's trim handles).
    /// </summary>
    private DragMode LaneHitTest(BlurRegion region, double x)
    {
        if (region.TimingMode != MaskTimingMode.CustomRange || Duration <= TimeSpan.Zero) return DragMode.None;
        var (startX, endX) = BarExtent(region);
        var onStart = x >= startX - HandleHitSlop && x <= startX + HandleWidth + HandleHitSlop;
        var onEnd = x >= endX - HandleWidth - HandleHitSlop && x <= endX + HandleHitSlop;
        if (onStart && onEnd) return x < (startX + endX) / 2 ? DragMode.ResizeStart : DragMode.ResizeEnd;
        if (onStart) return DragMode.ResizeStart;
        if (onEnd) return DragMode.ResizeEnd;
        return x > startX && x < endX ? DragMode.Move : DragMode.None;
    }

    private void Lanes_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(Lanes);
        var index = (int)Math.Floor(point.Y / LaneHeight);
        if (index < 0 || index >= RegionCount)
        {
            if (Duration > TimeSpan.Zero) SeekRequested?.Invoke(this, Snap(XToTime(point.X)));
            return;
        }

        var region = RegionAt(index);
        SelectedSegment = null;
        var (startX, endX) = BarExtent(region);
        var insideBar = point.X >= startX && point.X <= endX;

        if (!ReferenceEquals(region, SelectedRegion))
        {
            // First press on an unselected lane only selects it (plus a seek when it lands beside the bar);
            // move/resize drags start from the next press, once the handles are visible.
            SelectedRegion = region;
            if (!insideBar && Duration > TimeSpan.Zero) SeekRequested?.Invoke(this, Snap(XToTime(point.X)));
            e.Handled = true;
            return;
        }

        var mode = LaneHitTest(region, point.X);
        if (mode == DragMode.None)
        {
            // Click beside the bar on the selected lane: seek.
            if (!insideBar && Duration > TimeSpan.Zero) SeekRequested?.Invoke(this, Snap(XToTime(point.X)));
            e.Handled = true;
            return;
        }

        _dragMode = mode;
        _dragRegion = region;
        _dragOriginalStart = region.Start;
        _dragOriginalEnd = region.End;
        _dragAnchorTime = XToTime(point.X);
        _dragStarted = false;                 // EditStarting is deferred to the first move that changes the range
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
        var delta = XToTime(point.X) - _dragAnchorTime;   // re-derived from the current width, so a resize mid-drag cannot jump
        var duration = Duration;
        var minimum = BlurRegion.MinimumRangeLength;
        var length = _dragOriginalEnd - _dragOriginalStart;
        TimeSpan newStart = _dragOriginalStart, newEnd = _dragOriginalEnd;

        switch (_dragMode)
        {
            case DragMode.Move:
            {
                var start = _dragOriginalStart + delta;
                start = snap ? SnapWhole(start) : MagnetMove(start, length);
                var maxStart = TimeSpanExtensions.Max(duration - length, TimeSpan.Zero);
                newStart = start.Clamp(TimeSpan.Zero, maxStart);
                newEnd = newStart + length;
                break;
            }
            case DragMode.ResizeStart:
            {
                var start = _dragOriginalStart + delta;
                start = snap ? SnapWhole(start) : Magnet(start);
                var maxStart = TimeSpanExtensions.Max(_dragOriginalEnd - minimum, TimeSpan.Zero);
                newStart = start.Clamp(TimeSpan.Zero, maxStart);
                break;
            }
            case DragMode.ResizeEnd:
            {
                var end = _dragOriginalEnd + delta;
                end = snap ? SnapWhole(end) : Magnet(end);
                var minEnd = TimeSpanExtensions.Min(_dragOriginalStart + minimum, duration);
                newEnd = end.Clamp(minEnd, duration);
                break;
            }
        }

        if (newEnd < newStart) newEnd = newStart;
        if (newStart == _dragRegion.Start && newEnd == _dragRegion.End) return;
        if (!_dragStarted)
        {
            // Raised before the first write so the host's snapshot still holds the untouched range.
            _dragStarted = true;
            EditStarting?.Invoke(this, EventArgs.Empty);
        }
        // SetRange orders the two writes so Start <= End holds for every observer; the lanes redraw once, here,
        // instead of once per property.
        _selfMutating = true;
        try { _dragRegion.SetRange(newStart, newEnd); }
        finally { _selfMutating = false; }
        RedrawLanes();
    }

    private void Lanes_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragMode is DragMode.None or DragMode.TrimStart or DragMode.TrimEnd) return;
        FinishDrag();
        e.Handled = true;
    }

    /// <summary>Alt+Tab, a message box or a popup stealing capture ends the drag where it is instead of leaving it live.</summary>
    private void Lanes_LostMouseCapture(object sender, MouseEventArgs e) => FinishDrag();

    private void FinishDrag()
    {
        if (_dragMode is DragMode.None or DragMode.TrimStart or DragMode.TrimEnd) return;
        // Clear the state *before* releasing capture (see FinishTrimDrag).
        var started = _dragStarted;
        _dragMode = DragMode.None;
        _dragRegion = null;
        _dragStarted = false;
        if (Lanes.IsMouseCaptured) Lanes.ReleaseMouseCapture();
        Lanes.Cursor = Cursors.Arrow;
        if (started) EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Aborts a lane drag whose region was deselected or removed underneath it: the range snaps back, then the drag ends normally.</summary>
    private void CancelLaneDrag()
    {
        if (_dragMode is DragMode.None or DragMode.TrimStart or DragMode.TrimEnd || _dragRegion is null) return;
        var region = _dragRegion;
        var started = _dragStarted;
        _dragMode = DragMode.None;
        _dragRegion = null;
        _dragStarted = false;
        if (started)
        {
            _selfMutating = true;
            try { region.SetRange(_dragOriginalStart, _dragOriginalEnd); }
            finally { _selfMutating = false; }
        }
        if (Lanes.IsMouseCaptured) Lanes.ReleaseMouseCapture();
        Lanes.Cursor = Cursors.Arrow;
        if (started) EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    private Cursor HoverCursor(Point point)
    {
        var index = (int)Math.Floor(point.Y / LaneHeight);
        if (index < 0 || index >= RegionCount) return Cursors.Arrow;
        var region = RegionAt(index);
        if (!ReferenceEquals(region, SelectedRegion)) return Cursors.Hand;   // unselected lanes only select on click
        return LaneHitTest(region, point.X) switch
        {
            DragMode.ResizeStart or DragMode.ResizeEnd => Cursors.SizeWE,
            DragMode.Move => Cursors.SizeAll,
            _ => Cursors.Hand
        };
    }

    // ---------------------------------------------------------------- time helpers

    private TimeSpan Snap(TimeSpan time) =>
        (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? SnapWhole(time).Clamp(TimeSpan.Zero, Duration) : time;

    private static TimeSpan SnapWhole(TimeSpan time) => TimeSpan.FromSeconds(Math.Round(time.TotalSeconds));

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

    private static SolidColorBrush Frozen(Color color, double opacity)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}
