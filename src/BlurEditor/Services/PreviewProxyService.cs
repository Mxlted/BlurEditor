using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class PreviewProxyService : IDisposable
{
    private static readonly TimeSpan StaleAge = TimeSpan.FromDays(7);
    private readonly FfmpegInstallation _installation;
    // Each window owns its files. Closing one cannot delete another window's preview.
    private readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public static string ProxyDirectory => Path.Combine(Path.GetTempPath(), "BlurEditor", "Preview");

    public PreviewProxyService(FfmpegInstallation installation)
    {
        _installation = installation;
        SweepStale();
    }

    public string FfmpegPath => _installation.FfmpegPath;

    /// <param name="progress">Receives the finished fraction (0..1) while converting; nothing when a copy already exists.</param>
    public async Task<string> CreateAsync(VideoMetadata video, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = new FileInfo(video.Path);
        var identity = $"{source.FullName}|{source.LastWriteTimeUtc.Ticks}|{source.Length}|{video.VideoStreamIndex}";
        lock (_cache)
        {
            if (CachedProxy(identity) is { } cached) return cached;
        }
        Directory.CreateDirectory(ProxyDirectory);
        var output = Path.Combine(ProxyDirectory, $"{Guid.NewGuid():N}.mp4");
        var partial = output + ".part";
        try
        {
            string[] arguments =
            [
                "-hide_banner", "-nostdin", "-n", "-i", source.FullName,
                "-map", video.VideoStreamSpecifier, "-map", "0:a:0?",
                // Square pixels first (anamorphic sources), fit inside 1280², then 8-bit 4:2:0 — what Media Foundation decodes reliably.
                // The player ignores a delayed picture and B-frame offsets (see Mp4EditList), so the copy must need neither:
                // picture and sound are there from the start, there are no B-frames, and every frame keeps its exact time.
                "-vf", "scale=iw*sar:ih,setsar=1,scale=1280:1280:force_original_aspect_ratio=decrease:force_divisible_by=2,format=yuv420p,setpts='if(N,PTS,0)'",
                "-c:v", "libx264", "-profile:v", "high", "-preset", "veryfast", "-crf", "22", "-bf", "0", "-g", "60", "-enc_time_base:v", "1:120000",
                ..video.HasAudio ? ["-af", "aresample=async=1:first_pts=0", ..FfmpegProcess.EncodeAac(video)] : Array.Empty<string>(),
                "-movflags", "+faststart", ..FfmpegProcess.ReportProgress, "-f", "mp4", partial
            ];
            var result = await FfmpegProcess.RunAsync(_installation.FfmpegPath, arguments, cancellationToken,
                written => progress?.Report(Math.Clamp(written / video.Duration, 0, 1)));
            cancellationToken.ThrowIfCancellationRequested();
            if (result.ExitCode != 0 || !File.Exists(partial) || new FileInfo(partial).Length == 0)
                throw new InvalidOperationException($"A compatible preview could not be created. {result.StdErr.Trim()}");
            lock (_cache)
            {
                // A second open of the same source may have finished while FFmpeg was running.
                if (CachedProxy(identity) is { } cached) return cached;
                File.Move(partial, output);
                _cache[identity] = output;
                return output;
            }
        }
        finally
        {
            await FfmpegProcess.TryDeleteAsync(partial);
        }
    }

    private string? CachedProxy(string identity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _cache.TryGetValue(identity, out var path) && File.Exists(path) ? path : null;
    }

    /// <summary>Deletes proxies (and abandoned <c>.part</c> transcodes) untouched for a week. Every error is ignored.</summary>
    public static void SweepStale()
    {
        try
        {
            if (!Directory.Exists(ProxyDirectory)) return;
            var cutoff = DateTime.UtcNow - StaleAge;
            foreach (var file in Directory.EnumerateFiles(ProxyDirectory))
                try { if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file); } catch { }
        }
        catch { }
    }

    public void Dispose()
    {
        string[] files;
        lock (_cache)
        {
            _disposed = true;
            files = _cache.Values.ToArray();
            _cache.Clear();
        }
        foreach (var file in files) FfmpegProcess.TryDelete(file);
    }
}
