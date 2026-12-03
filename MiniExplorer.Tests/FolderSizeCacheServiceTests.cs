using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FolderSizeCacheServiceTests
{
    [Fact]
    public void TryGet_ReturnsCachedSizeAfterSet()
    {
        var cache = new FolderSizeCacheService();

        cache.Set(@"C:\Projects\Alpha", 42);

        Assert.True(cache.TryGet(@"C:\Projects\Alpha", out var size));
        Assert.Equal(42, size);
    }

    [Fact]
    public void InvalidateDirectory_RemovesDirectoryAndDescendants()
    {
        var cache = new FolderSizeCacheService();
        cache.Set(@"C:\Projects", 100);
        cache.Set(@"C:\Projects\Alpha", 40);
        cache.Set(@"C:\Projects\Beta", 60);
        cache.Set(@"D:\Other", 7);

        cache.InvalidateDirectory(@"C:\Projects");

        Assert.False(cache.TryGet(@"C:\Projects", out _));
        Assert.False(cache.TryGet(@"C:\Projects\Alpha", out _));
        Assert.False(cache.TryGet(@"C:\Projects\Beta", out _));
        Assert.True(cache.TryGet(@"D:\Other", out var otherSize));
        Assert.Equal(7, otherSize);
    }

    [Fact]
    public void InvalidateDirectory_DriveRoot_RemovesImmediateChildren()
    {
        var cache = new FolderSizeCacheService();
        cache.Set(@"D:\Projects", 40);
        cache.Set(@"D:\Other", 7);
        cache.Set(@"C:\Keep", 9);

        cache.InvalidateDirectory(@"D:\");

        Assert.False(cache.TryGet(@"D:\Projects", out _));
        Assert.False(cache.TryGet(@"D:\Other", out _));
        Assert.True(cache.TryGet(@"C:\Keep", out var keepSize));
        Assert.Equal(9, keepSize);
    }

    [Fact]
    public void TryNormalize_PreservesDriveRoot()
    {
        Assert.True(FolderSizeCacheService.TryNormalize(@"D:\", out var key));
        Assert.Equal(@"D:\", key);

        Assert.True(FolderSizeCacheService.TryNormalize("D:", out key));
        Assert.Equal(@"D:\", key);
    }

    [Fact]
    public void InvalidateForPath_RemovesPathAndAncestors()
    {
        var cache = new FolderSizeCacheService();
        cache.Set(@"C:\Projects", 100);
        cache.Set(@"C:\Projects\Alpha", 40);
        cache.Set(@"C:\Projects\Alpha\Nested", 10);
        cache.Set(@"C:\Projects\Beta", 60);

        cache.InvalidateForPath(@"C:\Projects\Alpha\Nested\file.txt");

        Assert.False(cache.TryGet(@"C:\Projects", out _));
        Assert.False(cache.TryGet(@"C:\Projects\Alpha", out _));
        Assert.False(cache.TryGet(@"C:\Projects\Alpha\Nested", out _));
        Assert.True(cache.TryGet(@"C:\Projects\Beta", out var betaSize));
        Assert.Equal(60, betaSize);
    }

    [Fact]
    public void TrySet_RejectsStaleVersionAfterInvalidation()
    {
        var cache = new FolderSizeCacheService();
        var version = cache.Version;

        cache.InvalidateForPath(@"C:\Projects\Alpha\file.txt");

        Assert.False(cache.TrySet(@"C:\Projects\Alpha", 123, version));
        Assert.False(cache.TryGet(@"C:\Projects\Alpha", out _));

        Assert.True(cache.TrySet(@"C:\Projects\Alpha", 456, cache.Version));
        Assert.True(cache.TryGet(@"C:\Projects\Alpha", out var size));
        Assert.Equal(456, size);
    }

    [Fact]
    public void Set_EvictsLeastRecentlyUsedEntryAtCapacity()
    {
        var cache = new FolderSizeCacheService(capacity: 2);
        cache.Set(@"C:\A", 1);
        cache.Set(@"C:\B", 2);
        Assert.True(cache.TryGet(@"C:\A", out _));
        cache.Set(@"C:\C", 3);

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet(@"C:\A", out _));
        Assert.False(cache.TryGet(@"C:\B", out _));
        Assert.True(cache.TryGet(@"C:\C", out _));
    }

    [Fact]
    public void TryGet_MixedCasePath_UpdatesRecencyWithoutDuplicatingNodes()
    {
        var cache = new FolderSizeCacheService(capacity: 2);
        cache.Set(@"C:\Alpha", 1);
        cache.Set(@"C:\Beta", 2);

        Assert.True(cache.TryGet(@"c:\alpha", out var size));
        Assert.Equal(1, size);

        cache.Set(@"C:\Gamma", 3);

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet(@"C:\Alpha", out _));
        Assert.False(cache.TryGet(@"C:\Beta", out _));
        Assert.True(cache.TryGet(@"C:\Gamma", out _));
    }
}
