using MiniExplorer.Helpers;
using MiniExplorer.Services;

namespace MiniExplorer.Tests;

public sealed class FileSystemServiceTests
{
    private readonly FileSystemService _service = new();

    [Fact]
    public void GetParentPath_ReturnsNullForThisPc()
    {
        Assert.Null(_service.GetParentPath(PathConstants.ThisPc));
    }

    [Fact]
    public void GetParentPath_ReturnsThisPcForRootDrive()
    {
        Assert.Equal(PathConstants.ThisPc, _service.GetParentPath(@"C:\"));
    }

    [Fact]
    public void GetParentPath_ReturnsParentDirectory()
    {
        var parent = _service.GetParentPath(@"C:\Users\Test\Documents");
        Assert.Equal(@"C:\Users\Test", parent);
    }

    [Fact]
    public void GetParentPath_HandlesTrailingSeparator()
    {
        var parent = _service.GetParentPath(@"C:\Users\Test\");
        Assert.Equal(@"C:\Users", parent);
    }
}
