using System.IO;
using System.IO.Compression;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileSystemServiceArchiveTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(
        Path.GetTempPath(),
        $"MiniExplorer.Tests.{Guid.NewGuid():N}");

    public FileSystemServiceArchiveTests() => Directory.CreateDirectory(_testDirectory);

    [Fact]
    public void CreateZip_AndExtractZip_RoundTripsSingleDirectoryContents()
    {
        var source = Path.Combine(_testDirectory, "Project");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(Path.Combine(source, "Empty"));
        File.WriteAllText(Path.Combine(source, "readme.txt"), "hello");

        var service = new FileSystemService();
        var archivePath = service.CreateZip([source], _testDirectory, "Project");

        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entries = archive.Entries.Select(entry => entry.FullName).ToList();
            Assert.Contains("readme.txt", entries);
            Assert.Contains("Empty/", entries);
            Assert.DoesNotContain("Project/readme.txt", entries);
        }

        var extractionPath = service.ExtractZip(archivePath);

        Assert.Equal(Path.Combine(_testDirectory, "Project (1)"), extractionPath);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(extractionPath, "readme.txt")));
        Assert.True(Directory.Exists(Path.Combine(extractionPath, "Empty")));
    }

    [Fact]
    public void CreateZip_MultipleItemsPreservesTopLevelNamesAndUsesUniqueArchiveName()
    {
        var folder = Path.Combine(_testDirectory, "Folder");
        var file = Path.Combine(_testDirectory, "notes.txt");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "inside.txt"), "inside");
        File.WriteAllText(file, "notes");

        var service = new FileSystemService();
        var firstArchive = service.CreateZip([folder, file], _testDirectory, "Archive");
        var secondArchive = service.CreateZip([folder, file], _testDirectory, "Archive");

        Assert.Equal(Path.Combine(_testDirectory, "Archive.zip"), firstArchive);
        Assert.Equal(Path.Combine(_testDirectory, "Archive (1).zip"), secondArchive);

        using var archive = ZipFile.OpenRead(firstArchive);
        var entries = archive.Entries.Select(entry => entry.FullName).ToList();
        Assert.Contains("Folder/inside.txt", entries);
        Assert.Contains("notes.txt", entries);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }
}
