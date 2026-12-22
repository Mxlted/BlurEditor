using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfprobeService(FfmpegInstallation installation)
{
    /// <summary>Beyond this the preview's sound would be noticeably off, and the last moments of the video out of its reach.</summary>
    private static readonly TimeSpan MaximumPlayerDrift = TimeSpan.FromMilliseconds(250);
    /// <summary>How far around an edit point to read packets, in seconds; widened for videos with very few frames.</summary>
    private static readonly double[] FrameSearchMargins = [1, 8, 60];

    public async Task<VideoMetadata> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The selected video no longer exists.", path);
        var (exitCode, output, error) = await FfmpegProcess.RunAsync(installation.FfprobePath,
            new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path }, cancellationToken);
        if (exitCode != 0)
            throw new InvalidDataException($"FFprobe could not read this video. {FriendlyProbeError(error)}");

        var metadata = await FindInnerCropAsync(ApplyEditList(ParseMetadata(path, output)), cancellationToken);
        AppLogger.Info($"Opened video: {metadata.Path}; stream={metadata.VideoStreamIndex}; {metadata.VideoCodec}; {metadata.ResolutionLabel}; {metadata.FrameRateLabel}; rotation={metadata.RotationDegrees}; audio={metadata.AudioLabel}; player offset={metadata.PlayerOffset.TotalMilliseconds:0} ms; needs proxy={metadata.NeedsPreviewProxy}");
        return metadata;
    }

    private static VideoMetadata ApplyEditList(VideoMetadata video)
    {
        if (video.Mp4TrackId == 0) return video;
        try
        {
            using var file = new FileStream(video.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (Mp4EditList.Read(file, video.Mp4TrackId) is not { } edits) return video;
            return video with
            {
                PlayerOffset = video.PlayerOffset + edits.PlayerOffset,
                HasMisleadingPlayback = video.HasMisleadingPlayback || edits.EditCount > 1 || edits.PlayerOffset.Duration() > MaximumPlayerDrift
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error("Could not read the MP4 edit list; the preview may be a few frames off", exception);
            return video;
        }
    }

    /// <summary>
    /// HEVC can cut off edges inside the stream. On the right and at the bottom that is mostly filling, which the stage can handle (see
    /// <see cref="PlayerPicture"/>). A cut on the left or at the top moves the whole picture, because Windows' player then starts with the
    /// first column and row, and the size that it reports is the same either way. FFprobe names the sides once it has decoded a frame,
    /// since version 6.1. No answer counts as such a cut.
    /// </summary>
    private async Task<VideoMetadata> FindInnerCropAsync(VideoMetadata video, CancellationToken cancellationToken)
    {
        var isWhole = video.FilledWidth == video.CodedWidth && video.FilledHeight == video.CodedHeight;
        if (video.VideoCodec != "hevc" || isWhole || video.NeedsPreviewProxy) return video;
        var (exitCode, output, error) = await FfmpegProcess.RunAsync(installation.FfprobePath, new[]
        {
            "-v", "error", "-apply_cropping", "0", "-select_streams", video.VideoStreamIndex.ToString(CultureInfo.InvariantCulture),
            "-read_intervals", "%+#1", "-show_entries", "frame=crop_left,crop_top", "-of", "default=noprint_wrappers=1", video.Path
        }, cancellationToken);
        if (StartsInCorner(output)) return video;
        AppLogger.Info($"The stream cuts off its left or top edge, or FFprobe cannot tell (exit code {exitCode}): {output.Trim()} {error.Trim()}");
        return video with { IsCropped = true };
    }

    /// <summary>Whether FFprobe's <c>crop_left</c> and <c>crop_top</c> lines say that nothing is cut off on these sides.</summary>
    internal static bool StartsInCorner(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.TrimEntries);
        return lines.Contains("crop_left=0") && lines.Contains("crop_top=0");
    }

    /// <summary>
    /// Finds the frame on screen at each edit point. Edit points FFprobe cannot answer are left out;
    /// <see cref="FrameTiming"/> then falls back to the average frame length.
    /// </summary>
    public async Task<IReadOnlyDictionary<TimeSpan, FrameOnScreen>> FindFramesAsync(
        VideoMetadata video, IEnumerable<TimeSpan> times, CancellationToken cancellationToken)
    {
        var found = new ConcurrentDictionary<TimeSpan, FrameOnScreen>();
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(times.Distinct(), options, async (time, token) =>
        {
            if (await FindFrameAsync(video, time, token) is { } frame) found[time] = frame;
        });
        return found;
    }

    private async Task<FrameOnScreen?> FindFrameAsync(VideoMetadata video, TimeSpan time, CancellationToken token)
    {
        var at = (time + video.StartTime).TotalSeconds;
        FrameOnScreen? frame = null;
        foreach (var margin in FrameSearchMargins)
        {
            var from = time.TotalSeconds > margin ? Number(at - margin) : string.Empty;
            var (exitCode, output, error) = await FfmpegProcess.RunAsync(installation.FfprobePath, new[]
            {
                "-v", "error", "-select_streams", video.VideoStreamIndex.ToString(CultureInfo.InvariantCulture),
                "-read_intervals", $"{from}%{Number(at + margin)}",
                "-show_entries", "packet=pts_time,dts_time,flags", "-of", "csv=p=0", video.Path
            }, token);
            if (exitCode != 0)
            {
                AppLogger.Error($"FFprobe could not list the frames around {time}: {error.Trim()}");
                return null;
            }
            (frame, var settled) = ParseFrame(output, time, video.StartTime);
            if (settled) break;
            // Not found yet: the frame may have started before the part just read, or be decoded much later than its time suggests.
        }
        return frame;

        static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Finds the frame on screen at <paramref name="time"/> in FFprobe's <c>pts_time,dts_time,flags</c> lines, whose times
    /// still include <paramref name="startTime"/>. Packets come in decode order, so the answer is only settled once decoding
    /// has moved past that time. AVI often leaves out display times; guessing from the rest could name an earlier, already
    /// removed frame, so there is no answer then.
    /// </summary>
    internal static (FrameOnScreen? Frame, bool Settled) ParseFrame(string output, TimeSpan time, TimeSpan startTime)
    {
        var early = time + FrameTiming.Rounding;
        var late = early + FrameTiming.PreviewLead;
        TimeSpan? earliest = null, latest = null;
        var passed = false;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(',');
            if (fields.Length < 3 || ParseTime(fields[0]) is not { } shown) return (null, true);
            passed |= (ParseTime(fields[1]) ?? shown) > late;
            if (fields[2].Contains('D')) continue;   // hidden by an edit list: decoded but never shown
            if (shown <= early && !(shown < earliest)) earliest = shown;
            if (shown <= late && !(shown < latest)) latest = shown;
        }
        return earliest is { } first && latest is { } last ? (new FrameOnScreen(first, last), passed) : (null, false);

        TimeSpan? ParseTime(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds) - startTime : null;
    }

    internal static VideoMetadata ParseMetadata(string path, string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("ffprobe returned no streams.");
            var videoStreams = streams.EnumerateArray().Where(stream => GetString(stream, "codec_type") == "video").ToArray();
            var video = videoStreams.FirstOrDefault(stream =>
                !HasDisposition(stream, "attached_pic") && !HasDisposition(stream, "timed_thumbnails") && !HasDisposition(stream, "still_image"));
            if (video.ValueKind == JsonValueKind.Undefined)
                throw new InvalidDataException("The selected file does not contain a playable video stream.");
            var audio = streams.EnumerateArray().FirstOrDefault(stream => GetString(stream, "codec_type") == "audio");
            var hasAudio = audio.ValueKind != JsonValueKind.Undefined;
            var avgRate = ParseRatio(GetString(video, "avg_frame_rate"), 0);
            var realRate = ParseRatio(GetString(video, "r_frame_rate"), 0);
            var hasFormat = document.RootElement.TryGetProperty("format", out var format);
            var container = hasFormat ? GetString(format, "format_name") ?? string.Empty : string.Empty;
            var start = hasFormat ? ParseDouble(GetString(format, "start_time")) : 0;
            var videoStart = GetString(video, "start_time") is { } first ? ParseDouble(first) : start;
            // For these FFmpeg counts from the first stream it actually uses, so subtitles or a second sound track must not matter.
            if (container is "mpegts" or "mpeg")
                start = hasAudio && GetString(audio, "start_time") is { } sound ? Math.Min(videoStart, ParseDouble(sound)) : videoStart;
            var delay = Math.Max(0, videoStart - start);
            var duration = ParseDouble(GetString(video, "duration"));
            if (duration > 0) duration += delay;   // the stream's own length does not include a late start
            else if (hasFormat) duration = ParseDouble(GetString(format, "duration"));
            var cropping = SideData(video).FirstOrDefault(entry => GetString(entry, "side_data_type") == "Frame Cropping");
            var cutWidth = GetInt(cropping, "crop_left") + GetInt(cropping, "crop_right");
            var cutHeight = GetInt(cropping, "crop_top") + GetInt(cropping, "crop_bottom");

            var metadata = new VideoMetadata
            {
                Path = Path.GetFullPath(path),
                VideoStreamIndex = video.GetProperty("index").GetInt32(),
                HasMultipleVideoStreams = videoStreams.Length > 1,
                VideoCodec = GetString(video, "codec_name") ?? "unknown",
                HasAudio = hasAudio,
                AudioCodec = hasAudio ? GetString(audio, "codec_name") : null,
                AudioChannels = hasAudio ? GetInt(audio, "channels") : 0,
                AudioSampleRate = hasAudio ? (int)ParseDouble(GetString(audio, "sample_rate")) : 0,
                PixelFormat = GetString(video, "pix_fmt") ?? "unknown",
                ColorRange = GetString(video, "color_range"),
                ColorSpace = GetString(video, "color_space"),
                CodedWidth = GetInt(video, "width") - cutWidth,
                CodedHeight = GetInt(video, "height") - cutHeight,
                FilledWidth = GetInt(video, "coded_width"),
                FilledHeight = GetInt(video, "coded_height"),
                IsCropped = cutWidth + cutHeight > 0,
                RotationDegrees = ReadRotation(video),
                IsMirrored = IsMirrored(video),
                SampleAspectRatio = ParseRatio(GetString(video, "sample_aspect_ratio"), 1),
                FrameRate = avgRate > 0 ? avgRate : realRate,
                IsVariableFrameRate = avgRate > 0 && realRate > 0 && Math.Abs(avgRate - realRate) > 0.01,
                Duration = TimeSpan.FromSeconds(Math.Max(0, duration)),
                StartTime = TimeSpan.FromSeconds(start),
                VideoDelay = TimeSpan.FromSeconds(delay),
                PlayerOffset = TimeSpan.FromSeconds(start),
                // Measured with numbered frames: the player runs one to three frames ahead in WMV, depending on who wrote the file,
                // and AVI cannot say when reordered frames are due, so there it guesses differently from FFmpeg.
                HasMisleadingPlayback = container == "asf" || container == "avi" && GetInt(video, "has_b_frames") > 0,
                Container = container,
                Mp4TrackId = container.Contains("mp4", StringComparison.Ordinal) ? ParseTrackId(GetString(video, "id")) : 0
            };
            if (metadata.CodedWidth <= 0 || metadata.CodedHeight <= 0 || metadata.Duration <= TimeSpan.Zero)
                throw new InvalidDataException("The video has invalid dimensions or duration.");
            return metadata;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("ffprobe returned unreadable metadata.", exception);
        }
    }

    private static bool HasDisposition(JsonElement stream, string name) =>
        stream.TryGetProperty("disposition", out var disposition) &&
        GetInt(disposition, name) == 1;
    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : null;
    private static int GetInt(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
    private static IEnumerable<JsonElement> SideData(JsonElement stream) =>
        stream.TryGetProperty("side_data_list", out var entries) ? entries.EnumerateArray() : [];
    private static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : 0;

    /// <summary>FFprobe reports MP4 track IDs in hexadecimal ("0x1").</summary>
    private static uint ParseTrackId(string? value) =>
        value?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true &&
        uint.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static double ParseRatio(string? value, double fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var separator = value.IndexOfAny(['/', ':']);
        var ratio = separator < 0 ? ParseDouble(value) : ParseDouble(value[..separator]) / ParseDouble(value[(separator + 1)..]);
        return double.IsFinite(ratio) && ratio > 0 ? ratio : fallback;
    }

    /// <summary>Only the display matrix counts: FFmpeg turns the picture by that and ignores a "rotate" tag.</summary>
    private static int ReadRotation(JsonElement video)
    {
        foreach (var entry in SideData(video))
            if (entry.TryGetProperty("rotation", out var rotation) && rotation.TryGetDouble(out var number))
                return NormalizeRotation((int)Math.Round(number));
        return 0;
    }

    /// <summary>A display matrix with a negative determinant turns the picture over; FFprobe's rotation angle does not show it.</summary>
    private static bool IsMirrored(JsonElement video)
    {
        foreach (var entry in SideData(video))
        {
            if (GetString(entry, "displaymatrix") is not { } text) continue;
            var rows = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(row => row[(row.IndexOf(':') + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ParseDouble).ToArray()).ToArray();
            return rows.Length >= 2 && rows[0].Length >= 2 && rows[1].Length >= 2 && rows[0][0] * rows[1][1] - rows[0][1] * rows[1][0] < 0;
        }
        return false;
    }

    private static int NormalizeRotation(int value)
    {
        value %= 360;
        if (value > 180) value -= 360;
        if (value <= -180) value += 360;
        return value;
    }

    private static string FriendlyProbeError(string details)
    {
        if (details.Contains("Invalid data", StringComparison.OrdinalIgnoreCase)) return "The file may be corrupt or not a supported media file.";
        if (details.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) return "Access to the file was denied.";
        return "Open Show Details for the ffprobe diagnostic output.";
    }
}
