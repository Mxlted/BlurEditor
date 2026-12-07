using BlurEditor.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlurEditor.Services;

public static class SettingsService
{
    // Enums are written by name; JsonStringEnumConverter still reads the numeric values older settings files contain.
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static string AppDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlurEditor");
    public static string SettingsPath => Path.Combine(AppDataDirectory, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            using var file = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var settings = JsonSerializer.Deserialize<AppSettings>(file, JsonOptions) ?? new AppSettings();
            // Values outside the enum (a removed preset, a hand-edited file) fall back to the defaults.
            var defaults = new AppSettings();
            if (!Enum.IsDefined(settings.DefaultBlurStrength)) settings.DefaultBlurStrength = defaults.DefaultBlurStrength;
            if (!Enum.IsDefined(settings.ExportQuality)) settings.ExportQuality = defaults.ExportQuality;
            if (!Enum.IsDefined(settings.Theme)) settings.Theme = defaults.Theme;
            settings.RecentFiles = (settings.RecentFiles ?? new List<string>())
                .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(AppSettings.MaxRecentFiles)
                .ToList();
            return settings;
        }
        catch (Exception exception)
        {
            AppLogger.Error("Could not load settings", exception);
            return new AppSettings();
        }
    }

    /// <summary>Writes to a temp file and swaps it in, so a crash mid-write can never leave a truncated settings file.</summary>
    public static void Save(AppSettings settings)
    {
        try
        {
            WriteSettings(settings, SettingsPath);
        }
        catch (Exception exception)
        {
            AppLogger.Error("Could not save settings", exception);
        }
    }

    internal static void WriteSettings(AppSettings settings, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        // Windows cannot replace the same destination concurrently, even from two distinct staging files.
        using var writer = new Mutex(false, "BlurEditor.Settings", new NamedWaitHandleOptions { CurrentUserOnly = true });
        try
        {
            if (!writer.WaitOne(TimeSpan.FromSeconds(3))) throw new IOException("Another window is still saving settings.");
        }
        catch (AbandonedMutexException) { /* The previous writer exited. This thread now owns the mutex. */ }

        var stagingPath = path + ".tmp";
        try
        {
            File.WriteAllText(stagingPath, json);
            File.Move(stagingPath, path, overwrite: true);
        }
        catch
        {
            File.Delete(stagingPath);
            throw;
        }
        finally
        {
            writer.ReleaseMutex();
        }
    }
}
