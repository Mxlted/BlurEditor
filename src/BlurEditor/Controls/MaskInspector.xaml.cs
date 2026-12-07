using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;

namespace BlurEditor.Controls;

/// <summary>
/// Right-hand inspector for the selected <see cref="BlurRegion"/>: name, enabled, censor style, strength,
/// timing and a pixel readout. Every committed change is bracketed by <see cref="EditStarting"/> /
/// <see cref="EditCompleted"/> so the host records one undo entry per change. The inspector listens to the
/// region's <see cref="INotifyPropertyChanged"/> so edits made elsewhere (undo, timeline drags) are reflected.
/// </summary>
public sealed partial class MaskInspector : UserControl
{
    public static readonly DependencyProperty RegionProperty = DependencyProperty.Register(
        nameof(Region), typeof(BlurRegion), typeof(MaskInspector), new PropertyMetadata(null, OnRegionChanged));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(TimeSpan), typeof(MaskInspector), new PropertyMetadata(TimeSpan.Zero, (d, _) => ((MaskInspector)d).Sync()));

    public static readonly DependencyProperty VideoProperty = DependencyProperty.Register(
        nameof(Video), typeof(VideoMetadata), typeof(MaskInspector), new PropertyMetadata(null, (d, _) => ((MaskInspector)d).Sync()));

    /// <summary>Whether the session has any masks; switches the empty state between "draw one" and "select one".</summary>
    public static readonly DependencyProperty HasMasksProperty = DependencyProperty.Register(
        nameof(HasMasks), typeof(bool), typeof(MaskInspector), new PropertyMetadata(false, (d, _) => ((MaskInspector)d).Sync()));

    public bool HasMasks { get => (bool)GetValue(HasMasksProperty); set => SetValue(HasMasksProperty, value); }

    private bool _syncing;
    private bool _sliderDragging;

    public MaskInspector()
    {
        InitializeComponent();
        // One undo entry per slider drag: EditStarting at thumb grab, EditCompleted at release.
        StrengthSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(StrengthSlider_DragStarted));
        StrengthSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(StrengthSlider_DragCompleted));
        Sync();
    }

    public BlurRegion? Region
    {
        get => (BlurRegion?)GetValue(RegionProperty);
        set => SetValue(RegionProperty, value);
    }

    public TimeSpan Duration
    {
        get => (TimeSpan)GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    public VideoMetadata? Video
    {
        get => (VideoMetadata?)GetValue(VideoProperty);
        set => SetValue(VideoProperty, value);
    }

    /// <summary>Fired immediately before a user-initiated change mutates the region.</summary>
    public event EventHandler? EditStarting;
    /// <summary>Fired immediately after a user-initiated change mutated the region.</summary>
    public event EventHandler? EditCompleted;
    /// <summary>Fired by the "set to playhead" buttons; <c>true</c> = start, <c>false</c> = end.</summary>
    public event EventHandler<bool>? SetToPlayheadRequested;
    /// <summary>Short human-readable feedback (validation errors) for the host's status line.</summary>
    public event EventHandler<string>? StatusMessage;

    /// <summary>Moves keyboard focus into the name box and selects its text (F2 / double-click).</summary>
    public void FocusName()
    {
        if (Region is null) return;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    // ---------------------------------------------------------------- region subscription

    private static void OnRegionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var inspector = (MaskInspector)d;
        if (e.OldValue is BlurRegion old)
        {
            old.PropertyChanged -= inspector.RegionPropertyChanged;
            // A name still being typed belongs to the region that is going away, not to the one arriving.
            if (inspector.NameBox?.IsKeyboardFocused == true) inspector.CommitNameTo(old);
        }
        if (e.NewValue is BlurRegion region) region.PropertyChanged += inspector.RegionPropertyChanged;
        // Force every text box onto the new region even while one of them has focus: the old text is not a pending edit any more.
        inspector.Sync(force: true);
    }

    private void RegionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing) return;
        switch (e.PropertyName)
        {
            case nameof(BlurRegion.Bounds):
                // Stage drags fire this on every mouse move; only the pixel readout depends on it.
                if (Region is { } region) { PixelReadout.Text = FormatPixels(region, Video); UpdateEffectReadout(region); }
                return;
            case nameof(BlurRegion.Name) when NameBox.IsKeyboardFocused:
                return;   // don't clobber a name the user is typing
            default:
                Sync();
                return;
        }
    }

    /// <summary>Pushes the region into every control. Text boxes that have keyboard focus keep the user's text unless <paramref name="force"/>.</summary>
    private void Sync(bool force = false)
    {
        if (EmptyState is null) return;
        _syncing = true;
        try
        {
            var region = Region;
            EmptyState.Visibility = region is null ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = region is null ? Visibility.Collapsed : Visibility.Visible;
            if (region is null)
            {
                EmptyTitle.Text = HasMasks ? "Select a mask" : "Draw on the video";
                EmptyBody.Text = HasMasks
                    ? "Click a mask on the video or in the list to edit it. Drag on empty video to add another, or Shift-drag to add one over an existing mask."
                    : "Drag directly over anything private. New masks cover the entire video by default. Double-click a mask to rename it.";
                return;
            }

            if (force || !NameBox.IsKeyboardFocused) NameBox.Text = region.Name;
            EnabledCheck.IsChecked = region.Enabled;
            StyleBlur.IsChecked = region.Style == CensorStyle.Blur;
            StylePixelate.IsChecked = region.Style == CensorStyle.Pixelate;
            StyleSolid.IsChecked = region.Style == CensorStyle.Solid;
            StrengthLabel.Text = region.Style switch
            {
                CensorStyle.Pixelate => "Block size",
                _ => "Blur strength"
            };
            StrengthLabel.Visibility = StrengthCombo.Visibility = region.Style == CensorStyle.Solid ? Visibility.Collapsed : Visibility.Visible;
            SolidColorPanel.Visibility = region.Style == CensorStyle.Solid ? Visibility.Visible : Visibility.Collapsed;
            DrawnColorButton.IsEnabled = region.DrawStartColor.HasValue;
            DrawnColorButton.Content = region.DrawStartColor is { } sampled ? $"Use drawn color · {MaskColor.Format(sampled)}" : "Use drawn color";
            DrawnColorButton.ToolTip = region.DrawStartColor.HasValue
                ? "Use the video color captured where you started drawing this mask."
                : "No starting color was captured for this mask. Draw a new mask on a loaded video to pick a color.";
            if (force || !ColorText.IsKeyboardFocused) ColorText.Text = MaskColor.Format(region.SolidColor);
            var fill = new SolidColorBrush(Color.FromRgb((byte)(region.SolidColor >> 16), (byte)(region.SolidColor >> 8), (byte)region.SolidColor));
            fill.Freeze();
            ColorSwatch.Background = fill;
            UpdateEffectReadout(region);
            SelectTag(StrengthCombo, region.Strength.ToString());
            CustomStrengthPanel.Visibility = region.Strength == BlurStrength.Custom && region.Style != CensorStyle.Solid
                ? Visibility.Visible : Visibility.Collapsed;
            StrengthSlider.Value = region.CustomStrength;
            if (force || !StrengthPercentText.IsKeyboardFocused) StrengthPercentText.Text = region.CustomStrength.ToString();
            SelectTag(TimingCombo, region.TimingMode.ToString());
            CustomTimingPanel.Visibility = region.TimingMode == MaskTimingMode.CustomRange ? Visibility.Visible : Visibility.Collapsed;
            if (force || !StartText.IsKeyboardFocused) StartText.Text = Timecode.Format(region.Start);
            if (force || !EndText.IsKeyboardFocused) EndText.Text = Timecode.Format(region.End);
            PixelReadout.Text = FormatPixels(region, Video);
        }
        finally { _syncing = false; }
    }

    private static string FormatPixels(BlurRegion region, VideoMetadata? video)
    {
        if (video is null || video.DisplayPixelWidth <= 0 || video.DisplayPixelHeight <= 0) return "—";
        var pixels = VideoCoordinateMapper.NormalizedToPixels(region.Bounds, video.DisplayPixelWidth, video.DisplayPixelHeight);
        return $"{pixels.X}, {pixels.Y} · {pixels.Width} × {pixels.Height} px";
    }

    private void UpdateEffectReadout(BlurRegion region)
    {
        if (region.Style == CensorStyle.Solid) { EffectReadout.Text = "Fully opaque coverage · no image detail shows through."; return; }
        var factor = CensorStrength.Factor(region);
        if (region.Style == CensorStyle.Pixelate && Video is { } video)
        {
            var pixels = VideoCoordinateMapper.NormalizedToPixels(region.Bounds, video.DisplayPixelWidth, video.DisplayPixelHeight);
            var grid = CensorStrength.PixelGrid(pixels.Width, pixels.Height, region.Strength, region.CustomStrength);
            EffectReadout.Text = $"{grid.Width} × {grid.Height} blocks · larger blocks hide more detail.";
        }
        else EffectReadout.Text = $"Blur radius ≈ {factor * 3} source pixels · higher strength hides more detail.";
    }

    private void ColorPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string text } && MaskColor.TryParse(text, out var color))
        {
            Commit(r => r.SolidColor = color);
            Sync(force: true);
        }
    }

    private void ColorText_LostFocus(object sender, RoutedEventArgs e) { if (!_syncing) CommitColor(); }

    private void DrawnColor_Click(object sender, RoutedEventArgs e)
    {
        if (Region?.DrawStartColor is not { } color) return;
        Commit(r => r.SolidColor = color);
        Sync(force: true);
    }

    private void ColorText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Enter) CommitColor();
        else if (Region is { } region) ColorText.Text = MaskColor.Format(region.SolidColor);
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void CommitColor()
    {
        if (Region is not { } region) return;
        if (MaskColor.TryParse(ColorText.Text, out var color)) Commit(r => r.SolidColor = color);
        else StatusMessage?.Invoke(this, "Use a hex color such as #000000 or #336699");
        ColorText.Text = MaskColor.Format(region.SolidColor);
    }

    // ---------------------------------------------------------------- commit helpers

    private void Commit(Action<BlurRegion> change)
    {
        if (_syncing || Region is not { } region) return;
        EditStarting?.Invoke(this, EventArgs.Empty);
        _syncing = true;
        try { change(region); }
        finally { _syncing = false; }
        EditCompleted?.Invoke(this, EventArgs.Empty);
        Sync();
    }

    private static string? SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private static void SelectTag(ComboBox box, string value) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item =>
            string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- name

    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitName();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (Region is not null) NameBox.Text = Region.Name;
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => CommitName();

    private void CommitName()
    {
        if (Region is not { } region) return;
        var text = NameBox.Text.Trim();
        if (text.Length == 0) { NameBox.Text = region.Name; return; }
        if (string.Equals(text, region.Name, StringComparison.Ordinal)) { NameBox.Text = region.Name; return; }
        Commit(r => r.Name = text);
    }

    /// <summary>
    /// Commits the text in the name box to <paramref name="region"/> even though it is no longer <see cref="Region"/>
    /// (the selection moved while the user was typing). Same undo bracketing as <see cref="Commit"/>, no re-sync.
    /// </summary>
    private void CommitNameTo(BlurRegion region)
    {
        if (_syncing) return;
        var text = NameBox.Text.Trim();
        if (text.Length == 0 || string.Equals(text, region.Name, StringComparison.Ordinal)) return;
        EditStarting?.Invoke(this, EventArgs.Empty);
        region.Name = text;
        EditCompleted?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- enabled / style / strength / timing

    private void EnabledCheck_Changed(object sender, RoutedEventArgs e)
    {
        var enabled = EnabledCheck.IsChecked == true;
        Commit(r => r.Enabled = enabled);
    }

    private void Style_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true, Tag: string tag } || !Enum.TryParse<CensorStyle>(tag, out var style)) return;
        Commit(r => r.Style = style);
    }

    private void StrengthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Enum.TryParse<BlurStrength>(SelectedTag(StrengthCombo), out var strength))
            Commit(r => r.Strength = strength);
    }

    private void StrengthSlider_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (Region is null) return;
        _sliderDragging = true;
        EditStarting?.Invoke(this, EventArgs.Empty);
    }

    private void StrengthSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!_sliderDragging) return;
        _sliderDragging = false;
        EditCompleted?.Invoke(this, EventArgs.Empty);
        Sync();
    }

    private void StrengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || Region is not { } region) return;
        var value = (int)Math.Round(e.NewValue);
        if (value == region.CustomStrength) return;
        if (_sliderDragging)
        {
            // Live update while dragging; the undo entry is recorded once at DragCompleted.
            region.CustomStrength = value;
            if (!StrengthPercentText.IsKeyboardFocused) StrengthPercentText.Text = value.ToString();
        }
        else Commit(r => r.CustomStrength = value);   // track click / arrow keys
    }

    private void StrengthPercentText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitStrengthPercent();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (Region is { } region) StrengthPercentText.Text = region.CustomStrength.ToString();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void StrengthPercentText_LostFocus(object sender, RoutedEventArgs e) { if (!_syncing) CommitStrengthPercent(); }

    private void CommitStrengthPercent()
    {
        if (Region is not { } region) return;
        var text = StrengthPercentText.Text.Trim().TrimEnd('%').Trim();
        if (!int.TryParse(text, out var percent))
        {
            StatusMessage?.Invoke(this, "Strength must be a number from 1 to 100");
            StrengthPercentText.Text = region.CustomStrength.ToString();
            return;
        }
        percent = Math.Clamp(percent, 1, 100);
        StrengthPercentText.Text = percent.ToString();
        if (percent == region.CustomStrength) return;
        Commit(r => r.CustomStrength = percent);
    }

    private void TimingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!Enum.TryParse<MaskTimingMode>(SelectedTag(TimingCombo), out var mode)) return;
        var duration = Duration;
        var minimum = BlurRegion.MinimumRangeLength;
        Commit(r =>
        {
            r.TimingMode = mode;
            if (mode != MaskTimingMode.CustomRange) return;
            // Give a fresh custom range a real extent so the End==0 sentinel can't mean "whole video".
            var end = r.End == TimeSpan.Zero || r.End > duration ? duration : r.End;
            var start = TimeSpanExtensions.Min(r.Start, end);
            if (end - start < minimum)
            {
                start = TimeSpanExtensions.Max(end - minimum, TimeSpan.Zero);
                if (end - start < minimum && duration >= minimum) end = start + minimum;
            }
            r.SetRange(start, end);
        });
    }

    // ---------------------------------------------------------------- start / end

    private void TimeText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTimeField((TextBox)sender);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (Region is { } region) ((TextBox)sender).Text = Timecode.Format(ReferenceEquals(sender, StartText) ? region.Start : region.End);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void TimeText_LostFocus(object sender, RoutedEventArgs e) { if (!_syncing) CommitTimeField((TextBox)sender); }

    /// <summary>
    /// Commits one bound. The other bound is pushed, never the input rejected, when the pair would be shorter than
    /// <see cref="BlurRegion.MinimumRangeLength"/>; only unparsable text is refused. Clamped to the video length.
    /// </summary>
    private void CommitTimeField(TextBox field)
    {
        if (Region is not { } region) return;
        var isStart = ReferenceEquals(field, StartText);
        if (!Timecode.TryParse(field.Text, out var value))
        {
            StatusMessage?.Invoke(this, "Use a time such as 00:00:03.200");
            Sync();
            return;
        }
        var duration = Duration;
        var minimum = BlurRegion.MinimumRangeLength;
        var limit = duration > TimeSpan.Zero ? duration : TimeSpanExtensions.Max(value, TimeSpanExtensions.Max(region.End, minimum));
        value = value.Clamp(TimeSpan.Zero, limit);

        TimeSpan start, end;
        if (isStart)
        {
            start = TimeSpanExtensions.Min(value, TimeSpanExtensions.Max(limit - minimum, TimeSpan.Zero));
            end = TimeSpanExtensions.Min(TimeSpanExtensions.Max(region.End, start + minimum), limit);
        }
        else
        {
            end = TimeSpanExtensions.Max(value, TimeSpanExtensions.Min(minimum, limit));
            start = TimeSpanExtensions.Max(TimeSpanExtensions.Min(region.Start, end - minimum), TimeSpan.Zero);
        }
        if (start == region.Start && end == region.End && region.TimingMode == MaskTimingMode.CustomRange) { Sync(); return; }
        Commit(r =>
        {
            r.SetRange(start, end);
            r.TimingMode = MaskTimingMode.CustomRange;
        });
    }

    private void SetStart_Click(object sender, RoutedEventArgs e) => SetToPlayheadRequested?.Invoke(this, true);
    private void SetEnd_Click(object sender, RoutedEventArgs e) => SetToPlayheadRequested?.Invoke(this, false);
}
