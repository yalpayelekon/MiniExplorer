using System.IO;
using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileSystemServiceTransferTests : IDisposable
{
    private readonly string _testDirectory = Directory.CreateTempSubdirectory("MiniExplorer.TransferTests.").FullName;
    private readonly FileSystemService _service = new();

    [Fact]
    public void MoveDirectory_OnSameVolume_PreservesFolderMetadata()
    {
        var source = CreateDirectory("Project");
        var destination = CreateDirectory("Destination");
        WriteReadOnlyFile(source, "objects/pack", "existing object");
        Directory.SetCreationTimeUtc(source, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var creationTime = Directory.GetCreationTimeUtc(source);

        _service.CopyItems([source], destination, move: true);

        var moved = Path.Combine(destination, "Project");
        Assert.False(Directory.Exists(source));
        Assert.Equal(creationTime, Directory.GetCreationTimeUtc(moved));
        var movedFile = new FileInfo(Path.Combine(moved, "objects", "pack"));
        Assert.True(movedFile.IsReadOnly);
        Assert.Equal("existing object", File.ReadAllText(movedFile.FullName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplaceDirectory_CleansUpReadOnlyFilesInPreviousDestination(bool move)
    {
        var source = CreateDirectory("Project");
        var destination = CreateDirectory("Destination");
        var previous = CreateDirectory("Destination/Project");
        WriteReadOnlyFile(previous, ".git/objects/old", "old object");
        WriteReadOnlyFile(source, ".git/objects/current", "new object");

        _service.CopyItems([source], destination, move, _ => FileConflictAction.Replace);

        Assert.Equal(!move, Directory.Exists(source));
        Assert.False(File.Exists(Path.Combine(previous, ".git", "objects", "old")));
        var installed = new FileInfo(Path.Combine(previous, ".git", "objects", "current"));
        Assert.True(installed.IsReadOnly);
        Assert.Equal("new object", File.ReadAllText(installed.FullName));
        Assert.Single(Directory.GetFileSystemEntries(destination));
    }

    [Fact]
    public void ReplaceDirectory_CopyFailurePreservesPreviousDestination()
    {
        var source = CreateDirectory("Project");
        var destination = CreateDirectory("Destination");
        var previous = CreateDirectory("Destination/Project");
        WriteReadOnlyFile(previous, ".git/objects/old", "old object");
        WriteReadOnlyFile(source, "copied-first.txt", "read-only partial copy");
        var lockedPath = Path.Combine(CreateDirectory("Project/Child"), "locked.txt");
        File.WriteAllText(lockedPath, "pending");
        using var lockedFile = File.Open(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.ThrowsAny<IOException>(() =>
            _service.CopyItems([source], destination, move: false, _ => FileConflictAction.Replace));

        var oldFile = new FileInfo(Path.Combine(previous, ".git", "objects", "old"));
        Assert.True(oldFile.IsReadOnly);
        Assert.Equal("old object", File.ReadAllText(oldFile.FullName));
        Assert.True(File.Exists(lockedPath));
        Assert.Single(Directory.GetFileSystemEntries(destination));
    }

    [Fact]
    public void ReplaceDirectory_RejectsReplacingAnAncestorOfTheSource()
    {
        var source = CreateDirectory("Project/subfolder/Project");
        var sourceFile = Path.Combine(source, "important.txt");
        File.WriteAllText(sourceFile, "do not replace");

        Assert.Throws<InvalidOperationException>(() =>
            _service.CopyItems([source], _testDirectory, move: true, _ => FileConflictAction.Replace));

        Assert.Equal("do not replace", File.ReadAllText(sourceFile));
    }

    private string CreateDirectory(string relativePath) =>
        Directory.CreateDirectory(Path.Combine(_testDirectory, relativePath)).FullName;

    private static void WriteReadOnlyFile(string directory, string relativePath, string content)
    {
        var path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        new FileInfo(path).IsReadOnly = true;
    }

    public void Dispose()
    {
        foreach (var file in new DirectoryInfo(_testDirectory).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if (file.IsReadOnly)
            {
                file.IsReadOnly = false;
            }
        }

        Directory.Delete(_testDirectory, recursive: true);
    }
}
