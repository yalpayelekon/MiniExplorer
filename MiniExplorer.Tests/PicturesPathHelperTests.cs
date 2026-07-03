using MiniExplorer.Helpers;

namespace MiniExplorer.Tests;

public sealed class PicturesPathHelperTests
{
    [Theory]
    [InlineData("photo.png", true)]
    [InlineData("photo.jpg", true)]
    [InlineData("photo.jpeg", true)]
    [InlineData("photo.gif", true)]
    [InlineData("photo.bmp", true)]
    [InlineData("photo.webp", true)]
    [InlineData("photo.tif", true)]
    [InlineData("photo.tiff", true)]
    [InlineData("photo.heic", true)]
    [InlineData("photo.heif", true)]
    public void IsImageFile_RecognizesImageExtensions(string path, bool expected)
    {
        Assert.Equal(expected, PicturesPathHelper.IsImageFile(path));
    }

    [Theory]
    [InlineData("photo.PNG", true)]
    [InlineData("photo.Jpg", true)]
    [InlineData("photo.JPEG", true)]
    public void IsImageFile_IsCaseInsensitive(string path, bool expected)
    {
        Assert.Equal(expected, PicturesPathHelper.IsImageFile(path));
    }

    [Theory]
    [InlineData("document.txt", false)]
    [InlineData("program.exe", false)]
    [InlineData("data.csv", false)]
    [InlineData("archive.zip", false)]
    [InlineData("noext", false)]
    [InlineData("", false)]
    public void IsImageFile_RejectsNonImageFiles(string path, bool expected)
    {
        Assert.Equal(expected, PicturesPathHelper.IsImageFile(path));
    }

    [Fact]
    public void IsImageFile_WorksWithFullPaths()
    {
        Assert.True(PicturesPathHelper.IsImageFile(@"C:\Users\Test\Photos\sunset.jpg"));
        Assert.False(PicturesPathHelper.IsImageFile(@"C:\Users\Test\Documents\readme.md"));
    }

    [Fact]
    public void IsUnderPictures_ReturnsFalseForThisPc()
    {
        Assert.False(PicturesPathHelper.IsUnderPictures("::ThisPC::"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void IsUnderPictures_ReturnsFalseForNullOrWhitespace(string? path)
    {
        Assert.False(PicturesPathHelper.IsUnderPictures(path!));
    }
}
