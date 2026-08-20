using System.Text;

namespace BlurEditor.Services;

public static class AppLogger
{
    private static readonly object Gate = new();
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
                File.AppendAllText(LogPath,
                    $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never take down the editor.
        }
    }
}
