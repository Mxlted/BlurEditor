namespace BlurEditor.Services;

public sealed record FfmpegInstallation(string FfmpegPath, string FfprobePath, bool IsBundled);
public sealed record FfmpegLocationResult(FfmpegInstallation? Installation, string? Error)
{
    public bool Success => Installation is not null;
}

public sealed class FfmpegLocator
{
    public FfmpegLocationResult Locate(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var result = FromCandidate(overridePath, false);
            return result ?? new FfmpegLocationResult(null,
                "The custom FFmpeg location is invalid. Select a folder containing both ffmpeg.exe and ffprobe.exe, or clear the override.");
        }

        var baseDirectory = AppContext.BaseDirectory;
        foreach (var bundled in new[]
        {
            Path.Combine(baseDirectory, "tools", "ffmpeg"),
            Path.Combine(baseDirectory, "ffmpeg"),
            baseDirectory
        })
        {
            var result = FromCandidate(bundled, true);
            if (result is not null) return result;
        }

        var ffmpeg = FindOnPath("ffmpeg.exe");
        var ffprobe = FindOnPath("ffprobe.exe");
        if (ffmpeg is not null && ffprobe is not null)
            return new FfmpegLocationResult(new FfmpegInstallation(ffmpeg, ffprobe, false), null);

        return new FfmpegLocationResult(null,
            "FFmpeg and ffprobe could not be found. Place both executables in tools\\ffmpeg beside BlurEditor, or add them to PATH.");
    }

    private static FfmpegLocationResult? FromCandidate(string candidate, bool bundled)
    {
        try
        {
            var fullCandidate = Path.GetFullPath(Environment.ExpandEnvironmentVariables(candidate.Trim('"')));
            var directory = Directory.Exists(fullCandidate) ? fullCandidate : Path.GetDirectoryName(fullCandidate);
            if (directory is null) return null;
            var ffmpeg = Directory.Exists(fullCandidate)
                ? Path.Combine(directory, "ffmpeg.exe")
                : fullCandidate;
            var ffprobe = Path.Combine(directory, "ffprobe.exe");
            return File.Exists(ffmpeg) && File.Exists(ffprobe)
                ? new FfmpegLocationResult(new FfmpegInstallation(ffmpeg, ffprobe, bundled), null)
                : null;
        }
        catch
        {
            // A malformed override (illegal characters, an unreachable share) is simply "not found".
            return null;
        }
    }

    private static string? FindOnPath(string executable)
    {
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(entry.Trim('"'), executable);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            catch { /* Ignore malformed PATH entries. */ }
        }
        return null;
    }
}
