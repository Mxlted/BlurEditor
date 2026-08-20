using BlurEditor.Models;

namespace BlurEditor.Services;

public interface IVideoEncoder
{
    string CodecName { get; }
    void AddArguments(ICollection<string> arguments, ExportQuality quality, VideoMetadata metadata);
}

public sealed class HevcNvencEncoder : IVideoEncoder
{
    public string CodecName => "hevc_nvenc";

    public void AddArguments(ICollection<string> arguments, ExportQuality quality, VideoMetadata metadata)
    {
        var (preset, cq, lookAhead) = quality switch
        {
            ExportQuality.Smaller => ("p5", "29", "16"),
            ExportQuality.Balanced => ("p5", "25", "20"),
            ExportQuality.High => ("p6", "21", "24"),
            ExportQuality.VeryHigh => ("p7", "17", "32"),
            _ => ("p6", "21", "24")
        };
        Add(arguments, "-c:v", CodecName, "-preset", preset, "-tune", "hq", "-rc", "vbr",
            "-cq", cq, "-b:v", "0", "-spatial-aq", "1", "-temporal-aq", "1", "-rc-lookahead", lookAhead);
        if (metadata.PixelFormat.Contains("10", StringComparison.OrdinalIgnoreCase))
            Add(arguments, "-pix_fmt", "p010le", "-profile:v", "main10");
        else
            Add(arguments, "-pix_fmt", "yuv420p", "-profile:v", "main");
    }

    private static void Add(ICollection<string> destination, params string[] values)
    {
        foreach (var value in values) destination.Add(value);
    }
}
