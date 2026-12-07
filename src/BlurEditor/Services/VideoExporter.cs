using System.Diagnostics;
using System.Globalization;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class VideoExporter(
    FfmpegInstallation installation,
    IVideoEncoder encoder,
    FfmpegFilterGraphBuilder filterBuilder)
{
    /// <summary>Characters that make a displayed argument ambiguous in a shell, so it gets quoted like whitespace does.</summary>
    private const string ShellSensitive = ";'[]()&|<>^";

    public async Task<ExportResult> ExportAsync(
        ExportRequest request,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? stagedPath = null;
        string? command = null;
        Process? process = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateRequest(request);
            var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath))!;
            Directory.CreateDirectory(outputDirectory);
            CheckFreeSpace(outputDirectory);

            // Keep the extension for format detection. Only a file we exclusively created is eligible for cleanup.
            var candidate = Path.Combine(outputDirectory, $".blureditor-{Guid.NewGuid():N}.partial{Path.GetExtension(request.OutputPath)}");
            using (new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            stagedPath = candidate;
            var arguments = BuildArguments(request with { OutputPath = stagedPath });
            command = FormatCommand(installation.FfmpegPath, arguments);
            AppLogger.Info($"FFmpeg export command: {command}");

            var stopwatch = Stopwatch.StartNew();
            process = Process.Start(FfmpegProcess.StartInfo(installation.FfmpegPath, arguments))
                      ?? throw new InvalidOperationException("FFmpeg could not be started.");
            var running = process;
            using var cancellation = cancellationToken.Register(() => FfmpegProcess.Kill(running));
            var errorTask = process.StandardError.ReadToEndAsync();
            var progressTask = ReadProgressAsync(process, request.OutputDuration, stopwatch, progress);
            await process.WaitForExitAsync();
            await progressTask;
            var errors = await errorTask;
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                AppLogger.Error($"Export failed ({process.ExitCode}): {errors}");
                return ExportResult.Failed(FriendlyExportError(errors, process.ExitCode), errors) with { Command = command };
            }
            if (new FileInfo(stagedPath).Length == 0)
                return ExportResult.Failed("FFmpeg produced an empty video.", errors) with { Command = command };

            var finalPath = OutputFilenameService.Commit(stagedPath, request.OutputPath, request.CollisionPolicy);
            stagedPath = null;
            progress?.Report(new ExportProgress(1, request.OutputDuration, stopwatch.Elapsed));
            AppLogger.Info($"Export completed in {stopwatch.Elapsed}: {finalPath}");
            return ExportResult.Completed(finalPath) with { Command = command };
        }
        catch (OperationCanceledException)
        {
            AppLogger.Info("Export cancelled by user.");
            return ExportResult.CancelledByUser();
        }
        catch (Exception exception)
        {
            AppLogger.Error("Export process failed", exception);
            return ExportResult.Failed(exception.Message, exception.ToString()) with { Command = command };
        }
        finally
        {
            if (process is not null)
            {
                FfmpegProcess.Kill(process);
                await FfmpegProcess.WaitForExitQuietlyAsync(process);
                process.Dispose();
            }
            if (stagedPath is not null && !await FfmpegProcess.TryDeleteAsync(stagedPath))
                AppLogger.Error($"Could not remove incomplete output: {stagedPath}");
        }
    }

    public IReadOnlyList<string> BuildArguments(ExportRequest request)
    {
        // When trim/cut is active the audio goes through atrim/concat too, which forces a re-encode (AAC).
        var cutAudio = request.IsCut && !request.RemoveAudio && request.Metadata.HasAudio;
        var graph = filterBuilder.Build(request.Metadata, request.Regions, request.KeptRanges);
        if (cutAudio) graph += ";" + filterBuilder.BuildAudio(request.KeptRanges!);
        var arguments = new List<string>
        {
            "-hide_banner", "-nostdin", "-y", "-i", request.InputPath,
            "-filter_complex", graph,
            "-map", "[vout]"
        };
        if (cutAudio) Add(arguments, "-map", "[aout]");
        else if (!request.RemoveAudio) Add(arguments, "-map", "0:a:0?");
        encoder.AddArguments(arguments, request.Quality, request.Metadata);
        Add(arguments, "-tag:v", "hvc1");   // QuickTime/iOS only recognise HEVC in MP4 under the hvc1 tag

        if (request.RemoveAudio)
            Add(arguments, "-an");
        else if (request.Metadata.HasAudio)
        {
            if (!cutAudio && CanCopyAudioToMp4(request.Metadata.AudioCodec))
                Add(arguments, "-c:a", "copy");
            else
                Add(arguments, "-c:a", "aac", "-b:a", "192k");
        }
        if (request.OmitSourceMetadata)
            Add(arguments, "-map_metadata", "-1", "-map_metadata:s", "-1", "-map_chapters", "-1");
        else
            Add(arguments, "-map_metadata", "0");
        Add(arguments,
            "-metadata:s:v:0", "rotate=0",
            "-movflags", "+faststart",
            "-progress", "pipe:1",
            "-nostats",
            request.OutputPath);
        return arguments;
    }

    public static string FormatCommand(string executable, IEnumerable<string> arguments) =>
        string.Join(' ', new[] { QuoteForDisplay(executable) }.Concat(arguments.Select(QuoteForDisplay)));

    private static async Task ReadProgressAsync(Process process, TimeSpan duration, Stopwatch stopwatch, IProgress<ExportProgress>? progress)
    {
        // No token here: killing ffmpeg closes the pipe, which ends the loop.
        string? line;
        while ((line = await process.StandardOutput.ReadLineAsync()) is not null)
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
        if (request.CollisionPolicy == OutputCollisionPolicy.Fail && Path.Exists(request.OutputPath))
            throw new IOException("The output name is already in use. Choose another name or confirm replacement in Export as.");
        foreach (var region in request.Regions.Where(region => region.Enabled && region.TimingMode == MaskTimingMode.CustomRange))
            if (region.Start > region.End) throw new InvalidOperationException($"{region.Name} has a start time after its end time.");
        if (request.KeptRanges is { Count: 0 }) throw new InvalidOperationException("Everything has been trimmed or cut away; nothing is left to export.");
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

    /// <summary>Codecs MP4 can carry untouched; an unknown codec (<c>null</c>) is re-encoded instead.</summary>
    private static bool CanCopyAudioToMp4(string? codec) => codec?.ToLowerInvariant() is "aac" or "mp3" or "ac3" or "eac3" or "alac";
    private static void Add(ICollection<string> destination, params string[] values) => FfmpegProcess.Add(destination, values);
    private static string QuoteForDisplay(string value) =>
        value.Length == 0 || value.Any(c => char.IsWhiteSpace(c) || c == '"' || ShellSensitive.Contains(c))
            ? $"\"{value.Replace("\"", "\\\"")}\"" : value;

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
