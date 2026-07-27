using System.IO;
using MiniExplorer.Helpers;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileDragDropHelperTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(
        Path.GetTempPath(),
        $"MiniExplorer.DragDropTests.{Guid.NewGuid():N}");

    public FileDragDropHelperTests() => Directory.CreateDirectory(_testDirectory);

    [Fact]
    public void CanMoveToFolder_AcceptsExistingItemsAndRejectsRecursiveMoves()
    {
        var sourceFile = Path.Combine(_testDirectory, "notes.txt");
        var sourceFolder = Path.Combine(_testDirectory, "Project");
        var destination = Path.Combine(_testDirectory, "Destination");
        var childFolder = Path.Combine(sourceFolder, "Child");
        File.WriteAllText(sourceFile, "notes");
        Directory.CreateDirectory(destination);
        Directory.CreateDirectory(childFolder);

        Assert.True(FileDragDropHelper.CanMoveToFolder([sourceFile, sourceFolder], destination));
        Assert.False(FileDragDropHelper.CanMoveToFolder([sourceFolder], sourceFolder));
        Assert.False(FileDragDropHelper.CanMoveToFolder([sourceFolder], childFolder));
        Assert.False(FileDragDropHelper.CanMoveToFolder(
            [Path.Combine(_testDirectory, "missing.txt")],
            destination));
    }

    [Fact]
    public void CopyItems_WithMove_MovesMultipleItemsIntoFolder()
    {
        var sourceFile = Path.Combine(_testDirectory, "notes.txt");
        var sourceFolder = Path.Combine(_testDirectory, "Project");
        var destination = Path.Combine(_testDirectory, "Destination");
        File.WriteAllText(sourceFile, "notes");
        Directory.CreateDirectory(sourceFolder);
        File.WriteAllText(Path.Combine(sourceFolder, "readme.txt"), "readme");
        Directory.CreateDirectory(destination);

        new FileSystemService().CopyItems([sourceFile, sourceFolder], destination, move: true);

        Assert.False(File.Exists(sourceFile));
        Assert.False(Directory.Exists(sourceFolder));
        Assert.Equal("notes", File.ReadAllText(Path.Combine(destination, "notes.txt")));
        Assert.Equal("readme", File.ReadAllText(Path.Combine(destination, "Project", "readme.txt")));
    }

    [Fact]
    public void DeletePermanently_RemovesFilesAndDirectories()
    {
        var sourceFile = Path.Combine(_testDirectory, "notes.txt");
        var sourceFolder = Path.Combine(_testDirectory, "Project");
        File.WriteAllText(sourceFile, "notes");
        Directory.CreateDirectory(sourceFolder);
        File.WriteAllText(Path.Combine(sourceFolder, "readme.txt"), "readme");

        new FileSystemService().DeletePermanently([sourceFile, sourceFolder]);

        Assert.False(File.Exists(sourceFile));
        Assert.False(Directory.Exists(sourceFolder));
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }
}
