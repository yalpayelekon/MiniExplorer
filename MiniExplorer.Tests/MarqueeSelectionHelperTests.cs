using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MiniExplorer.Helpers;

namespace MiniExplorer.Tests;

public class MarqueeSelectionHelperTests
{
    [Fact]
    public void CreateSelectionRect_NormalizesAllDragDirections()
    {
        var topLeftToBottomRight = MarqueeSelectionHelper.CreateSelectionRect(new Point(10, 20), new Point(60, 80));
        var bottomRightToTopLeft = MarqueeSelectionHelper.CreateSelectionRect(new Point(60, 80), new Point(10, 20));
        var topRightToBottomLeft = MarqueeSelectionHelper.CreateSelectionRect(new Point(60, 20), new Point(10, 80));
        var bottomLeftToTopRight = MarqueeSelectionHelper.CreateSelectionRect(new Point(10, 80), new Point(60, 20));

        var expected = new Rect(10, 20, 50, 60);
        Assert.Equal(expected, topLeftToBottomRight);
        Assert.Equal(expected, bottomRightToTopLeft);
        Assert.Equal(expected, topRightToBottomLeft);
        Assert.Equal(expected, bottomLeftToTopRight);
    }

    [Fact]
    public void ClampRectToBounds_ClipsOverflowingEdgesToViewport()
    {
        var bounds = new Rect(0, 0, 200, 150);
        var rect = new Rect(-25, -10, 260, 200);

        var clamped = MarqueeSelectionHelper.ClampRectToBounds(rect, bounds);

        Assert.Equal(new Rect(0, 0, 200, 150), clamped);
    }

    [Fact]
    public void ClampRectToBounds_OutsideBoundsReturnsZeroSizeRect()
    {
        var bounds = new Rect(0, 0, 200, 150);
        var rect = new Rect(250, 180, 40, 30);

        var clamped = MarqueeSelectionHelper.ClampRectToBounds(rect, bounds);

        Assert.Equal(0, clamped.Width);
        Assert.Equal(0, clamped.Height);
    }

    [Fact]
    public void ExceedsDragThreshold_RequiresMovementBeyondMinimumDistance()
    {
        var start = new Point(100, 100);

        Assert.False(MarqueeSelectionHelper.ExceedsDragThreshold(start, new Point(103, 103), 4, 4));
        Assert.True(MarqueeSelectionHelper.ExceedsDragThreshold(start, new Point(104, 100), 4, 4));
        Assert.True(MarqueeSelectionHelper.ExceedsDragThreshold(start, new Point(100, 95), 4, 4));
    }

    [Fact]
    public void ResolveSelectedItems_ReplacesSelectionWithoutModifiers()
    {
        var result = MarqueeSelectionHelper.ResolveSelectedItems(
            ["a", "b"],
            ["b", "c"],
            ModifierKeys.None);

        Assert.Equal(new HashSet<string>(["b", "c"]), result);
    }

    [Fact]
    public void ResolveSelectedItems_TogglesHitItemsWithControl()
    {
        var result = MarqueeSelectionHelper.ResolveSelectedItems(
            ["a", "b"],
            ["b", "c"],
            ModifierKeys.Control);

        Assert.Equal(new HashSet<string>(["a", "c"]), result);
    }

    [Fact]
    public void ResolveSelectedItems_UnionsHitItemsWithShift()
    {
        var result = MarqueeSelectionHelper.ResolveSelectedItems(
            ["a", "b"],
            ["b", "c"],
            ModifierKeys.Shift);

        Assert.Equal(new HashSet<string>(["a", "b", "c"]), result);
    }

    [Fact]
    public void ComputeAutoScrollDelta_ReturnsZeroInsideViewportAndSignedSpeedOutside()
    {
        Assert.Equal(0, MarqueeSelectionHelper.ComputeAutoScrollDelta(0, 300));
        Assert.Equal(0, MarqueeSelectionHelper.ComputeAutoScrollDelta(150, 300));
        Assert.Equal(0, MarqueeSelectionHelper.ComputeAutoScrollDelta(300, 300));
        Assert.True(MarqueeSelectionHelper.ComputeAutoScrollDelta(-16, 300) < 0);
        Assert.True(MarqueeSelectionHelper.ComputeAutoScrollDelta(316, 300) > 0);
    }

    [Fact]
    public void GetVerticalPixelsPerUnit_UsesPixelsForWrapPanelAndItemHeightForGridView()
    {
        // VirtualizingWrapPanel (Icons view) always scrolls in pixels even with CanContentScroll=true & default ScrollUnit.Item.
        Assert.Equal(1.0, MarqueeSelectionHelper.GetVerticalPixelsPerUnit(
            isGridView: false, canContentScroll: true, ScrollUnit.Item, sampleHeight: 160));

        // GridView (List view) with CanContentScroll=true and ScrollUnit.Item scrolls in row units.
        Assert.Equal(28.0, MarqueeSelectionHelper.GetVerticalPixelsPerUnit(
            isGridView: true, canContentScroll: true, ScrollUnit.Item, sampleHeight: 28.0));

        // GridView with pixel scroll or CanContentScroll=false uses pixels.
        Assert.Equal(1.0, MarqueeSelectionHelper.GetVerticalPixelsPerUnit(
            isGridView: true, canContentScroll: true, ScrollUnit.Pixel, sampleHeight: 28.0));
        Assert.Equal(1.0, MarqueeSelectionHelper.GetVerticalPixelsPerUnit(
            isGridView: true, canContentScroll: false, ScrollUnit.Item, sampleHeight: 28.0));
    }

    [Fact]
    public void ComputeUniformWrapTileBounds_AccountsForUniformSpacingAndPixelScrollOffset()
    {
        // viewportWidth = 340, tileWidth = 100 -> 3 columns, remaining = 40, spacing = 40 / 4 = 10
        // col 0: x = 10, col 1: x = 120, col 2: x = 230
        var col0 = MarqueeSelectionHelper.ComputeUniformWrapTileBounds(
            index: 0, viewportWidth: 340, tileWidth: 100, tileHeight: 120,
            horizontalOffset: 0, verticalOffset: 0);
        var col1 = MarqueeSelectionHelper.ComputeUniformWrapTileBounds(
            index: 1, viewportWidth: 340, tileWidth: 100, tileHeight: 120,
            horizontalOffset: 0, verticalOffset: 0);
        var col2 = MarqueeSelectionHelper.ComputeUniformWrapTileBounds(
            index: 2, viewportWidth: 340, tileWidth: 100, tileHeight: 120,
            horizontalOffset: 0, verticalOffset: 0);
        var row1Col1Scrolled = MarqueeSelectionHelper.ComputeUniformWrapTileBounds(
            index: 4, viewportWidth: 340, tileWidth: 100, tileHeight: 120,
            horizontalOffset: 0, verticalOffset: 50);

        Assert.Equal(new Rect(10, 0, 100, 120), col0);
        Assert.Equal(new Rect(120, 0, 100, 120), col1);
        Assert.Equal(new Rect(230, 0, 100, 120), col2);
        Assert.Equal(new Rect(120, 70, 100, 120), row1Col1Scrolled);
    }

    [Fact]
    public void ComputeUniformWrapTileBounds_ReturnsEmptyForZeroTileSize()
    {
        Assert.Equal(
            Rect.Empty,
            MarqueeSelectionHelper.ComputeUniformWrapTileBounds(0, 340, 0, 120, 0, 0));
    }
}
