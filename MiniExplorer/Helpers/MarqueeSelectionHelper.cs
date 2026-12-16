using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MiniExplorer.Helpers;

public static class MarqueeSelectionHelper
{
    private sealed class MarqueeState
    {
        public bool IsTracking;
        public bool IsActive;
        public Point StartInViewport;
        public Point CurrentInViewport;
        public double InitialVerticalOffset;
        public double InitialHorizontalOffset;
        public ModifierKeys Modifiers;
        public List<object> InitialSelection = [];
        public ScrollViewer? ScrollViewer;
        public FrameworkElement? Viewport;
        public DispatcherTimer? AutoScrollTimer;
    }

    public static void Attach(
        ListView listView,
        Canvas overlayCanvas,
        FrameworkElement selectionBox,
        Func<DependencyObject, bool> isInteractiveChrome,
        Func<ListView, Point, ListViewItem?> getListViewItemUnderMouse,
        Action<ListView, IReadOnlyCollection<object>> applySelection)
    {
        var state = new MarqueeState();

        void EndMarquee(bool restoreInitialSelection = false)
        {
            if (state.AutoScrollTimer is not null)
            {
                state.AutoScrollTimer.Stop();
                state.AutoScrollTimer = null;
            }

            var wasActive = state.IsActive;
            var initialSelection = restoreInitialSelection && wasActive
                ? state.InitialSelection
                : null;

            state.IsTracking = false;
            state.IsActive = false;
            state.InitialSelection = [];
            state.ScrollViewer = null;
            state.Viewport = null;

            if (wasActive)
            {
                selectionBox.Visibility = Visibility.Collapsed;
            }

            if (listView.IsMouseCaptured)
            {
                listView.ReleaseMouseCapture();
            }

            if (initialSelection is not null)
            {
                applySelection(listView, initialSelection);
            }
        }

        void UpdateSelectionAndVisual()
        {
            if (!state.IsActive || state.ScrollViewer is null || state.Viewport is null)
            {
                return;
            }

            var viewport = state.Viewport;
            var scrollViewer = state.ScrollViewer;

            var (sampleWidth, sampleHeight) = MeasureSampleContainerSize(listView);
            var verticalPixelsPerUnit = GetVerticalPixelsPerUnit(listView, scrollViewer, sampleHeight);

            var anchorX = state.StartInViewport.X - (scrollViewer.HorizontalOffset - state.InitialHorizontalOffset);
            var anchorY = state.StartInViewport.Y - (scrollViewer.VerticalOffset - state.InitialVerticalOffset) * verticalPixelsPerUnit;

            var selectionInViewport = CreateSelectionRect(new Point(anchorX, anchorY), state.CurrentInViewport);
            var viewportBounds = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight);
            var clippedInViewport = ClampRectToBounds(selectionInViewport, viewportBounds);

            if (viewport.IsAncestorOf(overlayCanvas) ||
                VisualTreeHelper.GetParent(viewport) is not null)
            {
                try
                {
                    var visualRect = viewport.TransformToVisual(overlayCanvas).TransformBounds(clippedInViewport);
                    Canvas.SetLeft(selectionBox, visualRect.Left);
                    Canvas.SetTop(selectionBox, visualRect.Top);
                    selectionBox.Width = Math.Max(0, visualRect.Width);
                    selectionBox.Height = Math.Max(0, visualRect.Height);
                }
                catch (InvalidOperationException)
                {
                    // Visuals are temporarily disconnected (e.g., view mode switch).
                    EndMarquee();
                    return;
                }
            }

            var hitItems = CollectIntersectingItems(
                listView,
                viewport,
                scrollViewer,
                selectionInViewport,
                sampleWidth,
                sampleHeight,
                verticalPixelsPerUnit);

            var targetSelection = ResolveSelectedItems(state.InitialSelection, hitItems, state.Modifiers);
            applySelection(listView, targetSelection);
        }

        listView.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount > 1)
            {
                return;
            }

            if (e.OriginalSource is DependencyObject source && isInteractiveChrome(source))
            {
                return;
            }

            if (getListViewItemUnderMouse(listView, e.GetPosition(listView)) is not null)
            {
                return;
            }

            var scrollViewer = FindVisualChild<ScrollViewer>(listView);
            if (scrollViewer is null)
            {
                return;
            }

            // GridView's scroll viewer also contains a scroll presenter for its
            // column headers. The template part is the actual items viewport.
            scrollViewer.ApplyTemplate();
            FrameworkElement viewport =
                scrollViewer.Template?.FindName("PART_ScrollContentPresenter", scrollViewer) as ScrollContentPresenter
                ?? (FrameworkElement)scrollViewer;

            var posInViewport = e.GetPosition(viewport);
            var viewportBounds = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight);
            if (!viewportBounds.Contains(posInViewport))
            {
                return;
            }

            listView.Focus();

            state.IsTracking = true;
            state.IsActive = false;
            state.StartInViewport = posInViewport;
            state.CurrentInViewport = posInViewport;
            state.InitialVerticalOffset = scrollViewer.VerticalOffset;
            state.InitialHorizontalOffset = scrollViewer.HorizontalOffset;
            state.Modifiers = Keyboard.Modifiers;
            state.InitialSelection = listView.SelectedItems.Cast<object>().ToList();
            state.ScrollViewer = scrollViewer;
            state.Viewport = viewport;

            listView.CaptureMouse();
        };

        listView.PreviewMouseMove += (_, e) =>
        {
            if (!state.IsTracking)
            {
                return;
            }

            if (e.LeftButton != MouseButtonState.Pressed || state.Viewport is null || state.ScrollViewer is null)
            {
                EndMarquee();
                return;
            }

            state.CurrentInViewport = e.GetPosition(state.Viewport);

            if (!state.IsActive)
            {
                if (!ExceedsDragThreshold(
                        state.StartInViewport,
                        state.CurrentInViewport,
                        SystemParameters.MinimumHorizontalDragDistance,
                        SystemParameters.MinimumVerticalDragDistance))
                {
                    return;
                }

                state.IsActive = true;
                selectionBox.Visibility = Visibility.Visible;

                state.AutoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                state.AutoScrollTimer.Tick += (_, _) =>
                {
                    if (!state.IsActive ||
                        state.ScrollViewer is null ||
                        state.Viewport is null ||
                        Mouse.LeftButton != MouseButtonState.Pressed)
                    {
                        EndMarquee();
                        return;
                    }

                    var delta = ComputeAutoScrollDelta(state.CurrentInViewport.Y, state.Viewport.ActualHeight);
                    if (delta == 0)
                    {
                        return;
                    }

                    var (_, sampleHeight) = MeasureSampleContainerSize(listView);
                    var verticalPixelsPerUnit = GetVerticalPixelsPerUnit(listView, state.ScrollViewer, sampleHeight);
                    var step = verticalPixelsPerUnit > 1.0
                        ? Math.Sign(delta) * Math.Max(1.0, Math.Ceiling(Math.Abs(delta) * 2.0))
                        : delta * 24.0;

                    var nextOffset = Math.Clamp(
                        state.ScrollViewer.VerticalOffset + step,
                        0,
                        state.ScrollViewer.ScrollableHeight);

                    if (Math.Abs(nextOffset - state.ScrollViewer.VerticalOffset) > double.Epsilon)
                    {
                        state.ScrollViewer.ScrollToVerticalOffset(nextOffset);
                        state.ScrollViewer.UpdateLayout();
                        UpdateSelectionAndVisual();
                    }
                };
                state.AutoScrollTimer.Start();
            }

            UpdateSelectionAndVisual();
            e.Handled = true;
        };

        listView.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!state.IsTracking)
            {
                return;
            }

            var wasActive = state.IsActive;
            EndMarquee();
            if (wasActive)
            {
                e.Handled = true;
            }
        };

        listView.LostMouseCapture += (_, _) =>
        {
            if (state.IsTracking)
            {
                EndMarquee();
            }
        };

        listView.PreviewKeyDown += (_, e) =>
        {
            if (state.IsTracking && e.Key == Key.Escape)
            {
                EndMarquee(restoreInitialSelection: true);
                e.Handled = true;
            }
        };

        listView.IsVisibleChanged += (_, _) =>
        {
            if (!listView.IsVisible && state.IsTracking)
            {
                EndMarquee();
            }
        };
    }

    public static Rect CreateSelectionRect(Point start, Point current) =>
        new(
            Math.Min(start.X, current.X),
            Math.Min(start.Y, current.Y),
            Math.Abs(current.X - start.X),
            Math.Abs(current.Y - start.Y));

    public static Rect ClampRectToBounds(Rect rect, Rect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return new Rect(bounds.X, bounds.Y, 0, 0);
        }

        var left = Math.Clamp(rect.Left, bounds.Left, bounds.Right);
        var top = Math.Clamp(rect.Top, bounds.Top, bounds.Bottom);
        var right = Math.Clamp(rect.Right, bounds.Left, bounds.Right);
        var bottom = Math.Clamp(rect.Bottom, bounds.Top, bounds.Bottom);

        return new Rect(
            left,
            top,
            Math.Max(0, right - left),
            Math.Max(0, bottom - top));
    }

    public static bool ExceedsDragThreshold(
        Point start,
        Point current,
        double minHorizontalDistance,
        double minVerticalDistance) =>
        Math.Abs(current.X - start.X) >= minHorizontalDistance ||
        Math.Abs(current.Y - start.Y) >= minVerticalDistance;

    public static double ComputeAutoScrollDelta(double position, double viewportLength)
    {
        if (viewportLength <= 0)
        {
            return 0;
        }

        if (position < 0)
        {
            return -Math.Clamp(-position / 32.0, 0.25, 3.0);
        }

        if (position > viewportLength)
        {
            return Math.Clamp((position - viewportLength) / 32.0, 0.25, 3.0);
        }

        return 0;
    }

    public static HashSet<T> ResolveSelectedItems<T>(
        IEnumerable<T> initialSelection,
        IEnumerable<T> hitItems,
        ModifierKeys modifiers)
        where T : notnull
    {
        var result = new HashSet<T>();

        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            result.UnionWith(initialSelection);
            result.SymmetricExceptWith(hitItems);
            return result;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            result.UnionWith(initialSelection);
            result.UnionWith(hitItems);
            return result;
        }

        result.UnionWith(hitItems);
        return result;
    }

    public static double GetVerticalPixelsPerUnit(
        bool isGridView,
        bool canContentScroll,
        ScrollUnit scrollUnit,
        double sampleHeight)
    {
        if (!isGridView || !canContentScroll || scrollUnit == ScrollUnit.Pixel)
        {
            return 1.0;
        }

        return sampleHeight > 0 ? sampleHeight : 24.0;
    }

    public static Rect ComputeUniformWrapTileBounds(
        int index,
        double viewportWidth,
        double tileWidth,
        double tileHeight,
        double horizontalOffset,
        double verticalOffset,
        double verticalPixelsPerUnit = 1.0)
    {
        if (tileWidth <= 0 || tileHeight <= 0)
        {
            return Rect.Empty;
        }

        var columns = Math.Max(1, (int)Math.Floor(viewportWidth / tileWidth));
        var remainingWidth = Math.Max(0, viewportWidth - columns * tileWidth);
        var spacing = remainingWidth / (columns + 1);
        var row = index / columns;
        var col = index % columns;
        var itemX = spacing + col * (tileWidth + spacing) - horizontalOffset;
        var itemY = row * tileHeight - verticalOffset * verticalPixelsPerUnit;

        return new Rect(itemX, itemY, tileWidth, tileHeight);
    }

    private static List<object> CollectIntersectingItems(
        ListView listView,
        FrameworkElement viewport,
        ScrollViewer scrollViewer,
        Rect selectionInViewport,
        double sampleWidth,
        double sampleHeight,
        double verticalPixelsPerUnit)
    {
        var hitItems = new List<object>();
        var isGridView = listView.View is GridView;

        for (var i = 0; i < listView.Items.Count; i++)
        {
            var item = listView.Items[i];
            if (item is null)
            {
                continue;
            }

            if (listView.ItemContainerGenerator.ContainerFromIndex(i) is ListViewItem container &&
                container.IsVisible &&
                container.ActualWidth > 0 &&
                container.ActualHeight > 0)
            {
                var itemBounds = container
                    .TransformToAncestor(viewport)
                    .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));

                if (selectionInViewport.IntersectsWith(itemBounds))
                {
                    hitItems.Add(item);
                }

                continue;
            }

            if (sampleHeight <= 0 || sampleWidth <= 0)
            {
                continue;
            }

            Rect virtualBounds;
            if (isGridView)
            {
                var itemY = (i - scrollViewer.VerticalOffset) * sampleHeight;
                virtualBounds = new Rect(-scrollViewer.HorizontalOffset, itemY, sampleWidth, sampleHeight);
            }
            else
            {
                virtualBounds = ComputeUniformWrapTileBounds(
                    i,
                    viewport.ActualWidth,
                    sampleWidth,
                    sampleHeight,
                    scrollViewer.HorizontalOffset,
                    scrollViewer.VerticalOffset,
                    verticalPixelsPerUnit);
            }

            if (selectionInViewport.IntersectsWith(virtualBounds))
            {
                hitItems.Add(item);
            }
        }

        return hitItems;
    }

    private static (double Width, double Height) MeasureSampleContainerSize(ListView listView)
    {
        for (var i = 0; i < listView.Items.Count; i++)
        {
            if (listView.ItemContainerGenerator.ContainerFromIndex(i) is ListViewItem container &&
                container.IsVisible &&
                container.ActualWidth > 0 &&
                container.ActualHeight > 0)
            {
                return (container.ActualWidth, container.ActualHeight);
            }
        }

        return (0, 0);
    }

    private static double GetVerticalPixelsPerUnit(
        ListView listView,
        ScrollViewer scrollViewer,
        double sampleHeight) =>
        GetVerticalPixelsPerUnit(
            isGridView: listView.View is GridView,
            canContentScroll: scrollViewer.CanContentScroll,
            scrollUnit: VirtualizingPanel.GetScrollUnit(listView),
            sampleHeight: sampleHeight);

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
