using System.Diagnostics;
using System.Globalization;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class VideoExporter(
    FfmpegInstallation installation,
    IVideoEncoder encoder,
    FfmpegFilterGraphBuilder filterBuilder)
{
    /// <summary>Characters that make a displayed argument ambiguous in a shell, so it gets quoted like whitespace does.</summary>
    private const string ShellSensitive = ";'[]()&|<>^";
    /// <summary>When a kept part starts far into the video, reading begins this long before it: well clear of keyframes and audio priming.</summary>
    private static readonly TimeSpan SeekLead = TimeSpan.FromSeconds(10);

    public async Task<ExportResult> ExportAsync(
        ExportRequest request,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        string? stagedPath = null;
        string? command = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateRequest(request);
            var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(request.OutputPath))!;
            Directory.CreateDirectory(outputDirectory);
            CheckFreeSpace(outputDirectory);
            var timing = await MeasureFramesAsync(request, cancellationToken);

            // Keep the extension for format detection. Only a file we exclusively created is eligible for cleanup.
            var candidate = Path.Combine(outputDirectory, $".blureditor-{Guid.NewGuid():N}.partial{Path.GetExtension(request.OutputPath)}");
            using (new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            stagedPath = candidate;
            var arguments = BuildArguments(request with { OutputPath = stagedPath }, timing);
            command = FormatCommand(installation.FfmpegPath, arguments);
            AppLogger.Info($"FFmpeg export command: {command}");

            var stopwatch = Stopwatch.StartNew();
            var length = request.OutputDuration;
            var (exitCode, _, errors) = await FfmpegProcess.RunAsync(installation.FfmpegPath, arguments, cancellationToken, written =>
                progress?.Report(new ExportProgress(length > TimeSpan.Zero ? Math.Clamp(written / length, 0, 1) : 0, written, stopwatch.Elapsed)));
            cancellationToken.ThrowIfCancellationRequested();
            if (exitCode != 0)
            {
                AppLogger.Error($"Export failed ({exitCode}): {errors}");
                return ExportResult.Failed(FriendlyExportError(errors, exitCode), errors) with { Command = command };
            }
            if (new FileInfo(stagedPath).Length == 0)
                return ExportResult.Failed("FFmpeg produced an empty video.", errors) with { Command = command };

            var finalPath = OutputFilenameService.Commit(stagedPath, request.OutputPath, request.CollisionPolicy);
            stagedPath = null;
            progress?.Report(new ExportProgress(1, length, stopwatch.Elapsed));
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
            if (stagedPath is not null && !await FfmpegProcess.TryDeleteAsync(stagedPath))
                AppLogger.Error($"Could not remove incomplete output: {stagedPath}");
        }
    }

    /// <param name="timing">Frame starts measured in the source; without them the average frame length is assumed.</param>
    public IReadOnlyList<string> BuildArguments(ExportRequest request, FrameTiming? timing = null)
    {
        var video = request.Metadata;
        timing ??= new FrameTiming(video.FrameDuration);
        // When trim/cut is active the audio goes through filters too, which forces a re-encode (AAC).
        var cutAudio = request.IsCut && !request.RemoveAudio && video.HasAudio;
        var skipped = SkippedLead(request, timing);
        // MPEG-TS/PS: FFmpeg counts from the first stream it uses, which is the picture once the sound is left out.
        var origin = request.RemoveAudio && !video.SeeksExactly ? video.VideoDelay : skipped;
        var graph = filterBuilder.Build(video, request.Regions, request.KeptRanges, timing, origin);
        if (cutAudio) graph += ";" + filterBuilder.BuildAudio(video, request.KeptRanges!, timing, origin);
        var arguments = new List<string> { "-hide_banner", "-nostdin", "-y" };
        if (skipped > TimeSpan.Zero) Add(arguments, "-ss", skipped.TotalSeconds.ToString("0", CultureInfo.InvariantCulture));
        Add(arguments, "-i", request.InputPath, "-filter_complex", graph, "-map", "[vout]");
        if (cutAudio) Add(arguments, "-map", "[aout]");
        else if (!request.RemoveAudio) Add(arguments, "-map", "0:a:0?");
        encoder.AddArguments(arguments, request.Quality, video);
        // The default is one tick per frame, which would shift (or drop) the unevenly spaced frames of screen and phone recordings
        // and of cuts inside a frame. This one is fine enough for those, and exact for every common frame rate.
        if (video.IsVariableFrameRate || request.IsCut) Add(arguments, "-enc_time_base:v", "1:120000");
        Add(arguments, "-tag:v", "hvc1");   // QuickTime/iOS only recognise HEVC in MP4 under the hvc1 tag

        if (request.RemoveAudio)
            Add(arguments, "-an");
        else if (video.HasAudio)
        {
            if (!cutAudio && CanCopyAudioToMp4(video.AudioCodec))
                Add(arguments, "-c:a", "copy");
            else
                Add(arguments, FfmpegProcess.EncodeAac(video));
        }
        if (request.OmitSourceMetadata)
            Add(arguments, "-map_metadata", "-1", "-map_metadata:s", "-1");
        else
            Add(arguments, "-map_metadata", "0");
        // Chapters keep their source times, so after a trim or cut they would point at the wrong places or past the end.
        if (request.OmitSourceMetadata || request.IsCut) Add(arguments, "-map_chapters", "-1");
        Add(arguments, "-metadata:s:v:0", "rotate=0", "-movflags", "+faststart");
        Add(arguments, FfmpegProcess.ReportProgress);
        Add(arguments, request.OutputPath);
        return arguments;
    }

    public static string FormatCommand(string executable, IEnumerable<string> arguments) =>
        string.Join(' ', new[] { QuoteForDisplay(executable) }.Concat(arguments.Select(QuoteForDisplay)));

    /// <summary>Looks up the frames on screen where masks start and cuts fall, so the export treats them as the preview showed them.</summary>
    private async Task<FrameTiming> MeasureFramesAsync(ExportRequest request, CancellationToken token)
    {
        var video = request.Metadata;
        var maskStarts = request.Regions
            .Where(region => region.Enabled && region.TimingMode == MaskTimingMode.CustomRange)
            .Select(region => region.Start);
        var cuts = request.IsCut ? request.KeptRanges!.SelectMany(range => new[] { range.Start, range.End }) : [];
        var inside = maskStarts.Concat(cuts)
            .Where(time => time > TimeSpan.Zero && time < video.Duration);
        return new FrameTiming(video.FrameDuration, await new FfprobeService(installation).FindFramesAsync(video, inside, token));
    }

    /// <summary>
    /// How much of the source FFmpeg can skip without reading it, in whole seconds. Otherwise everything before the first kept
    /// part is decoded only to be thrown away, and a clip from the end of a long recording takes as long as all of it.
    /// </summary>
    private static TimeSpan SkippedLead(ExportRequest request, FrameTiming timing)
    {
        if (!request.IsCut || request.KeptRanges!.Count == 0 || !request.Metadata.HasSeekIndex) return TimeSpan.Zero;
        var firstFrame = timing.Align(request.KeptRanges, request.Metadata.Duration)[0].FirstFrame;
        return firstFrame < SeekLead * 2 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Floor((firstFrame - SeekLead).TotalSeconds));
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

    internal static string FriendlyExportError(string details, int exitCode)
    {
        if (details.Contains("No space left", StringComparison.OrdinalIgnoreCase)) return "The output drive ran out of free space.";
        if (details.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) return "FFmpeg could not write to the selected output location.";
        // Before the generic checks: NVENC follows both of these with "No capable devices found" or "Invalid argument".
        if (details.Contains("less than the minimum supported", StringComparison.OrdinalIgnoreCase))
            return "This video's picture is smaller than the NVIDIA HEVC encoder supports.";
        if (details.Contains("Width ", StringComparison.Ordinal) && details.Contains(" exceeds ", StringComparison.Ordinal) ||
            details.Contains("Height ", StringComparison.Ordinal) && details.Contains(" exceeds ", StringComparison.Ordinal))
            return "This video's picture is larger than the NVIDIA HEVC encoder supports.";
        if (details.Contains("No capable devices", StringComparison.OrdinalIgnoreCase) || details.Contains("nvcuda", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA HEVC encoding could not initialize. Check the GPU and NVIDIA driver.";
        if (details.Contains("Invalid argument", StringComparison.OrdinalIgnoreCase)) return "FFmpeg rejected an export option or video property.";
        return $"FFmpeg stopped unexpectedly (exit code {exitCode}). Open Show Details for diagnostics.";
    }
}
