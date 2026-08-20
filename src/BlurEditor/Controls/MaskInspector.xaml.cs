using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private static readonly TimeSpan MinimumLength = TimeSpan.FromSeconds(0.1);

    public static readonly DependencyProperty RegionProperty = DependencyProperty.Register(
        nameof(Region), typeof(BlurRegion), typeof(MaskInspector), new PropertyMetadata(null, OnRegionChanged));

    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(
        nameof(Duration), typeof(TimeSpan), typeof(MaskInspector), new PropertyMetadata(TimeSpan.Zero, (d, _) => ((MaskInspector)d).Sync()));

    public static readonly DependencyProperty VideoProperty = DependencyProperty.Register(
        nameof(Video), typeof(VideoMetadata), typeof(MaskInspector), new PropertyMetadata(null, (d, _) => ((MaskInspector)d).Sync()));

    private bool _syncing;

    public MaskInspector()
    {
        InitializeComponent();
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
        if (e.OldValue is BlurRegion old) old.PropertyChanged -= inspector.RegionPropertyChanged;
        if (e.NewValue is BlurRegion region) region.PropertyChanged += inspector.RegionPropertyChanged;
        inspector.Sync();
    }

    private void RegionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncing) return;
        // Don't clobber a name the user is typing.
        if (e.PropertyName == nameof(BlurRegion.Name) && NameBox.IsKeyboardFocused) return;
        Sync();
    }

    private void Sync()
    {
        if (EmptyState is null) return;
        _syncing = true;
        try
        {
            var region = Region;
            EmptyState.Visibility = region is null ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = region is null ? Visibility.Collapsed : Visibility.Visible;
            if (region is null) return;

            if (!NameBox.IsKeyboardFocused) NameBox.Text = region.Name;
            EnabledCheck.IsChecked = region.Enabled;
            StyleBlur.IsChecked = region.Style == CensorStyle.Blur;
            StylePixelate.IsChecked = region.Style == CensorStyle.Pixelate;
            StyleSolid.IsChecked = region.Style == CensorStyle.Solid;
            StrengthLabel.Text = region.Style switch
            {
                CensorStyle.Pixelate => "Block size",
                CensorStyle.Solid => "Strength (not used by Solid)",
                _ => "Blur strength"
            };
            StrengthCombo.IsEnabled = region.Style != CensorStyle.Solid;
            SelectTag(StrengthCombo, region.Strength.ToString());
            SelectTag(TimingCombo, region.TimingMode.ToString());
            CustomTimingPanel.Visibility = region.TimingMode == MaskTimingMode.CustomRange ? Visibility.Visible : Visibility.Collapsed;
            if (!StartText.IsKeyboardFocused) StartText.Text = Timecode.Format(region.Start);
            if (!EndText.IsKeyboardFocused) EndText.Text = Timecode.Format(region.End);
            PixelReadout.Text = FormatPixels(region, Video);
        }
        finally { _syncing = false; }
    }

    private static string FormatPixels(BlurRegion region, VideoMetadata? video)
    {
        if (video is null || video.DisplayPixelWidth <= 0 || video.DisplayPixelHeight <= 0) return "—";
        var b = region.Bounds;
        var x = (int)Math.Round(b.X * video.DisplayPixelWidth);
        var y = (int)Math.Round(b.Y * video.DisplayPixelHeight);
        var w = (int)Math.Round(b.Width * video.DisplayPixelWidth);
        var h = (int)Math.Round(b.Height * video.DisplayPixelHeight);
        return $"{x}, {y} · {w} × {h} px";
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

    private void TimingCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!Enum.TryParse<MaskTimingMode>(SelectedTag(TimingCombo), out var mode)) return;
        var duration = Duration;
        Commit(r =>
        {
            r.TimingMode = mode;
            if (mode != MaskTimingMode.CustomRange) return;
            // Give a fresh custom range a real extent so the End==0 sentinel can't mean "whole video".
            if (r.End == TimeSpan.Zero || r.End > duration) r.End = duration;
            if (r.Start > r.End) r.Start = r.End;
            if (r.End - r.Start < MinimumLength)
            {
                r.Start = r.End - MinimumLength < TimeSpan.Zero ? TimeSpan.Zero : r.End - MinimumLength;
                if (r.End - r.Start < MinimumLength && duration >= MinimumLength) r.End = r.Start + MinimumLength;
            }
        });
    }

    // ---------------------------------------------------------------- start / end

    private void TimeText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitTimeFields();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Sync();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void TimeText_LostFocus(object sender, RoutedEventArgs e) { if (!_syncing) CommitTimeFields(); }

    private void CommitTimeFields()
    {
        if (Region is not { } region) return;
        if (!Timecode.TryParse(StartText.Text, out var start) || !Timecode.TryParse(EndText.Text, out var end))
        {
            StatusMessage?.Invoke(this, "Use a time such as 00:00:03.200");
            Sync();
            return;
        }
        var duration = Duration;
        if (duration > TimeSpan.Zero)
        {
            if (start > duration) start = duration;
            if (end > duration) end = duration;
        }
        if (end - start < MinimumLength)
        {
            StatusMessage?.Invoke(this, "A mask range must be at least 0.1 s long (end after start)");
            Sync();
            return;
        }
        if (start == region.Start && end == region.End && region.TimingMode == MaskTimingMode.CustomRange) { Sync(); return; }
        Commit(r =>
        {
            // Order writes so Start <= End holds at every step.
            if (start > r.End) { r.End = end; r.Start = start; } else { r.Start = start; r.End = end; }
            r.TimingMode = MaskTimingMode.CustomRange;
        });
    }

    private void SetStart_Click(object sender, RoutedEventArgs e) => SetToPlayheadRequested?.Invoke(this, true);
    private void SetEnd_Click(object sender, RoutedEventArgs e) => SetToPlayheadRequested?.Invoke(this, false);
}
