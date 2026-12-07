using BlurEditor.Models;

namespace BlurEditor.Services;

public static class OutputFilenameService
{
    public static string SuggestedPath(string inputPath, string? directory = null)
    {
        directory ??= Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory;
        return Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(inputPath)}_blurred.mp4");
    }

    public static string UniquePath(string desiredPath) => NumberedPaths(desiredPath).First(path => !Path.Exists(path));

    /// <summary>Publish a finished sibling file. The non-overwriting move also arbitrates simultaneous quick exports.</summary>
    public static string Commit(string stagedPath, string desiredPath, OutputCollisionPolicy policy)
    {
        if (policy != OutputCollisionPolicy.Number)
        {
            File.Move(stagedPath, desiredPath, overwrite: policy == OutputCollisionPolicy.Replace);
            return desiredPath;
        }

        foreach (var candidate in NumberedPaths(desiredPath))
        {
            if (Path.Exists(candidate)) continue;
            try
            {
                File.Move(stagedPath, candidate);
                return candidate;
            }
            catch (IOException) when (Path.Exists(candidate)) { /* Another export claimed this name. */ }
        }
        throw new IOException("No free output filename is available.");
    }

    private static IEnumerable<string> NumberedPaths(string desiredPath)
    {
        yield return desiredPath;
        var directory = Path.GetDirectoryName(desiredPath) ?? Environment.CurrentDirectory;
        var stem = Path.GetFileNameWithoutExtension(desiredPath);
        var extension = Path.GetExtension(desiredPath);
        for (long suffix = 2; suffix < long.MaxValue; suffix++)
            yield return Path.Combine(directory, $"{stem}_{suffix}{extension}");
    }
}
