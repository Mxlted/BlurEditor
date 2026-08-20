using System.Diagnostics;
using System.Globalization;
using System.Text;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class VideoExporter(
    FfmpegInstallation installation,
    IVideoEncoder encoder,
    FfmpegFilterGraphBuilder filterBuilder)
{
    public async Task<ExportResult> ExportAsync(
        ExportRequest request,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            ValidateRequest(request);
            var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath))!;
            Directory.CreateDirectory(outputDirectory);
            CheckFreeSpace(outputDirectory);
        }
        catch (Exception exception)
        {
            return ExportResult.Failed(exception.Message, exception.ToString());
        }

        var arguments = BuildArguments(request);
        var command = FormatCommand(installation.FfmpegPath, arguments);
        AppLogger.Info($"FFmpeg export command: {command}");
        var start = new ProcessStartInfo(installation.FfmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("FFmpeg could not be started.");
            using var cancellation = cancellationToken.Register(() => TryKill(process));
            var errorTask = process.StandardError.ReadToEndAsync();
            var progressTask = ReadProgressAsync(process, request.Metadata.Duration, stopwatch, progress, cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            await progressTask;
            var errors = await errorTask;

            if (process.ExitCode == 0 && File.Exists(request.OutputPath))
            {
                progress?.Report(new ExportProgress(1, request.Metadata.Duration, stopwatch.Elapsed));
                AppLogger.Info($"Export completed in {stopwatch.Elapsed}: {request.OutputPath}");
                return ExportResult.Completed() with { Command = command };
            }

            TryDelete(request.OutputPath);
            var message = FriendlyExportError(errors, process.ExitCode);
            AppLogger.Error($"Export failed ({process.ExitCode}): {errors}");
            return ExportResult.Failed(message, errors) with { Command = command };
        }
        catch (OperationCanceledException)
        {
            TryDelete(request.OutputPath);
            AppLogger.Info("Export cancelled by user; incomplete output removed.");
            return ExportResult.CancelledByUser();
        }
        catch (Exception exception)
        {
            TryDelete(request.OutputPath);
            AppLogger.Error("Export process failed", exception);
            return ExportResult.Failed("FFmpeg could not complete the export.", exception.ToString()) with { Command = command };
        }
    }

    public IReadOnlyList<string> BuildArguments(ExportRequest request)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-nostdin", "-y", "-i", request.InputPath,
            "-filter_complex", filterBuilder.Build(request.Metadata, request.Regions),
            "-map", "[vout]", "-map", "0:a:0?"
        };
        encoder.AddArguments(arguments, request.Quality, request.Metadata);

        if (request.Metadata.HasAudio)
        {
            if (CanCopyAudioToMp4(request.Metadata.AudioCodec!))
                Add(arguments, "-c:a", "copy");
            else
                Add(arguments, "-c:a", "aac", "-b:a", "192k");
        }
        Add(arguments,
            "-map_metadata", "0",
            "-metadata:s:v:0", "rotate=0",
            "-movflags", "+faststart",
            "-progress", "pipe:1",
            "-nostats",
            request.OutputPath);
        return arguments;
    }

    public static string FormatCommand(string executable, IEnumerable<string> arguments) =>
        string.Join(' ', new[] { QuoteForDisplay(executable) }.Concat(arguments.Select(QuoteForDisplay)));

    private static async Task ReadProgressAsync(Process process, TimeSpan duration, Stopwatch stopwatch,
        IProgress<ExportProgress>? progress, CancellationToken token)
    {
        string? line;
        while ((line = await process.StandardOutput.ReadLineAsync(token)) is not null)
        {
            if (!line.StartsWith("out_time=", StringComparison.Ordinal)) continue;
            var value = line["out_time=".Length..];
            if (!TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var processed)) continue;
            var fraction = duration.TotalMilliseconds <= 0 ? 0 : processed.TotalMilliseconds / duration.TotalMilliseconds;
            progress?.Report(new ExportProgress(Math.Clamp(fraction, 0, 1), processed, stopwatch.Elapsed));
        }
    }

    private static void ValidateRequest(ExportRequest request)
    {
        if (!File.Exists(request.InputPath)) throw new FileNotFoundException("The source video no longer exists.", request.InputPath);
        if (string.Equals(Path.GetFullPath(request.InputPath), Path.GetFullPath(request.OutputPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The output path cannot be the same as the source video.");
        foreach (var region in request.Regions.Where(region => region.Enabled && region.TimingMode == MaskTimingMode.CustomRange))
            if (region.Start > region.End) throw new InvalidOperationException($"{region.Name} has a start time after its end time.");
    }

    private static void CheckFreeSpace(string outputDirectory)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(outputDirectory));
        if (root is null) return;
        try
        {
            if (new DriveInfo(root).AvailableFreeSpace < 128L * 1024 * 1024)
                throw new IOException("There is less than 128 MB of free space on the output drive.");
        }
        catch (ArgumentException) { /* Network and virtual paths may not expose drive information. */ }
    }

    private static bool CanCopyAudioToMp4(string codec) => codec.ToLowerInvariant() is "aac" or "mp3" or "ac3" or "eac3" or "alac";
    private static void Add(ICollection<string> destination, params string[] values) { foreach (var value in values) destination.Add(value); }
    private static string QuoteForDisplay(string value) => value.Any(char.IsWhiteSpace) || value.Contains('"')
        ? $"\"{value.Replace("\"", "\\\"")}\"" : value;

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); } catch { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception exception) { AppLogger.Error("Could not remove incomplete output", exception); }
    }

    private static string FriendlyExportError(string details, int exitCode)
    {
        if (details.Contains("No space left", StringComparison.OrdinalIgnoreCase)) return "The output drive ran out of free space.";
        if (details.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) return "FFmpeg could not write to the selected output location.";
        if (details.Contains("No capable devices", StringComparison.OrdinalIgnoreCase) || details.Contains("nvcuda", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA HEVC encoding could not initialize. Check the GPU and NVIDIA driver.";
        if (details.Contains("Invalid argument", StringComparison.OrdinalIgnoreCase)) return "FFmpeg rejected an export option or video property.";
        return $"FFmpeg stopped unexpectedly (exit code {exitCode}). Open Show Details for diagnostics.";
    }
}
