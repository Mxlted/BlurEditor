using System.Text.RegularExpressions;

namespace BlurEditor.Models;

public sealed partial record VideoMetadata
{
    private readonly bool? _hasAudio;

    public required string Path { get; init; }
    /// <summary>Absolute ffprobe stream index, including any audio or artwork streams before the picture.</summary>
    public int VideoStreamIndex { get; init; }
    public string VideoStreamSpecifier => $"0:{VideoStreamIndex}";
    public bool HasMultipleVideoStreams { get; init; }
    public string VideoCodec { get; init; } = "unknown";
    /// <summary>Codec name of the first audio stream; <c>null</c> when there is none or ffprobe could not name it.</summary>
    public string? AudioCodec { get; init; }
    public string PixelFormat { get; init; } = "unknown";
    public string? ColorRange { get; init; }
    public string? ColorSpace { get; init; }
    public int CodedWidth { get; init; }
    public int CodedHeight { get; init; }
    public int RotationDegrees { get; init; }
    public double SampleAspectRatio { get; init; } = 1;
    public double FrameRate { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsVariableFrameRate { get; init; }
    /// <summary>True when the source has an audio stream (even one whose codec is unknown); defaults to "a codec was named".</summary>
    public bool HasAudio { get => _hasAudio ?? !string.IsNullOrWhiteSpace(AudioCodec); init => _hasAudio = value; }
    public string AudioLabel => HasAudio ? (string.IsNullOrWhiteSpace(AudioCodec) ? "AUDIO" : AudioCodec.ToUpperInvariant()) : "NO AUDIO";
    public bool IsQuarterTurn => Math.Abs(RotationDegrees % 180) == 90;
    public int DisplayPixelWidth => IsQuarterTurn ? CodedHeight : CodedWidth;
    public int DisplayPixelHeight => IsQuarterTurn ? CodedWidth : CodedHeight;
    public double DisplaySampleAspectRatio => IsQuarterTurn && SampleAspectRatio > 0 ? 1 / SampleAspectRatio : SampleAspectRatio;
    public double DisplayAspectRatio => DisplayPixelHeight <= 0 ? 16d / 9d : DisplayPixelWidth * Math.Max(DisplaySampleAspectRatio, 0.0001) / DisplayPixelHeight;
    public string ResolutionLabel => $"{DisplayPixelWidth} × {DisplayPixelHeight}";
    public string FrameRateLabel => IsVariableFrameRate ? $"{FrameRate:0.###} fps VFR" : $"{FrameRate:0.###} fps";
    public TimeSpan FrameDuration => TimeSpan.FromSeconds(1 / (FrameRate > 0 && double.IsFinite(FrameRate) ? FrameRate : 30));
    /// <summary>Bits per component implied by <see cref="PixelFormat"/> (8 when it cannot be told).</summary>
    public int BitDepth => ParseBitDepth(PixelFormat);
    /// <summary>True for 9-bit and deeper sources, which export as 10-bit Main10 to avoid truncation.</summary>
    public bool IsHighBitDepth => BitDepth > 8;

    /// <summary>
    /// Reads the component depth out of an FFmpeg pixel-format name: planar <c>yuv420p10le</c>/<c>gbrp16le</c> carry it
    /// after the <c>p</c>, semi-planar <c>p010le</c>/<c>p016le</c> and packed <c>y210le</c> in their last two digits,
    /// <c>gray16le</c> after the prefix; the odd deep RGB names are listed. Anything else (<c>yuv420p</c>, <c>yuv410p</c>,
    /// <c>nv12</c>, <c>rgb24</c>, unknown) is 8-bit.
    /// </summary>
    public static int ParseBitDepth(string? pixelFormat)
    {
        if (string.IsNullOrWhiteSpace(pixelFormat)) return 8;
        var name = pixelFormat.Trim().ToLowerInvariant();
        if (name.EndsWith("le", StringComparison.Ordinal) || name.EndsWith("be", StringComparison.Ordinal)) name = name[..^2];
        if (PlanarDepth().Match(name) is { Success: true } planar) return int.Parse(planar.Groups[1].Value);
        if (PackedDepth().Match(name) is { Success: true } packed) return int.Parse(packed.Groups[1].Value);
        if (GrayDepth().Match(name) is { Success: true } gray) return int.Parse(gray.Groups[1].Value);
        return name switch
        {
            "rgb48" or "bgr48" or "rgba64" or "bgra64" or "ayuv64" => 16,
            "xyz12" or "xv36" => 12,
            "x2rgb10" or "x2bgr10" or "xv30" or "nv20" => 10,
            _ => 8
        };
    }

    [GeneratedRegex(@"p(\d{1,2})$")]
    private static partial Regex PlanarDepth();
    [GeneratedRegex(@"^[py]\d(\d{2})$")]
    private static partial Regex PackedDepth();
    [GeneratedRegex(@"^(?:gray|ya)(\d{1,2})$")]
    private static partial Regex GrayDepth();
}
