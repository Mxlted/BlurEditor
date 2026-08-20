using System.ComponentModel;

namespace BlurEditor.Models;

public enum BlurStrength { Low, Medium, High }
public enum MaskTimingMode { EntireVideo, CustomRange }
public enum CensorStyle { Blur, Pixelate, Solid }

public readonly record struct NormalizedRect(double X, double Y, double Width, double Height)
{
    public NormalizedRect Clamp()
    {
        var x = Math.Clamp(X, 0, 1);
        var y = Math.Clamp(Y, 0, 1);
        return new NormalizedRect(x, y, Math.Clamp(Width, 0, 1 - x), Math.Clamp(Height, 0, 1 - y));
    }
}

public sealed class BlurRegion : INotifyPropertyChanged
{
    private NormalizedRect _bounds;
    private string _name = "Blur";
    private BlurStrength _strength = BlurStrength.High;
    private CensorStyle _style = CensorStyle.Blur;
    private MaskTimingMode _timingMode;
    private TimeSpan _start;
    private TimeSpan _end;
    private bool _enabled = true;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get => _name; set => SetField(ref _name, value ?? string.Empty); }
    public NormalizedRect Bounds { get => _bounds; set => SetField(ref _bounds, value.Clamp()); }
    public BlurStrength Strength { get => _strength; set => SetField(ref _strength, value); }
    public CensorStyle Style { get => _style; set => SetField(ref _style, value); }
    public MaskTimingMode TimingMode { get => _timingMode; set => SetField(ref _timingMode, value); }
    public TimeSpan Start { get => _start; set => SetField(ref _start, value < TimeSpan.Zero ? TimeSpan.Zero : value); }
    public TimeSpan End { get => _end; set => SetField(ref _end, value < TimeSpan.Zero ? TimeSpan.Zero : value); }
    public bool Enabled { get => _enabled; set => SetField(ref _enabled, value); }

    public BlurRegion Clone() => new()
    {
        Id = Id, Name = Name, Bounds = Bounds, Strength = Strength, Style = Style, TimingMode = TimingMode,
        Start = Start, End = End, Enabled = Enabled
    };

    public BlurRegion CloneWithNewId() => new()
    {
        Name = Name + " copy", Bounds = Bounds, Strength = Strength, Style = Style, TimingMode = TimingMode,
        Start = Start, End = End, Enabled = Enabled
    };

    public void NormalizeTiming(TimeSpan duration)
    {
        Start = Start > duration ? duration : Start;
        End = End == TimeSpan.Zero || End > duration ? duration : End;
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
