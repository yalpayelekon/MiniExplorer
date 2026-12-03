using MiniExplorer.Models;

namespace MiniExplorer.Tests;

public sealed class FileSystemEntrySizeDisplayTests
{
    [Fact]
    public void SizeDisplay_IsEmptyWhenSizeIsNull()
    {
        var folder = new FileSystemEntry
        {
            FullPath = @"C:\Projects\Alpha",
            Name = "Alpha",
            IsDirectory = true
        };

        Assert.Equal(string.Empty, folder.SizeDisplay);
    }

    [Fact]
    public void SizeDisplay_FormatsFolderSizeWhenSet()
    {
        var folder = new FileSystemEntry
        {
            FullPath = @"C:\Projects\Alpha",
            Name = "Alpha",
            IsDirectory = true,
            Size = 2048
        };

        Assert.Equal(FileSystemEntry.FormatSize(2048), folder.SizeDisplay);
    }

    [Fact]
    public void Size_RaisesSizeDisplayChange()
    {
        var folder = new FileSystemEntry
        {
            FullPath = @"C:\Projects\Alpha",
            Name = "Alpha",
            IsDirectory = true
        };
        string? changedProperty = null;
        folder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FileSystemEntry.SizeDisplay))
            {
                changedProperty = e.PropertyName;
            }
        };

        folder.Size = 1024;

        Assert.Equal(nameof(FileSystemEntry.SizeDisplay), changedProperty);
        Assert.Equal(FileSystemEntry.FormatSize(1024), folder.SizeDisplay);
    }
}
