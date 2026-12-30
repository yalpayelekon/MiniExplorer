using System.IO;
using System.Runtime.InteropServices;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class ShellServiceShortcutTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"MiniExplorer.ShortcutTests.{Guid.NewGuid():N}");

    public ShellServiceShortcutTests() => Directory.CreateDirectory(_directory);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateShortcut_PreservesExistingShortcutAndTargetsItem(bool isDirectory)
    {
        var target = Path.Combine(_directory, isDirectory ? "klasör" : "örnek.txt");
        if (isDirectory) Directory.CreateDirectory(target);
        else File.WriteAllText(target, "content");

        var service = new ShellService();
        var first = service.CreateShortcut(target);
        var original = File.ReadAllBytes(first);
        var second = service.CreateShortcut(target);

        Assert.Equal(_directory, Path.GetDirectoryName(first), ignoreCase: true);
        Assert.NotEqual(first, second);
        Assert.Equal(original, File.ReadAllBytes(first));
        Assert.True(File.Exists(second));
        Assert.Equal(_directory, Path.GetDirectoryName(second), ignoreCase: true);

        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        object shortcut = ((dynamic)shell).CreateShortcut(second);
        try
        {
            Assert.Equal(target, (string)((dynamic)shortcut).TargetPath, ignoreCase: true);
            Assert.Equal(isDirectory ? "" : _directory, (string)((dynamic)shortcut).WorkingDirectory, ignoreCase: true);
        }
        finally
        {
            Marshal.ReleaseComObject(shortcut);
            Marshal.ReleaseComObject(shell);
        }
    }

    [Fact]
    public async Task CreateShortcut_WorksOnThreadPool()
    {
        var target = Path.Combine(_directory, "background.txt");
        File.WriteAllText(target, "content");

        var shortcut = await Task.Run(() => new ShellService().CreateShortcut(target));

        Assert.True(File.Exists(shortcut));
    }

    [Fact]
    public void CreateShortcut_MissingTargetFailsWithoutCreatingFile()
    {
        Assert.Throws<FileNotFoundException>(() => new ShellService().CreateShortcut(Path.Combine(_directory, "missing")));
        Assert.Empty(Directory.GetFileSystemEntries(_directory));
    }

    [Fact]
    public void CreateShortcut_PreservesExistingFileWithShortcutName()
    {
        var target = Path.Combine(_directory, "rapor.txt");
        File.WriteAllText(target, "payload");
        var blocker = Path.Combine(_directory, ShortcutFileName("rapor.txt"));
        File.WriteAllText(blocker, "DO-NOT-OVERWRITE");

        var created = new ShellService().CreateShortcut(target);

        Assert.Equal("DO-NOT-OVERWRITE", File.ReadAllText(blocker));
        Assert.Equal(Path.Combine(_directory, ShortcutFileName("rapor.txt", 2)), created);
        Assert.True(File.Exists(created));
    }

    [Fact]
    public void CreateShortcut_SkipsDirectoryWithShortcutName()
    {
        var target = Path.Combine(_directory, "arsiv");
        Directory.CreateDirectory(target);
        var blocker = Path.Combine(_directory, ShortcutFileName("arsiv"));
        Directory.CreateDirectory(blocker);

        var created = new ShellService().CreateShortcut(target);

        Assert.True(Directory.Exists(blocker));
        Assert.Equal(Path.Combine(_directory, ShortcutFileName("arsiv", 2)), created);
        Assert.True(File.Exists(created));
    }

    [Fact]
    public void CreateShortcut_DriveRootFailsWithoutCreatingFile()
    {
        var root = Path.GetPathRoot(_directory)!;
        Assert.Throws<InvalidOperationException>(() => new ShellService().CreateShortcut(root));
    }

    private static string ShortcutFileName(string itemName, int number = 1)
    {
        var baseName = LocalizationService.Get("Shortcut_Name", itemName);
        return number == 1 ? $"{baseName}.lnk" : $"{baseName} ({number}).lnk";
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
