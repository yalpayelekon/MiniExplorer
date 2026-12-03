using System.IO;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileSystemServiceDirectorySizeTests : IDisposable
{
    private readonly string _testDirectory = Path.Combine(
        Path.GetTempPath(),
        $"MiniExplorer.DirectorySizeTests.{Guid.NewGuid():N}");

    public FileSystemServiceDirectorySizeTests() => Directory.CreateDirectory(_testDirectory);

    [Fact]
    public void GetDirectorySize_ReturnsZeroForEmptyDirectory()
    {
        var service = new FileSystemService();

        Assert.Equal(0, service.GetDirectorySize(_testDirectory));
    }

    [Fact]
    public void GetDirectorySize_IncludesNestedAndHiddenFiles()
    {
        var nestedDirectory = Directory.CreateDirectory(Path.Combine(_testDirectory, "Nested"));
        var regularFile = Path.Combine(_testDirectory, "regular.bin");
        var nestedFile = Path.Combine(nestedDirectory.FullName, "nested.bin");
        var hiddenFile = Path.Combine(_testDirectory, "hidden.bin");
        File.WriteAllBytes(regularFile, [1, 2]);
        File.WriteAllBytes(nestedFile, [3, 4, 5]);
        File.WriteAllBytes(hiddenFile, [6, 7, 8, 9]);
        File.SetAttributes(hiddenFile, FileAttributes.Hidden);

        try
        {
            var service = new FileSystemService();

            Assert.Equal(9, service.GetDirectorySize(_testDirectory));
        }
        finally
        {
            File.SetAttributes(hiddenFile, FileAttributes.Normal);
        }
    }

    [Fact]
    public void GetDirectorySize_ThrowsWhenDirectoryDoesNotExist()
    {
        var service = new FileSystemService();

        Assert.Throws<DirectoryNotFoundException>(() =>
            service.GetDirectorySize(Path.Combine(_testDirectory, "Missing")));
    }

    [Fact]
    public void GetDirectorySize_ThrowsWhenCancellationWasRequested()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var service = new FileSystemService();

        Assert.Throws<OperationCanceledException>(() =>
            service.GetDirectorySize(_testDirectory, cancellation.Token));
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }
}
