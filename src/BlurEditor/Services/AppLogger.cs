using System.Text;

namespace BlurEditor.Services;

public static class AppLogger
{
    private static readonly object Gate = new();
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    public static string LogDirectory => Path.Combine(SettingsService.AppDataDirectory, "Logs");
    public static string LogPath => Path.Combine(LogDirectory, "BlurEditor.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 2 * 1024 * 1024)
                {
                    File.Copy(LogPath, Path.Combine(LogDirectory, "BlurEditor.previous.log"), true);
                    File.WriteAllText(LogPath, string.Empty);
                }
                // FileShare.ReadWrite: a second BlurEditor instance (or a tail viewer) must not be locked out of the log.
                using var stream = new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream, Utf8NoBom);
                writer.Write($"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take down the editor.
        }
    }
}
