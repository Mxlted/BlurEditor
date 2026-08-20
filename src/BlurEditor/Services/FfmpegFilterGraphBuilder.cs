using System.Globalization;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfmpegFilterGraphBuilder
{
    public string Build(VideoMetadata metadata, IEnumerable<BlurRegion> regions)
    {
        var enabled = regions.Where(region => region.Enabled).ToArray();
        if (enabled.Length == 0) return "[0:v:0]null[vout]";

        var parts = new List<string>();
        var input = "0:v:0";
        for (var index = 0; index < enabled.Length; index++)
        {
            var region = enabled[index];
            var pixels = VideoCoordinateMapper.NormalizedToPixels(
                region.Bounds, metadata.DisplayPixelWidth, metadata.DisplayPixelHeight);
            var baseLabel = $"base{index}";
            var cropInputLabel = $"cropin{index}";
            var blurLabel = $"blur{index}";
            var outputLabel = index == enabled.Length - 1 ? "vout" : $"v{index + 1}";
            var sigma = region.Strength switch
            {
                BlurStrength.Low => 8,
                BlurStrength.Medium => 16,
                _ => 28
            };
            var steps = region.Strength == BlurStrength.High ? 3 : 2;

            parts.Add($"[{input}]split=2[{baseLabel}][{cropInputLabel}]");
            parts.Add($"[{cropInputLabel}]crop={pixels.Width}:{pixels.Height}:{pixels.X}:{pixels.Y},gblur=sigma={sigma}:steps={steps}[{blurLabel}]");

            var enable = string.Empty;
            if (region.TimingMode == MaskTimingMode.CustomRange)
            {
                var start = region.Start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                var end = region.End.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
                enable = $":enable='between(t,{start},{end})'";
            }
            parts.Add($"[{baseLabel}][{blurLabel}]overlay={pixels.X}:{pixels.Y}{enable}[{outputLabel}]");
            input = outputLabel;
        }

        return string.Join(';', parts);
    }
}
