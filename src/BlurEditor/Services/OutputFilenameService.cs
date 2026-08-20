namespace BlurEditor.Services;

public static class OutputFilenameService
{
    public static string SuggestedPath(string inputPath, string? directory = null)
    {
        directory ??= Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory;
        return Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(inputPath)}_blurred.mp4");
    }

    public static string UniquePath(string desiredPath)
    {
        if (!File.Exists(desiredPath)) return desiredPath;
        var directory = Path.GetDirectoryName(desiredPath) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(desiredPath);
        var extension = Path.GetExtension(desiredPath);
        var suffix = 2;
        string candidate;
        do candidate = Path.Combine(directory, $"{stem}_{suffix++}{extension}");
        while (File.Exists(candidate));
        return candidate;
    }
}
