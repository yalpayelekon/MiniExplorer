using MiniExplorer.Helpers;

namespace MiniExplorer.Tests;

public sealed class FilePathHelperExtendedTests
{
    [Theory]
    [InlineData(@"C:\folder\Makefile", true)]
    [InlineData(@"C:\folder\.gitignore", true)]
    [InlineData(@"C:\folder\LICENSE", true)]
    public void IsExtensionlessFile_ReturnsTrueForFilesWithoutExtension(string path, bool expected)
    {
        Assert.Equal(expected, FilePathHelper.IsExtensionlessFile(path));
    }

    [Theory]
    [InlineData(@"C:\folder\file.txt", false)]
    [InlineData(@"C:\folder\image.png", false)]
    [InlineData(@"C:\folder\archive.tar.gz", false)]
    public void IsExtensionlessFile_ReturnsFalseForFilesWithExtension(string path, bool expected)
    {
        Assert.Equal(expected, FilePathHelper.IsExtensionlessFile(path));
    }

    [Fact]
    public void NormalizeDirectoryPath_TrimsTrailingSeparators()
    {
        var result = FilePathHelper.NormalizeDirectoryPath(@"C:\Users\Test\");
        Assert.False(result.EndsWith('\\'));
        Assert.False(result.EndsWith('/'));
    }

    [Fact]
    public void NormalizeDirectoryPath_HandlesForwardSlashes()
    {
        var result = FilePathHelper.NormalizeDirectoryPath(@"C:\Users\Test/");
        Assert.False(result.EndsWith('/'));
    }

    [Fact]
    public void IsDirectChildPath_RejectsGrandchild()
    {
        Assert.False(FilePathHelper.IsDirectChildPath(@"C:\parent", @"C:\parent\child\grandchild.txt"));
    }

    [Fact]
    public void IsInsideDirectory_SameDirectoryReturnsTrue()
    {
        Assert.True(FilePathHelper.IsInsideDirectory(@"C:\folder", @"C:\folder"));
    }

    [Fact]
    public void IsInsideDirectory_NestedSubdirectoryReturnsTrue()
    {
        Assert.True(FilePathHelper.IsInsideDirectory(@"C:\folder\sub\deep\file.txt", @"C:\folder"));
    }

    [Fact]
    public void IsInsideDirectory_SiblingPathReturnsFalse()
    {
        Assert.False(FilePathHelper.IsInsideDirectory(@"C:\other\file.txt", @"C:\folder"));
    }

    [Fact]
    public void IsInsideDirectory_PrefixFalsePositive()
    {
        Assert.False(FilePathHelper.IsInsideDirectory(@"C:\foobar\file.txt", @"C:\foo"));
    }
}
