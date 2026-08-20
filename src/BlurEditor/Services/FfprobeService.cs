using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using BlurEditor.Models;

namespace BlurEditor.Services;

public sealed class FfprobeService(FfmpegInstallation installation)
{
    public async Task<VideoMetadata> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("The selected video no longer exists.", path);
        var start = new ProcessStartInfo(installation.FfprobePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffprobe could not be started.");
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0)
            throw new InvalidDataException($"FFprobe could not read this video. {FriendlyProbeError(error)}");

        try
        {
            using var document = JsonDocument.Parse(output);
            var streams = document.RootElement.GetProperty("streams");
            var video = streams.EnumerateArray().FirstOrDefault(IsVideo);
            if (video.ValueKind == JsonValueKind.Undefined)
                throw new InvalidDataException("The selected file does not contain a video stream.");
            var audio = streams.EnumerateArray().FirstOrDefault(IsAudio);
            var avgRate = ParseRate(GetString(video, "avg_frame_rate"));
            var realRate = ParseRate(GetString(video, "r_frame_rate"));
            var duration = ParseDouble(GetString(video, "duration"));
            if (duration <= 0 && document.RootElement.TryGetProperty("format", out var format))
                duration = ParseDouble(GetString(format, "duration"));

            var metadata = new VideoMetadata
            {
                Path = Path.GetFullPath(path),
                VideoCodec = GetString(video, "codec_name") ?? "unknown",
                AudioCodec = audio.ValueKind == JsonValueKind.Undefined ? null : GetString(audio, "codec_name"),
                PixelFormat = GetString(video, "pix_fmt") ?? "unknown",
                CodedWidth = GetInt(video, "width"),
                CodedHeight = GetInt(video, "height"),
                RotationDegrees = ReadRotation(video),
                SampleAspectRatio = ParseRatio(GetString(video, "sample_aspect_ratio")),
                FrameRate = avgRate > 0 ? avgRate : realRate,
                IsVariableFrameRate = avgRate > 0 && realRate > 0 && Math.Abs(avgRate - realRate) > 0.01,
                Duration = TimeSpan.FromSeconds(Math.Max(0, duration))
            };
            if (metadata.CodedWidth <= 0 || metadata.CodedHeight <= 0 || metadata.Duration <= TimeSpan.Zero)
                throw new InvalidDataException("The video has invalid dimensions or duration.");
            AppLogger.Info($"Opened video: {metadata.Path}; {metadata.VideoCodec}; {metadata.ResolutionLabel}; {metadata.FrameRateLabel}; rotation={metadata.RotationDegrees}; audio={metadata.AudioCodec ?? "none"}");
            return metadata;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("ffprobe returned unreadable metadata.", exception);
        }
    }

    private static bool IsVideo(JsonElement stream) => GetString(stream, "codec_type") == "video";
    private static bool IsAudio(JsonElement stream) => GetString(stream, "codec_type") == "audio";
    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : null;
    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;
    private static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
    private static double ParseRate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "N/A" or "0:1" or "0/0") return 0;
        var separator = value.Contains('/') ? '/' : ':';
        var parts = value.Split(separator);
        return parts.Length == 2 && ParseDouble(parts[1]) != 0
            ? ParseDouble(parts[0]) / ParseDouble(parts[1])
            : ParseDouble(value);
    }

    private static double ParseRatio(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "N/A" or "0:1" or "0/0") return 1;
        var separator = value.Contains('/') ? '/' : ':';
        var parts = value.Split(separator);
        if (parts.Length == 2 && ParseDouble(parts[1]) != 0) return ParseDouble(parts[0]) / ParseDouble(parts[1]);
        return ParseDouble(value);
    }

    private static int ReadRotation(JsonElement video)
    {
        if (video.TryGetProperty("side_data_list", out var sideData))
        {
            foreach (var entry in sideData.EnumerateArray())
                if (entry.TryGetProperty("rotation", out var rotation) && rotation.TryGetDouble(out var number))
                    return NormalizeRotation((int)Math.Round(number));
        }
        if (video.TryGetProperty("tags", out var tags) && tags.TryGetProperty("rotate", out var tag) &&
            int.TryParse(tag.ToString(), out var taggedRotation))
            return NormalizeRotation(taggedRotation);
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
