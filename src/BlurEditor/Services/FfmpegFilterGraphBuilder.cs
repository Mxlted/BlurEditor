using System.Globalization;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfmpegFilterGraphBuilder
{
    /// <summary>
    /// Builds the video filter graph: the per-mask censor chain, then — when <paramref name="keptRanges"/> does not
    /// cover the whole source — a <c>trim</c>/<c>setpts</c>/<c>concat</c> chain that keeps only those ranges.
    /// Mask <c>enable</c> expressions run before the trim, so they keep using source time. Always ends in <c>[vout]</c>.
    /// </summary>
    public string Build(VideoMetadata metadata, IEnumerable<BlurRegion> regions, IReadOnlyList<TimeRange>? keptRanges = null)
    {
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
                ? $":enable='between(t,{Seconds(region.Start)},{Seconds(region.End)})'"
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

        if (cut) parts.AddRange(CutChain(maskOutput, "vout", keptRanges!, audio: false));
        return string.Join(';', parts);
    }

    /// <summary>Audio counterpart of the cut chain: <c>[0:a:0] … [aout]</c>. Only valid when the source has audio and a cut is active.</summary>
    public string BuildAudio(IReadOnlyList<TimeRange> keptRanges) =>
        string.Join(';', CutChain("0:a:0", "aout", keptRanges, audio: true));

    /// <summary>True when the ranges are absent or a single range spanning the whole source, so no trim chain is needed.</summary>
    public static bool IsPassThrough(IReadOnlyList<TimeRange>? keptRanges, TimeSpan duration) =>
        TimeRange.CoversWhole(keptRanges, duration);

    private static IEnumerable<string> CutChain(string input, string output, IReadOnlyList<TimeRange> ranges, bool audio)
    {
        if (ranges.Count == 0) throw new ArgumentException("At least one kept range is required.", nameof(ranges));
        var prefix = audio ? "a" : string.Empty;
        var trim = audio ? "atrim" : "trim";
        var setpts = audio ? "asetpts" : "setpts";
        if (ranges.Count == 1)
        {
            yield return $"[{input}]{trim}={Seconds(ranges[0].Start)}:{Seconds(ranges[0].End)},{setpts}=PTS-STARTPTS[{output}]";
            yield break;
        }
        var splitLabels = string.Concat(Enumerable.Range(0, ranges.Count).Select(index => $"[{prefix}seg{index}]"));
        yield return $"[{input}]{prefix}split={ranges.Count}{splitLabels}";
        for (var index = 0; index < ranges.Count; index++)
            yield return $"[{prefix}seg{index}]{trim}={Seconds(ranges[index].Start)}:{Seconds(ranges[index].End)},{setpts}=PTS-STARTPTS[{prefix}keep{index}]";
        var keepLabels = string.Concat(Enumerable.Range(0, ranges.Count).Select(index => $"[{prefix}keep{index}]"));
        yield return $"{keepLabels}concat=n={ranges.Count}:v={(audio ? 0 : 1)}:a={(audio ? 1 : 0)}[{output}]";
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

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
