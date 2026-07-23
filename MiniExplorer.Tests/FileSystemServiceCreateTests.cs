using System.IO;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileSystemServiceCreateTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(
        Path.GetTempPath(),
        $"MiniExplorer.CreateTests.{Guid.NewGuid():N}");

    public FileSystemServiceCreateTests() => Directory.CreateDirectory(_testDirectory);

    [Fact]
    public void CreateFile_CreatesEmptyFile()
    {
        var service = new FileSystemService();

        var path = service.CreateFile(_testDirectory, "notes.txt");

        Assert.Equal(Path.Combine(_testDirectory, "notes.txt"), path);
        Assert.True(File.Exists(path));
        Assert.Equal(0, new FileInfo(path).Length);
    }

    [Fact]
    public void CreateFolder_CreatesDirectory()
    {
        var service = new FileSystemService();

        var path = service.CreateFolder(_testDirectory, "Documents");

        Assert.Equal(Path.Combine(_testDirectory, "Documents"), path);
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public void CreateItem_RejectsExistingNameAndPathsOutsideTargetDirectory()
    {
        var service = new FileSystemService();
        File.WriteAllText(Path.Combine(_testDirectory, "existing.txt"), "content");

        Assert.Throws<IOException>(() => service.CreateFile(_testDirectory, "existing.txt"));
        Assert.Equal("content", File.ReadAllText(Path.Combine(_testDirectory, "existing.txt")));
        Assert.Throws<InvalidOperationException>(() => service.CreateFolder(_testDirectory, @"..\Outside"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }
}
