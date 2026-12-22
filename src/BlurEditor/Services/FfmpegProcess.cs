using System.Diagnostics;
using System.Globalization;
using System.Text;
using BlurEditor.Models;

namespace BlurEditor.Services;

/// <summary>
/// Shared plumbing for the ffmpeg/ffprobe child processes: argument lists (always <see cref="ProcessStartInfo.ArgumentList"/>,
/// never a shell string), run-to-completion with kill-on-cancel, and cleanup of files a child may still be holding.
/// </summary>
internal static class FfmpegProcess
{
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DeleteRetryDelay = TimeSpan.FromMilliseconds(200);

    internal static ProcessStartInfo StartInfo(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            // Both tools write UTF-8 whatever the system code page is; file names in error details would be garbled otherwise.
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    /// <summary>
    /// Runs the tool to completion, reading both streams concurrently. Cancellation kills the child, waits for it to
    /// exit (so its files are released) and then surfaces the <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <param name="onProgress">Receives how much output FFmpeg has written; needs <see cref="ReportProgress"/> among the arguments.</param>
    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string executable, IEnumerable<string> arguments, CancellationToken token, Action<TimeSpan>? onProgress = null)
    {
        using var process = Process.Start(StartInfo(executable, arguments))
                            ?? throw new InvalidOperationException($"{Path.GetFileName(executable)} could not be started.");
        using var registration = token.Register(() => Kill(process));
        try
        {
            var stdOut = onProgress is null ? process.StandardOutput.ReadToEndAsync() : ReadProgressAsync(process.StandardOutput, onProgress);
            var stdErr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(token);
            return (process.ExitCode, await stdOut, await stdErr);
        }
        catch
        {
            Kill(process);
            await WaitForExitQuietlyAsync(process);
            throw;
        }
    }

    /// <summary>Arguments that make FFmpeg write its progress to standard output.</summary>
    internal static readonly string[] ReportProgress = ["-progress", "pipe:1", "-nostats"];

    private static async Task<string> ReadProgressAsync(StreamReader output, Action<TimeSpan> onProgress)
    {
        // No token here: killing FFmpeg closes the pipe, which ends the loop.
        while (await output.ReadLineAsync() is { } line)
            if (line.StartsWith("out_time=", StringComparison.Ordinal) &&
                TimeSpan.TryParse(line["out_time=".Length..], CultureInfo.InvariantCulture, out var written))
                onProgress(written);
        return string.Empty;
    }

    internal static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); } catch { }
    }

    /// <summary>Waits a few seconds for a (killed) child to actually exit and release its handles; never throws.</summary>
    internal static async Task WaitForExitQuietlyAsync(Process process)
    {
        try { await process.WaitForExitAsync().WaitAsync(ExitGrace); } catch { }
    }

    /// <summary>
    /// AAC at 96 kbit/s per channel (192 for stereo), less for low sample rates and at most 512. Asking for more is not just
    /// wasteful: FFmpeg's AAC encoder never finishes on some mono recordings when it cannot spend the bits it is given.
    /// </summary>
    internal static string[] EncodeAac(VideoMetadata video)
    {
        var channels = video.AudioChannels > 0 ? video.AudioChannels : 2;
        var perChannel = video.AudioSampleRate > 0 ? Math.Min(96_000, video.AudioSampleRate * 5 / 2) : 96_000;
        return ["-c:a", "aac", "-b:a", $"{Math.Min(512_000, channels * perChannel) / 1000}k"];
    }

    internal static void Add(ICollection<string> destination, params string[] values)
    {
        foreach (var value in values) destination.Add(value);
    }

    /// <summary>Deletes a file, retrying briefly because ffmpeg and MediaElement release handles asynchronously. True once the file is gone.</summary>
    internal static bool TryDelete(string path, int attempts = 5)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (TryDeleteOnce(path)) return true;
            if (attempt >= attempts) return false;
            Thread.Sleep(DeleteRetryDelay);
        }
    }

    /// <summary>Asynchronous twin of <see cref="TryDelete"/> for use on the UI thread's continuations.</summary>
    internal static async Task<bool> TryDeleteAsync(string path, int attempts = 5)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (TryDeleteOnce(path)) return true;
            if (attempt >= attempts) return false;
            await Task.Delay(DeleteRetryDelay);
        }
    }

    private static bool TryDeleteOnce(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
