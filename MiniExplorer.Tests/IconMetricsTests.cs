using MiniExplorer.Helpers;
using MiniExplorer.Models;

namespace MiniExplorer.Tests;

public sealed class IconMetricsTests
{
    [Theory]
    [InlineData(IconSizePreset.Small, 88)]
    [InlineData(IconSizePreset.Medium, 120)]
    [InlineData(IconSizePreset.Large, 152)]
    public void ThumbnailImageHeight_ReturnsExpectedValue(IconSizePreset size, double expected)
    {
        Assert.Equal(expected, IconMetrics.ThumbnailImageHeight(size));
    }

    [Theory]
    [InlineData(IconSizePreset.Small, 64)]
    [InlineData(IconSizePreset.Medium, 96)]
    [InlineData(IconSizePreset.Large, 128)]
    public void TileIconLogicalSize_ReturnsExpectedValue(IconSizePreset size, double expected)
    {
        Assert.Equal(expected, IconMetrics.TileIconLogicalSize(size));
    }
}
