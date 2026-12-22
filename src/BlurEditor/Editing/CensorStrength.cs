using BlurEditor.Models;

namespace BlurEditor.Editing;

/// <summary>
/// The one place that maps a mask's strength to numbers. The export (FFmpeg <c>gblur</c> sigma / pixelate downscale
/// factor) and the stage preview (WPF <c>BlurEffect</c> radius) both derive from <see cref="Factor"/>, so changing a
/// preset here keeps the preview and the output in step.
/// </summary>
public static class CensorStrength
{
    public const int LowFactor = 8;
    public const int MediumFactor = 16;
    public const int HighFactor = 28;
    /// <summary>Custom strength maps 1..100 % to <c>0.6 × percent</c>, never below <see cref="MinimumFactor"/>.</summary>
    public const double CustomScale = 0.6;
    public const int MinimumFactor = 2;

    /// <summary>Ratio between the WPF Gaussian blur radius that looks like a given gblur sigma on screen (empirical).</summary>
    private const double PreviewRadiusPerSigma = 3;

    /// <summary>Drawing this many points takes about 4 ms, which the stage spends 30 times a second for every pixelated mask.</summary>
    private const double MostPreviewPoints = 200_000;

    /// <summary>Blur sigma and pixelate downscale factor for a strength preset (or the custom percentage).</summary>
    public static int Factor(BlurStrength strength, int customStrength) => strength switch
    {
        BlurStrength.Low => LowFactor,
        BlurStrength.Medium => MediumFactor,
        BlurStrength.High => HighFactor,
        _ => Math.Max(MinimumFactor, (int)Math.Round(Math.Clamp(customStrength, 1, 100) * CustomScale))
    };

    public static int Factor(BlurRegion region) => Factor(region.Strength, region.CustomStrength);

    /// <summary>Radius for the stage's <c>BlurEffect</c> approximation of <see cref="Factor"/>.</summary>
    public static double PreviewBlurRadius(BlurStrength strength, int customStrength, double displayScale = 1) =>
        double.IsFinite(displayScale) && displayScale > 0
            ? Math.Clamp(Factor(strength, customStrength) * PreviewRadiusPerSigma * displayScale, 0, 100)
            : 0;

    /// <summary>The same block grid drives export and preview, including masks smaller than one block.</summary>
    public static (int Width, int Height) PixelGrid(int width, int height, BlurStrength strength, int customStrength)
    {
        var factor = Factor(strength, customStrength);
        return (Math.Max(1, width / factor), Math.Max(1, height / factor));
    }

    /// <summary>
    /// How many points of every block the stage averages, across and down, for a mask of this many pixels. Every pixel of small blocks and
    /// every second one of larger blocks look like the export: over text they are about one brightness level off, a single point 30 to 50.
    /// Very large masks get fewer, so that the window stays quick.
    /// </summary>
    public static int PreviewPointsPerBlock(int width, int height, (int Width, int Height) grid)
    {
        var block = (int)Math.Ceiling(Math.Max((double)width / grid.Width, (double)height / grid.Height));
        var affordable = (int)Math.Sqrt(MostPreviewPoints / grid.Width / grid.Height);
        return Math.Clamp(affordable, 1, Math.Min(block, Math.Max(8, (block + 1) / 2)));
    }
}
