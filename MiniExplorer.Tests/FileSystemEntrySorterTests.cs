using MiniExplorer.Helpers;
using MiniExplorer.Models;

namespace MiniExplorer.Tests;

public sealed class FileSystemEntrySorterTests
{
    [Fact]
    public void Sort_DirectoriesAlwaysAppearBeforeFiles()
    {
        var entries = new List<FileSystemEntry>
        {
            File("b.txt"),
            Directory("alpha"),
            File("a.txt"),
            Directory("beta")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Name, ascending: true);

        Assert.True(entries[0].IsDirectory);
        Assert.True(entries[1].IsDirectory);
        Assert.False(entries[2].IsDirectory);
        Assert.False(entries[3].IsDirectory);
    }

    [Fact]
    public void Sort_ByNameAscending_OrdersAlphabetically()
    {
        var entries = new List<FileSystemEntry>
        {
            File("c.txt"),
            File("a.txt"),
            File("b.txt")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Name, ascending: true);

        Assert.Equal("a.txt", entries[0].Name);
        Assert.Equal("b.txt", entries[1].Name);
        Assert.Equal("c.txt", entries[2].Name);
    }

    [Fact]
    public void Sort_ByNameDescending_ReversesOrder()
    {
        var entries = new List<FileSystemEntry>
        {
            File("a.txt"),
            File("c.txt"),
            File("b.txt")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Name, ascending: false);

        Assert.Equal("c.txt", entries[0].Name);
        Assert.Equal("b.txt", entries[1].Name);
        Assert.Equal("a.txt", entries[2].Name);
    }

    [Fact]
    public void Sort_ByNameIsCaseInsensitive()
    {
        var entries = new List<FileSystemEntry>
        {
            File("B.txt"),
            File("a.txt")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Name, ascending: true);

        Assert.Equal("a.txt", entries[0].Name);
        Assert.Equal("B.txt", entries[1].Name);
    }

    [Fact]
    public void Sort_BySize_OrdersByFileSizeAscending()
    {
        var entries = new List<FileSystemEntry>
        {
            File("big.bin", size: 5000),
            File("small.bin", size: 100),
            File("medium.bin", size: 2000)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Size, ascending: true);

        Assert.Equal("small.bin", entries[0].Name);
        Assert.Equal("medium.bin", entries[1].Name);
        Assert.Equal("big.bin", entries[2].Name);
    }

    [Fact]
    public void Sort_BySize_NullSizeTreatedAsNegativeOne()
    {
        var entries = new List<FileSystemEntry>
        {
            File("known.bin", size: 10),
            File("unknown.bin", size: null)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Size, ascending: true);

        Assert.Equal("unknown.bin", entries[0].Name);
        Assert.Equal("known.bin", entries[1].Name);
    }

    [Fact]
    public void Sort_ByModified_OrdersByDateAscending()
    {
        var older = new DateTime(2024, 1, 1);
        var newer = new DateTime(2025, 6, 15);

        var entries = new List<FileSystemEntry>
        {
            File("new.txt", modified: newer),
            File("old.txt", modified: older)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Modified, ascending: true);

        Assert.Equal("old.txt", entries[0].Name);
        Assert.Equal("new.txt", entries[1].Name);
    }

    [Fact]
    public void Sort_ByModified_NullModifiedTreatedAsMinValue()
    {
        var entries = new List<FileSystemEntry>
        {
            File("dated.txt", modified: new DateTime(2025, 1, 1)),
            File("undated.txt", modified: null)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Modified, ascending: true);

        Assert.Equal("undated.txt", entries[0].Name);
        Assert.Equal("dated.txt", entries[1].Name);
    }

    [Fact]
    public void Sort_ByType_GroupsByExtensionThenName()
    {
        var entries = new List<FileSystemEntry>
        {
            File("b.txt", extension: ".txt"),
            File("a.pdf", extension: ".pdf"),
            File("a.txt", extension: ".txt")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Type, ascending: true);

        Assert.Equal("a.pdf", entries[0].Name);
        Assert.Equal("a.txt", entries[1].Name);
        Assert.Equal("b.txt", entries[2].Name);
    }

    [Fact]
    public void Sort_ByType_DirectoriesSortedByNameAmongThemselves()
    {
        var entries = new List<FileSystemEntry>
        {
            Directory("zeta"),
            Directory("alpha"),
            File("file.txt", extension: ".txt")
        };

        FileSystemEntrySorter.Sort(entries, SortField.Type, ascending: true);

        Assert.Equal("alpha", entries[0].Name);
        Assert.Equal("zeta", entries[1].Name);
        Assert.Equal("file.txt", entries[2].Name);
    }

    [Fact]
    public void Sort_BySizeDescending_ReversesFileOrder()
    {
        var entries = new List<FileSystemEntry>
        {
            File("small.bin", size: 1),
            File("big.bin", size: 100)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Size, ascending: false);

        Assert.Equal("big.bin", entries[0].Name);
        Assert.Equal("small.bin", entries[1].Name);
    }

    [Fact]
    public void Sort_ByModified_SameDate_FallsBackToName()
    {
        var date = new DateTime(2025, 1, 1);
        var entries = new List<FileSystemEntry>
        {
            File("b.txt", modified: date),
            File("a.txt", modified: date)
        };

        FileSystemEntrySorter.Sort(entries, SortField.Modified, ascending: true);

        Assert.Equal("a.txt", entries[0].Name);
        Assert.Equal("b.txt", entries[1].Name);
    }

    [Fact]
    public void SortToList_ReturnsNewSortedList()
    {
        var entries = new List<FileSystemEntry>
        {
            File("b.txt"),
            File("a.txt")
        };

        var result = FileSystemEntrySorter.SortToList(entries, SortField.Name, ascending: true);

        Assert.Equal("a.txt", result[0].Name);
        Assert.Equal("b.txt", result[1].Name);
    }

    [Fact]
    public void Sort_EmptyList_DoesNotThrow()
    {
        var entries = new List<FileSystemEntry>();
        FileSystemEntrySorter.Sort(entries, SortField.Name, ascending: true);
        Assert.Empty(entries);
    }

    private static FileSystemEntry File(
        string name,
        long? size = null,
        DateTime? modified = null,
        string? extension = null) => new()
    {
        FullPath = @$"C:\test\{name}",
        Name = name,
        IsDirectory = false,
        Size = size,
        Modified = modified,
        Extension = extension ?? System.IO.Path.GetExtension(name)
    };

    private static FileSystemEntry Directory(string name) => new()
    {
        FullPath = @$"C:\test\{name}",
        Name = name,
        IsDirectory = true
    };
}
