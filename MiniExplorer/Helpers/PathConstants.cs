using System.IO;

namespace MiniExplorer.Helpers;

public static class PathConstants
{
    public const string ThisPc = "::ThisPC::";
    public const string RecycleBin = "::RecycleBin::";

    public static bool IsVirtualPath(string? path) =>
        path == ThisPc || path == RecycleBin;

    public static bool IsRecycleBinBackingPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsVirtualPath(path))
        {
            return false;
        }

        return path.Contains($"{Path.DirectorySeparatorChar}$Recycle.Bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.Contains($"{Path.AltDirectorySeparatorChar}$Recycle.Bin{Path.AltDirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith($"{Path.DirectorySeparatorChar}$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith($"{Path.AltDirectorySeparatorChar}$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "$Recycle.Bin", StringComparison.OrdinalIgnoreCase);
    }
}
