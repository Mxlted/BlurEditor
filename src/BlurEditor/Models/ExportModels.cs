using BlurEditor.Editing;

namespace BlurEditor.Models;

public enum ExportQuality { Smaller, Balanced, High, VeryHigh }
public enum AppTheme { System, Dark, Light }
public enum OutputCollisionPolicy { Fail, Replace, Number }

/// <param name="KeptRanges">Source ranges to keep (trim/cut result); <c>null</c> exports the whole video.</param>
public sealed record ExportRequest(string InputPath, string OutputPath, VideoMetadata Metadata,
    IReadOnlyList<BlurRegion> Regions, ExportQuality Quality, bool RemoveAudio = false,
    IReadOnlyList<TimeRange>? KeptRanges = null, bool OmitSourceMetadata = true,
    OutputCollisionPolicy CollisionPolicy = OutputCollisionPolicy.Fail)
{
    /// <summary>True when the trim/cut chain changes the output compared with the source.</summary>
    public bool IsCut => !TimeRange.CoversWhole(KeptRanges, Metadata.Duration);
    /// <summary>Length of the exported video, used for progress.</summary>
    public TimeSpan OutputDuration => KeptRanges is null ? Metadata.Duration : TimeSpan.FromTicks(KeptRanges.Sum(range => range.Length.Ticks));
}

public sealed record ExportProgress(double Fraction, TimeSpan Processed, TimeSpan Elapsed)
{
    private static readonly TimeSpan SettlingTime = TimeSpan.FromSeconds(2);

    public int Percent => (int)Math.Clamp(Math.Round(Fraction * 100), 0, 100);
    /// <summary>Time left at the average speed so far; <c>null</c> while it is too early to tell.</summary>
    public TimeSpan? Remaining => Fraction is > 0.01 and <= 1 && Elapsed >= SettlingTime ? Elapsed * ((1 - Fraction) / Fraction) : null;
}

public sealed record ExportResult(bool Success, bool Cancelled, string? ErrorMessage, string TechnicalDetails)
{
    /// <summary>The formatted FFmpeg command line that was (or would have been) executed, when known.</summary>
    public string? Command { get; init; }

    public string? OutputPath { get; init; }
    public static ExportResult Completed(string outputPath) => new(true, false, null, string.Empty) { OutputPath = outputPath };
    public static ExportResult CancelledByUser() => new(false, true, null, string.Empty);
    public static ExportResult Failed(string message, string details) => new(false, false, message, details);
}
