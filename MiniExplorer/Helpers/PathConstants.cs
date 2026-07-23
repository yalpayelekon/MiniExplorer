using System.IO;

namespace MiniExplorer.Helpers;

public static class PathConstants
{
    public const string ThisPc = "::ThisPC::";

    private static readonly string AppDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MiniExplorer");

    public static string GetAppDataFilePath(string fileName)
    {
        Directory.CreateDirectory(AppDataDirectory);
        return Path.Combine(AppDataDirectory, fileName);
    }
}
