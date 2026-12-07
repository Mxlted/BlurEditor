namespace BlurEditor.Services;

public sealed record NvencStatus(bool Available, string Summary, string Details);

public sealed class NvencCapabilityService(FfmpegInstallation installation)
{
    public async Task<NvencStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        var encoders = await RunAsync(new[] { "-hide_banner", "-encoders" }, cancellationToken);
        if (encoders.ExitCode != 0)
            return new NvencStatus(false, "FFmpeg could not enumerate encoders.", encoders.StdErr);
        if (!encoders.StdOut.Contains("hevc_nvenc", StringComparison.OrdinalIgnoreCase))
            return new NvencStatus(false, "This FFmpeg build does not include the hevc_nvenc encoder.", encoders.StdOut);

        var initialize = await RunAsync(new[]
        {
            "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=256x256:r=1:d=0.1",
            "-frames:v", "1", "-c:v", "hevc_nvenc", "-f", "null", "-"
        }, cancellationToken);
        if (initialize.ExitCode == 0)
            return new NvencStatus(true, "NVIDIA HEVC ready", string.Empty);

        var details = initialize.StdErr + Environment.NewLine + initialize.StdOut;
        var summary = details.Contains("nvcuda", StringComparison.OrdinalIgnoreCase)
            ? "NVIDIA's CUDA driver could not be loaded. Install or update the NVIDIA display driver."
            : details.Contains("No capable devices", StringComparison.OrdinalIgnoreCase) || details.Contains("not support", StringComparison.OrdinalIgnoreCase)
                ? "No compatible NVIDIA NVENC device was found, or its driver is too old."
                : "HEVC NVENC is present but could not initialize on this machine.";
        return new NvencStatus(false, summary, details.Trim());
    }

    private Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(IEnumerable<string> arguments, CancellationToken token) =>
        FfmpegProcess.RunAsync(installation.FfmpegPath, arguments, token);
}
