namespace BlurEditor.Models;

public sealed record VideoMetadata
{
    public required string Path { get; init; }
    public string VideoCodec { get; init; } = "unknown";
    public string? AudioCodec { get; init; }
    public string PixelFormat { get; init; } = "unknown";
    public int CodedWidth { get; init; }
    public int CodedHeight { get; init; }
    public int RotationDegrees { get; init; }
    public double SampleAspectRatio { get; init; } = 1;
    public double FrameRate { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsVariableFrameRate { get; init; }
    public bool HasAudio => !string.IsNullOrWhiteSpace(AudioCodec);
    public bool IsQuarterTurn => Math.Abs(RotationDegrees % 180) == 90;
    public int DisplayPixelWidth => IsQuarterTurn ? CodedHeight : CodedWidth;
    public int DisplayPixelHeight => IsQuarterTurn ? CodedWidth : CodedHeight;
    public double DisplaySampleAspectRatio => IsQuarterTurn && SampleAspectRatio > 0 ? 1 / SampleAspectRatio : SampleAspectRatio;
    public double DisplayAspectRatio => DisplayPixelHeight <= 0 ? 16d / 9d : DisplayPixelWidth * Math.Max(DisplaySampleAspectRatio, 0.0001) / DisplayPixelHeight;
    public string ResolutionLabel => $"{DisplayPixelWidth} × {DisplayPixelHeight}";
    public string FrameRateLabel => IsVariableFrameRate ? $"{FrameRate:0.###} fps VFR" : $"{FrameRate:0.###} fps";
}
