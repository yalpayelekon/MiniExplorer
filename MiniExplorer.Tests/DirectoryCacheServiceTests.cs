using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class DirectoryCacheServiceTests
{
    private readonly DirectoryCacheService _cache = new();

    [Fact]
    public void TryGet_ReturnsFalseForEmptyCache()
    {
        var hit = _cache.TryGet(@"C:\Users\Test", out var entries);

        Assert.False(hit);
        Assert.Empty(entries);
    }

    [Fact]
    public void Set_ThenTryGet_ReturnsCachedEntries()
    {
        var original = new List<FileSystemEntry>
        {
            Entry("file1.txt"),
            Entry("file2.txt")
        };

        _cache.Set(@"C:\Users\Test", original);
        var hit = _cache.TryGet(@"C:\Users\Test", out var entries);

        Assert.True(hit);
        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public void Contains_ReturnsTrueAfterSet()
    {
        _cache.Set(@"C:\Users\Test", new List<FileSystemEntry> { Entry("a.txt") });

        Assert.True(_cache.Contains(@"C:\Users\Test"));
    }

    [Fact]
    public void Contains_ReturnsFalseForMissingPath()
    {
        Assert.False(_cache.Contains(@"C:\NonExistent"));
    }

    [Fact]
    public void InvalidateDirectory_RemovesCachedDirectory()
    {
        _cache.Set(@"C:\Users\Test", new List<FileSystemEntry> { Entry("a.txt") });

        _cache.InvalidateDirectory(@"C:\Users\Test");

        Assert.False(_cache.Contains(@"C:\Users\Test"));
    }

    [Fact]
    public void Clear_RemovesAllEntries()
    {
        _cache.Set(@"C:\Users\A", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.Set(@"C:\Users\B", new List<FileSystemEntry> { Entry("b.txt") });

        _cache.Clear();

        Assert.False(_cache.Contains(@"C:\Users\A"));
        Assert.False(_cache.Contains(@"C:\Users\B"));
    }

    [Fact]
    public void Clear_ResetsStatistics()
    {
        _cache.Set(@"C:\Users\Test", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.TryGet(@"C:\Users\Test", out _);
        _cache.TryGet(@"C:\Missing", out _);

        _cache.Clear();

        var (hits, misses, count) = _cache.GetStatistics();
        Assert.Equal(0, hits);
        Assert.Equal(0, misses);
        Assert.Equal(0, count);
    }

    [Fact]
    public void GetStatistics_TracksHitsAndMisses()
    {
        _cache.Set(@"C:\Users\Test", new List<FileSystemEntry> { Entry("a.txt") });

        _cache.TryGet(@"C:\Users\Test", out _);
        _cache.TryGet(@"C:\Users\Test", out _);
        _cache.TryGet(@"C:\Missing", out _);

        var (hits, misses, count) = _cache.GetStatistics();
        Assert.Equal(2, hits);
        Assert.Equal(1, misses);
        Assert.Equal(1, count);
    }

    [Fact]
    public void Set_EvictsOldestWhenOverCapacity()
    {
        _cache.UpdateCacheLimits(maxDirectories: 2, maxTotalEntries: 100_000);

        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.Set(@"C:\Dir2", new List<FileSystemEntry> { Entry("b.txt") });
        _cache.Set(@"C:\Dir3", new List<FileSystemEntry> { Entry("c.txt") });

        Assert.False(_cache.Contains(@"C:\Dir1"));
        Assert.True(_cache.Contains(@"C:\Dir2"));
        Assert.True(_cache.Contains(@"C:\Dir3"));
    }

    [Fact]
    public void TryGet_PromotesAccessedEntryInLru()
    {
        _cache.UpdateCacheLimits(maxDirectories: 2, maxTotalEntries: 100_000);

        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.Set(@"C:\Dir2", new List<FileSystemEntry> { Entry("b.txt") });

        _cache.TryGet(@"C:\Dir1", out _);

        _cache.Set(@"C:\Dir3", new List<FileSystemEntry> { Entry("c.txt") });

        Assert.True(_cache.Contains(@"C:\Dir1"));
        Assert.False(_cache.Contains(@"C:\Dir2"));
        Assert.True(_cache.Contains(@"C:\Dir3"));
    }

    [Fact]
    public void Set_ClonesCachedEntries()
    {
        var original = new List<FileSystemEntry> { Entry("a.txt") };

        _cache.Set(@"C:\Users\Test", original);
        _cache.TryGet(@"C:\Users\Test", out var cached);

        Assert.NotSame(original[0], cached[0]);
        Assert.Equal(original[0].Name, cached[0].Name);
    }

    [Fact]
    public void UpdateCacheLimits_EvictsExcessDirectories()
    {
        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.Set(@"C:\Dir2", new List<FileSystemEntry> { Entry("b.txt") });
        _cache.Set(@"C:\Dir3", new List<FileSystemEntry> { Entry("c.txt") });

        _cache.UpdateCacheLimits(maxDirectories: 1, maxTotalEntries: 100_000);

        var (_, _, count) = _cache.GetStatistics();
        Assert.Equal(1, count);
        Assert.True(_cache.Contains(@"C:\Dir3"));
    }

    [Fact]
    public void UpdateCacheLimits_ClampsMinValues()
    {
        _cache.UpdateCacheLimits(maxDirectories: 0, maxTotalEntries: 10);
        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });

        Assert.True(_cache.Contains(@"C:\Dir1"));
    }

    [Fact]
    public void IsCacheable_ReturnsFalseForThisPc()
    {
        Assert.False(_cache.IsCacheable("::ThisPC::"));
    }

    [Fact]
    public void IsCacheable_ReturnsFalseForEmptyOrWhitespace()
    {
        Assert.False(_cache.IsCacheable(""));
        Assert.False(_cache.IsCacheable("   "));
    }

    [Fact]
    public void IsCacheable_ReturnsTrueForNormalDirectory()
    {
        Assert.True(_cache.IsCacheable(@"C:\Users\Test"));
    }

    [Fact]
    public void Set_ReplacesExistingEntry()
    {
        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });
        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt"), Entry("b.txt") });

        _cache.TryGet(@"C:\Dir1", out var entries);
        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public void InvalidateForPath_RemovesParentDirectory()
    {
        _cache.Set(@"C:\Users\Test", new List<FileSystemEntry> { Entry("a.txt") });

        _cache.InvalidateForPath(@"C:\Users\Test\a.txt");

        Assert.False(_cache.Contains(@"C:\Users\Test"));
    }

    [Fact]
    public void InvalidateDirectory_IgnoresEmptyPath()
    {
        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt") });

        _cache.InvalidateDirectory("");

        Assert.True(_cache.Contains(@"C:\Dir1"));
    }

    [Fact]
    public void Set_EvictsWhenTotalEntriesExceedsLimit()
    {
        _cache.UpdateCacheLimits(maxDirectories: 100, maxTotalEntries: 3);

        _cache.Set(@"C:\Dir1", new List<FileSystemEntry> { Entry("a.txt"), Entry("b.txt") });
        _cache.Set(@"C:\Dir2", new List<FileSystemEntry> { Entry("c.txt"), Entry("d.txt") });

        Assert.False(_cache.Contains(@"C:\Dir1"));
        Assert.True(_cache.Contains(@"C:\Dir2"));
    }

    [Fact]
    public void Set_SkipsEntriesExceedingMaxTotalEntries()
    {
        _cache.UpdateCacheLimits(maxDirectories: 100, maxTotalEntries: 1);

        var largeList = new List<FileSystemEntry> { Entry("a.txt"), Entry("b.txt") };
        _cache.Set(@"C:\Dir1", largeList);

        Assert.False(_cache.Contains(@"C:\Dir1"));
    }

    private static FileSystemEntry Entry(string name) => new()
    {
        FullPath = @$"C:\test\{name}",
        Name = name,
        IsDirectory = false,
        Extension = System.IO.Path.GetExtension(name)
    };
}
