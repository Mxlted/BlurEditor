using System.Globalization;
using System.Text;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfmpegFilterGraphBuilder
{
    /// <summary>How far past the last kept frame decoding may run on; see <see cref="KeepVideo"/>.</summary>
    private static readonly TimeSpan StopMargin = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Builds the video filter graph: the per-mask censor chain, then — when <paramref name="keptRanges"/> does not
    /// cover the whole source — a <c>select</c>/<c>setpts</c> chain that keeps only those ranges.
    /// Mask <c>enable</c> expressions run before the cut, so they keep using source time. Always ends in <c>[vout]</c>.
    /// </summary>
    /// <param name="timing">Which frame each edit point refers to; assumes evenly spaced frames when omitted.</param>
    /// <param name="origin">Source time at which FFmpeg starts reading (its input seek), which the graph sees as zero.</param>
    public string Build(VideoMetadata metadata, IEnumerable<BlurRegion> regions, IReadOnlyList<TimeRange>? keptRanges = null,
        FrameTiming? timing = null, TimeSpan origin = default)
    {
        timing ??= new FrameTiming(metadata.FrameDuration);
        var cut = !IsPassThrough(keptRanges, metadata.Duration);
        var maskOutput = cut ? "vmask" : "vout";
        var enabled = regions.Where(region => region.Enabled).ToArray();
        var parts = new List<string>();
        var input = metadata.VideoStreamSpecifier;
        if (enabled.Length == 0) parts.Add($"[{input}]null[{maskOutput}]");

        for (var index = 0; index < enabled.Length; index++)
        {
            var region = enabled[index];
            var pixels = VideoCoordinateMapper.NormalizedToPixels(
                region.Bounds, metadata.DisplayPixelWidth, metadata.DisplayPixelHeight);
            var baseLabel = $"base{index}";
            var cropInputLabel = $"cropin{index}";
            var blurLabel = $"blur{index}";
            var outputLabel = index == enabled.Length - 1 ? maskOutput : $"v{index + 1}";
            var enable = region.TimingMode == MaskTimingMode.CustomRange
                ? $":enable='{ActiveExpression(region, metadata.Duration, timing, origin)}'"
                : string.Empty;
            // drawbox uses 8-bit studio-range color coefficients. Other formats need a color-managed overlay.
            if (region.Style == CensorStyle.Solid && CanDrawBox(metadata))
            {
                parts.Add($"[{input}]drawbox=x={pixels.X}:y={pixels.Y}:w={pixels.Width}:h={pixels.Height}:color=0x{region.SolidColor:X6}:t=fill{enable}[{outputLabel}]");
                input = outputLabel;
                continue;
            }
            parts.Add($"[{input}]split=2[{baseLabel}][{cropInputLabel}]");
            var overlayFormat = "auto";
            if (region.Style == CensorStyle.Solid)
            {
                // One opaque swatch starts at the first source timestamp. Overlay reuses it for subsequent frames.
                var color = region.SolidColor;
                parts.Add($"[{cropInputLabel}]trim=end_frame=1,crop=1:1:0:0:exact=1,format=rgba," +
                    $"lutrgb=r={color >> 16}:g={(color >> 8) & 255}:b={color & 255}:a=255," +
                    $"scale={pixels.Width}:{pixels.Height}:flags=neighbor,format=rgba[{blurLabel}]");
                overlayFormat = metadata.IsHighBitDepth ? "yuv420p10" : "yuv420";
            }
            else
            {
                parts.Add($"[{cropInputLabel}]crop={pixels.Width}:{pixels.Height}:{pixels.X}:{pixels.Y}:exact=1,{CensorFilter(region, pixels)}[{blurLabel}]");
            }
            parts.Add($"[{baseLabel}][{blurLabel}]overlay={pixels.X}:{pixels.Y}:format={overlayFormat}{enable}[{outputLabel}]");
            input = outputLabel;
        }

        if (cut) parts.Add(KeepVideo(maskOutput, "vout", timing.Align(keptRanges!, metadata.Duration), origin));
        return string.Join(';', parts);
    }

    /// <summary>
    /// Audio counterpart of the cut: <c>[0:a:0] … [aout]</c>, sample-exact pieces of the same lengths as the video's.
    /// Only valid when the source has audio and a cut is active.
    /// </summary>
    public string BuildAudio(VideoMetadata metadata, IReadOnlyList<TimeRange> keptRanges, FrameTiming? timing = null, TimeSpan origin = default)
    {
        var pieces = (timing ?? new FrameTiming(metadata.FrameDuration)).Align(keptRanges, metadata.Duration);
        // Fill gaps and a late start with silence first: pieces are joined by length, so a missing stretch would pull the rest forward.
        const string source = "[0:a:0]aresample=async=1:first_pts=0";
        string Trim(KeptPiece piece) => $"atrim={Seconds(piece.Start - origin)}:{Seconds(piece.End - origin)},asetpts=PTS-STARTPTS";
        if (pieces.Count == 1) return $"{source},{Trim(pieces[0])}[aout]";
        string Labels(string name) => string.Concat(pieces.Select((_, index) => $"[{name}{index}]"));
        var trims = string.Join(';', pieces.Select((piece, index) => $"[aseg{index}]{Trim(piece)}[akeep{index}]"));
        return $"{source},asplit={pieces.Count}{Labels("aseg")};{trims};{Labels("akeep")}concat=n={pieces.Count}:v=0:a=1[aout]";
    }

    /// <summary>True when the ranges are absent or a single range spanning the whole source, so no trim chain is needed.</summary>
    public static bool IsPassThrough(IReadOnlyList<TimeRange>? keptRanges, TimeSpan duration) =>
        TimeRange.CoversWhole(keptRanges, duration);

    /// <summary>
    /// Keeps the frames of every piece and gives each an absolute output time: its source time minus all removed time before it.
    /// Joining separately trimmed pieces with <c>concat</c> would guess their lengths from the frames, and drift away from the
    /// audio wherever frames are unevenly spaced.
    /// </summary>
    private static string KeepVideo(string input, string output, IReadOnlyList<KeptPiece> pieces, TimeSpan origin)
    {
        if (pieces.Count == 0) throw new ArgumentException("At least one kept range is required.", nameof(pieces));
        var select = string.Join('+', pieces.Select(piece => piece.EndFrame is { } end
            ? $"gte(t,{Seconds(piece.FirstFrame - origin)})*lt(t,{Seconds(end - origin)})"
            : $"gte(t,{Seconds(piece.FirstFrame - origin)})"));
        var time = new StringBuilder("T");
        var keptUntil = origin;
        foreach (var piece in pieces)
        {
            // clip() grows with T inside a removed stretch, so a frame already on screen when a piece starts lands exactly on that start.
            if (piece.Start > keptUntil)
                time.Append($"-clip(T-{Seconds(keptUntil - origin)},0,{Seconds(piece.Start - keptUntil)})");
            keptUntil = piece.End;
        }
        // select decides which frames are kept. trim only stops FFmpeg from decoding the rest of a long video for nothing, and stays
        // clear of the last frame because it rounds to the source's time base: a whole frame in AVI.
        var stop = pieces[^1].EndFrame is { } last ? $"trim=end={Seconds(last + StopMargin - origin)}," : string.Empty;
        return $"[{input}]{stop}select='{select}',setpts='if(N,round(({time})/TB),0)'[{output}]";
    }

    /// <summary>When a custom-range mask is on, as an expression of each frame's start time <c>t</c>.</summary>
    private static string ActiveExpression(BlurRegion region, TimeSpan duration, FrameTiming timing, TimeSpan origin)
    {
        var start = Seconds(timing.MaskStart(region.Start) - origin);
        // A range that reaches the probed end means "to the last frame", even when the container understates its length.
        return region.End >= duration - FrameTiming.PreviewLead
            ? $"gte(t,{start})"
            : $"between(t,{start},{Seconds(region.End + FrameTiming.PreviewLead - origin)})";
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);

    private static bool CanDrawBox(VideoMetadata video) =>
        video.PixelFormat is ("yuv420p" or "yuv422p" or "yuv444p") &&
        video.ColorRange != "pc" &&
        video.ColorSpace is (null or "unknown" or "bt470bg" or "smpte170m");

    private static string CensorFilter(BlurRegion region, PixelRect pixels)
    {
        var factor = CensorStrength.Factor(region);
        switch (region.Style)
        {
            case CensorStyle.Pixelate:
            {
                var (smallWidth, smallHeight) = CensorStrength.PixelGrid(pixels.Width, pixels.Height, region.Strength, region.CustomStrength);
                return string.Create(CultureInfo.InvariantCulture,
                    $"scale={smallWidth}:{smallHeight}:flags=area,scale={pixels.Width}:{pixels.Height}:flags=neighbor");
            }
            default:
            {
                var steps = factor >= CensorStrength.HighFactor ? 3 : 2;
                return string.Create(CultureInfo.InvariantCulture, $"gblur=sigma={factor}:steps={steps}");
            }
        }
    }
}
