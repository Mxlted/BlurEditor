using System.Diagnostics;

namespace BlurEditor.Services;

public sealed record NvencStatus(bool Available, string Summary, string Details);

public sealed class NvencCapabilityService(FfmpegInstallation installation)
{
    public async Task<NvencStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        var encoders = await RunAsync(new[] { "-hide_banner", "-encoders" }, cancellationToken);
        if (encoders.ExitCode != 0)
            return new NvencStatus(false, "FFmpeg could not enumerate encoders.", encoders.Error);
        if (!encoders.Output.Contains("hevc_nvenc", StringComparison.OrdinalIgnoreCase))
            return new NvencStatus(false, "This FFmpeg build does not include the hevc_nvenc encoder.", encoders.Output);

        var initialize = await RunAsync(new[]
        {
            "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=256x256:r=1:d=0.1",
            "-frames:v", "1", "-c:v", "hevc_nvenc", "-f", "null", "-"
        }, cancellationToken);
        if (initialize.ExitCode == 0)
            return new NvencStatus(true, "NVIDIA HEVC ready", string.Empty);

        var details = initialize.Error + Environment.NewLine + initialize.Output;
        var summary = details.Contains("nvcuda", StringComparison.OrdinalIgnoreCase)
            ? "NVIDIA's CUDA driver could not be loaded. Install or update the NVIDIA display driver."
            : details.Contains("No capable devices", StringComparison.OrdinalIgnoreCase) || details.Contains("not support", StringComparison.OrdinalIgnoreCase)
                ? "No compatible NVIDIA NVENC device was found, or its driver is too old."
                : "HEVC NVENC is present but could not initialize on this machine.";
        return new NvencStatus(false, summary, details.Trim());
    }

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(IEnumerable<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(installation.FfmpegPath)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg could not be started.");
        var outputTask = process.StandardOutput.ReadToEndAsync(token);
        var errorTask = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        return (process.ExitCode, await outputTask, await errorTask);
    }
}
