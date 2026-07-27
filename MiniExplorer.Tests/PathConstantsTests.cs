using MiniExplorer.Helpers;

namespace MiniExplorer.Tests;

public sealed class PathConstantsTests
{
    [Theory]
    [InlineData(@"C:\$Recycle.Bin")]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21")]
    [InlineData(@"D:\$Recycle.Bin\S-1-5-21\$RABCDEF")]
    [InlineData(@"C:/$Recycle.Bin/item")]
    public void IsRecycleBinBackingPath_DetectsRecycleStorePaths(string path) =>
        Assert.True(PathConstants.IsRecycleBinBackingPath(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(PathConstants.ThisPc)]
    [InlineData(PathConstants.RecycleBin)]
    [InlineData(@"C:\Users\demo\Documents")]
    [InlineData(@"C:\Recycle.Bin")]
    public void IsRecycleBinBackingPath_RejectsNormalPaths(string? path) =>
        Assert.False(PathConstants.IsRecycleBinBackingPath(path));

    [Fact]
    public void IsVirtualPath_RecognizesThisPcAndRecycleBin()
    {
        Assert.True(PathConstants.IsVirtualPath(PathConstants.ThisPc));
        Assert.True(PathConstants.IsVirtualPath(PathConstants.RecycleBin));
        Assert.False(PathConstants.IsVirtualPath(@"C:\Users"));
    }
}
