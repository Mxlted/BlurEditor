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
        FfmpegProcess.Add(arguments, "-c:v", CodecName, "-preset", preset, "-tune", "hq", "-rc", "vbr",
            "-cq", cq, "-b:v", "0", "-spatial-aq", "1", "-temporal-aq", "1", "-rc-lookahead", lookAhead);
        // Anything deeper than 8 bits (10/12/16-bit planar, p010, deep RGB) is encoded as 10-bit Main10; NVENC has no 12/16-bit HEVC.
        if (metadata.IsHighBitDepth)
            FfmpegProcess.Add(arguments, "-pix_fmt", "p010le", "-profile:v", "main10");
        else
            FfmpegProcess.Add(arguments, "-pix_fmt", "yuv420p", "-profile:v", "main");
    }
}
