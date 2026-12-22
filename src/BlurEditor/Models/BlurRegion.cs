using System.ComponentModel;
using BlurEditor.Editing;

namespace BlurEditor.Models;

public enum BlurStrength { Low, Medium, High, Custom = 4 }
public enum MaskTimingMode { EntireVideo, CustomRange }
public enum CensorStyle { Blur, Pixelate, Solid }

public readonly record struct NormalizedRect(double X, double Y, double Width, double Height)
{
    /// <summary>Clamps to the unit square; NaN components (a collapsed viewport mid-drag) become 0 instead of poisoning the rect.</summary>
    public NormalizedRect Clamp()
    {
        var x = Unit(X);
        var y = Unit(Y);
        return new NormalizedRect(x, y, Math.Clamp(Unit(Width), 0, 1 - x), Math.Clamp(Unit(Height), 0, 1 - y));
    }

    private static double Unit(double value) => double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
}

public sealed class BlurRegion : INotifyPropertyChanged
{
    /// <summary>Shortest custom range the inspector, timeline and I/O keys will produce.</summary>
    public static readonly TimeSpan MinimumRangeLength = TimeSpan.FromSeconds(0.1);

    private NormalizedRect _bounds;
    private string _name = "Blur";
    private BlurStrength _strength = BlurStrength.High;
    private CensorStyle _style = CensorStyle.Blur;
    private MaskTimingMode _timingMode;
    private TimeSpan _start;
    private TimeSpan _end;
    private bool _enabled = true;
    private uint _solidColor;
    private uint? _drawStartColor;
    private int _customStrength = 50;

    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Opaque 0xRRGGBB colour used by Solid redaction. Drawn masks use their sampled start color.</summary>
    public uint SolidColor { get => _solidColor; set => SetField(ref _solidColor, value & 0xFFFFFF); }
    /// <summary>Original video color at mouse-down; null when no frame could be sampled. Retained after moving or recoloring.</summary>
    public uint? DrawStartColor { get => _drawStartColor; set => SetField(ref _drawStartColor, value is { } color ? color & 0xFFFFFF : null); }
    public string Name { get => _name; set => SetField(ref _name, value ?? string.Empty); }
    public NormalizedRect Bounds { get => _bounds; set => SetField(ref _bounds, value.Clamp()); }
    public BlurStrength Strength { get => _strength; set => SetField(ref _strength, value); }
    /// <summary>Strength percentage (1..100) used only when <see cref="Strength"/> is <see cref="BlurStrength.Custom"/>.</summary>
    public int CustomStrength { get => _customStrength; set => SetField(ref _customStrength, Math.Clamp(value, 1, 100)); }
    public CensorStyle Style { get => _style; set => SetField(ref _style, value); }
    public MaskTimingMode TimingMode { get => _timingMode; set => SetField(ref _timingMode, value); }
    public TimeSpan Start { get => _start; set => SetField(ref _start, value < TimeSpan.Zero ? TimeSpan.Zero : value); }
    public TimeSpan End { get => _end; set => SetField(ref _end, value < TimeSpan.Zero ? TimeSpan.Zero : value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }

    /// <summary>
    /// Sets both range ends so <c>Start &lt;= End</c> holds after every intermediate write (the two setters are independent,
    /// so writing them in the wrong order can transiently invert the range for observers).
    /// </summary>
    public void SetRange(TimeSpan start, TimeSpan end)
    {
        if (end < start) (start, end) = (end, start);
        if (start > End) { End = end; Start = start; }
        else { Start = start; End = end; }
    }

    /// <summary>Whether the mask's time range includes <paramref name="time"/>, enabled or not.</summary>
    public bool IsInRange(TimeSpan time) => TimingMode == MaskTimingMode.EntireVideo || time >= Start && time <= End;

    /// <summary>Starts the mask at <paramref name="time"/>. One that has already ended by then lasts until the end of the video instead.</summary>
    public void StartAt(TimeSpan time, TimeSpan duration)
    {
        var start = time.Clamp(TimeSpan.Zero, TimeSpanExtensions.Max(TimeSpan.Zero, duration - MinimumRangeLength));
        var end = TimingMode == MaskTimingMode.CustomRange && End > time ? TimeSpanExtensions.Max(End, start + MinimumRangeLength) : duration;
        SetRange(start, TimeSpanExtensions.Min(end, duration));
        TimingMode = MaskTimingMode.CustomRange;
    }

    /// <summary>Ends the mask at <paramref name="time"/>. One that only starts after that covers everything up to there instead.</summary>
    public void EndAt(TimeSpan time, TimeSpan duration)
    {
        var end = time.Clamp(TimeSpanExtensions.Min(MinimumRangeLength, duration), duration);
        var start = TimingMode == MaskTimingMode.CustomRange && Start < time ? TimeSpanExtensions.Min(Start, end - MinimumRangeLength) : TimeSpan.Zero;
        SetRange(TimeSpanExtensions.Max(TimeSpan.Zero, start), end);
        TimingMode = MaskTimingMode.CustomRange;
    }

    public BlurRegion Clone() => new()
    {
        Id = Id, Name = Name, Bounds = Bounds, Strength = Strength, CustomStrength = CustomStrength, Style = Style,
        TimingMode = TimingMode, Start = Start, End = End, Enabled = Enabled, SolidColor = SolidColor, DrawStartColor = DrawStartColor
    };

    public BlurRegion CloneWithNewId() => new()
    {
        Name = Name + " copy", Bounds = Bounds, Strength = Strength, CustomStrength = CustomStrength, Style = Style,
        TimingMode = TimingMode, Start = Start, End = End, Enabled = Enabled, SolidColor = SolidColor, DrawStartColor = DrawStartColor
    };

    /// <summary>Clamps the range to the video; an unset (zero) end on an entire-video mask means "to the end".</summary>
    public void NormalizeTiming(TimeSpan duration)
    {
        Start = Start > duration ? duration : Start;
        var end = TimingMode == MaskTimingMode.EntireVideo && End == TimeSpan.Zero ? duration : End;
        End = end > duration ? duration : end;
        if (End < Start) End = Start;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void SetField<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
