using System.Globalization;
using System.Text.Json;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfprobeService(FfmpegInstallation installation)
{
    public async Task<VideoMetadata> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The selected video no longer exists.", path);
        var (exitCode, output, error) = await FfmpegProcess.RunAsync(installation.FfprobePath,
            new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path }, cancellationToken);
        if (exitCode != 0)
            throw new InvalidDataException($"FFprobe could not read this video. {FriendlyProbeError(error)}");

        var metadata = ParseMetadata(path, output);
        AppLogger.Info($"Opened video: {metadata.Path}; stream={metadata.VideoStreamIndex}; {metadata.VideoCodec}; {metadata.ResolutionLabel}; {metadata.FrameRateLabel}; rotation={metadata.RotationDegrees}; audio={metadata.AudioLabel}");
        return metadata;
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
            var duration = ParseDouble(GetString(video, "duration"));
            if (duration <= 0 && document.RootElement.TryGetProperty("format", out var format))
                duration = ParseDouble(GetString(format, "duration"));

            var metadata = new VideoMetadata
            {
                Path = Path.GetFullPath(path),
                VideoStreamIndex = video.GetProperty("index").GetInt32(),
                HasMultipleVideoStreams = videoStreams.Length > 1,
                VideoCodec = GetString(video, "codec_name") ?? "unknown",
                HasAudio = hasAudio,
                AudioCodec = hasAudio ? GetString(audio, "codec_name") : null,
                PixelFormat = GetString(video, "pix_fmt") ?? "unknown",
                ColorRange = GetString(video, "color_range"),
                ColorSpace = GetString(video, "color_space"),
                CodedWidth = GetInt(video, "width"),
                CodedHeight = GetInt(video, "height"),
                RotationDegrees = ReadRotation(video),
                SampleAspectRatio = ParseRatio(GetString(video, "sample_aspect_ratio"), 1),
                FrameRate = avgRate > 0 ? avgRate : realRate,
                IsVariableFrameRate = avgRate > 0 && realRate > 0 && Math.Abs(avgRate - realRate) > 0.01,
                Duration = TimeSpan.FromSeconds(Math.Max(0, duration))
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
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
    private static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : 0;

    private static double ParseRatio(string? value, double fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var separator = value.IndexOfAny(['/', ':']);
        var ratio = separator < 0 ? ParseDouble(value) : ParseDouble(value[..separator]) / ParseDouble(value[(separator + 1)..]);
        return double.IsFinite(ratio) && ratio > 0 ? ratio : fallback;
    }

    private static int ReadRotation(JsonElement video)
    {
        if (video.TryGetProperty("side_data_list", out var sideData))
        {
            foreach (var entry in sideData.EnumerateArray())
                if (entry.TryGetProperty("rotation", out var rotation) && rotation.TryGetDouble(out var number))
                    return NormalizeRotation((int)Math.Round(number));
        }
        // Older muxers write a "rotate" tag; it is a string and has been seen as "90.0".
        if (video.TryGetProperty("tags", out var tags) && tags.TryGetProperty("rotate", out var tag) &&
            double.TryParse(tag.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var taggedRotation) &&
            double.IsFinite(taggedRotation))
            return NormalizeRotation((int)Math.Round(taggedRotation));
        return 0;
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
