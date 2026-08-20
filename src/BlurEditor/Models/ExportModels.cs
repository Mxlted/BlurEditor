namespace BlurEditor.Models;

public enum ExportQuality { Smaller, Balanced, High, VeryHigh }
public enum AppTheme { System, Dark, Light }

public sealed record ExportRequest(string InputPath, string OutputPath, VideoMetadata Metadata,
    IReadOnlyList<BlurRegion> Regions, ExportQuality Quality);

public sealed record ExportProgress(double Fraction, TimeSpan Processed, TimeSpan Elapsed)
{
    public int Percent => (int)Math.Clamp(Math.Round(Fraction * 100), 0, 100);
}

public sealed record ExportResult(bool Success, bool Cancelled, string? ErrorMessage, string TechnicalDetails)
{
    /// <summary>The formatted FFmpeg command line that was (or would have been) executed, when known.</summary>
    public string? Command { get; init; }

    public static ExportResult Completed() => new(true, false, null, string.Empty);
    public static ExportResult CancelledByUser() => new(false, true, null, string.Empty);
    public static ExportResult Failed(string message, string details) => new(false, false, message, details);
}
