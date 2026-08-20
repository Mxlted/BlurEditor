using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace BlurEditor.Services;

public sealed class PreviewProxyService(FfmpegInstallation installation) : IDisposable
{
    private readonly HashSet<string> _temporaryFiles = new(StringComparer.OrdinalIgnoreCase);

    public async Task<string> CreateAsync(string inputPath, CancellationToken cancellationToken)
    {
        var root = Path.Combine(Path.GetTempPath(), "BlurEditor", "Preview");
        Directory.CreateDirectory(root);
        var identity = $"{Path.GetFullPath(inputPath)}|{File.GetLastWriteTimeUtc(inputPath).Ticks}|{new FileInfo(inputPath).Length}";
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..20] + ".mp4";
        var output = Path.Combine(root, name);
        _temporaryFiles.Add(output);
        if (File.Exists(output) && new FileInfo(output).Length > 1024) return output;

        var start = new ProcessStartInfo(installation.FfmpegPath)
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-hide_banner", "-nostdin", "-y", "-i", inputPath,
            "-map", "0:v:0", "-map", "0:a:0?",
            "-vf", "scale=1280:1280:force_original_aspect_ratio=decrease:force_divisible_by=2,setsar=1",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "22",
            "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart", output
        }) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg could not prepare a compatible preview.");
        using var registration = cancellationToken.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(cancellationToken);
        var errors = await errorTask;
        if (process.ExitCode != 0 || !File.Exists(output))
        {
            try { if (File.Exists(output)) File.Delete(output); } catch { }
            throw new InvalidOperationException($"A compatible preview could not be created. {errors.Trim()}");
        }
        return output;
    }

    public void Dispose()
    {
        foreach (var file in _temporaryFiles)
            try { if (File.Exists(file)) File.Delete(file); } catch { }
        _temporaryFiles.Clear();
    }
}
