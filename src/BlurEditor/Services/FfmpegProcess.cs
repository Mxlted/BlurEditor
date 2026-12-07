using System.Diagnostics;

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
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    /// <summary>
    /// Runs the tool to completion, reading both streams concurrently. Cancellation kills the child, waits for it to
    /// exit (so its files are released) and then surfaces the <see cref="OperationCanceledException"/>.
    /// </summary>
    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(string executable, IEnumerable<string> arguments, CancellationToken token)
    {
        using var process = Process.Start(StartInfo(executable, arguments))
                            ?? throw new InvalidOperationException($"{Path.GetFileName(executable)} could not be started.");
        using var registration = token.Register(() => Kill(process));
        var stdOut = process.StandardOutput.ReadToEndAsync();
        var stdErr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            await WaitForExitQuietlyAsync(process);
            throw;
        }
        return (process.ExitCode, await stdOut, await stdErr);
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
