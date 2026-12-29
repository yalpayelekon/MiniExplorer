using System.IO;

namespace MiniExplorer.Helpers;

public static class FilePathHelper
{
    public static bool IsExtensionlessFile(string path) =>
        string.IsNullOrEmpty(Path.GetExtension(path));

    public static bool IsJsonFile(string path) =>
        Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    public static bool HasParentDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var trimmed = Path.TrimEndingDirectorySeparator(path);
            return !string.IsNullOrEmpty(Path.GetDirectoryName(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static string NormalizeDirectoryPath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsDirectChildPath(string parentDirectory, string candidatePath)
    {
        var parent = NormalizeDirectoryPath(parentDirectory);
        var candidate = Path.GetFullPath(candidatePath);
        var candidateParent = Path.GetDirectoryName(candidate);
        return candidateParent is not null &&
               string.Equals(parent, NormalizeDirectoryPath(candidateParent), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInsideDirectory(string candidatePath, string directoryPath)
    {
        var directory = NormalizeDirectoryPath(directoryPath);
        var candidate = NormalizeDirectoryPath(candidatePath);

        if (string.Equals(directory, candidate, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var relative = Path.GetRelativePath(directory, candidate);
        return relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
