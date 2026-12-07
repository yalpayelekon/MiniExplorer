using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.Helpers;

public static class FileDragDropHelper
{
    private const string InternalDragFormat = "MiniExplorer.InternalFileDrag";
    private static ActiveDragSession? _activeDragSession;

    private sealed class DragState
    {
        public Point StartPoint;
        public bool IsActive;
        public FileSystemEntry? OriginEntry;
        public List<string>? DragPaths;
    }

    private sealed class ActiveDragSession(IReadOnlyList<string> paths)
    {
        public object Token { get; } = new();
        public IReadOnlyList<string> Paths { get; } = paths;
    }

    public static void Attach(
        ListView listView,
        Func<ListView, Point, FileSystemEntry?> getEntryUnderMouse,
        Func<IReadOnlyList<string>> getSelectedPaths,
        Func<bool> canMoveItems,
        Func<IReadOnlyList<string>, string, Task> moveItemsToFolder)
    {
        var state = new DragState();
        listView.AllowDrop = true;

        listView.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount > 1)
            {
                return;
            }

            state.StartPoint = e.GetPosition(null);
            state.IsActive = true;
            state.OriginEntry = getEntryUnderMouse(listView, e.GetPosition(listView));
            state.DragPaths = ResolveDragPaths(state.OriginEntry, getSelectedPaths());
        };

        listView.PreviewMouseLeftButtonUp += (_, _) =>
        {
            state.IsActive = false;
            state.DragPaths = null;
        };

        listView.PreviewMouseMove += (_, e) =>
        {
            if (!state.IsActive || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            var current = e.GetPosition(null);
            if (Math.Abs(current.X - state.StartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - state.StartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            state.IsActive = false;

            var paths = state.DragPaths;
            state.DragPaths = null;

            if (paths is null || paths.Count == 0)
            {
                return;
            }

            var session = new ActiveDragSession(paths.ToArray());
            var data = ClipboardService.CreateFileDataObject(paths);
            data.SetData(InternalDragFormat, session.Token, autoConvert: false);
            _activeDragSession = session;
            try
            {
                DragDrop.DoDragDrop(listView, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            }
            finally
            {
                if (ReferenceEquals(_activeDragSession, session))
                {
                    _activeDragSession = null;
                }
            }
        };

        listView.DragOver += (_, e) =>
        {
            var target = getEntryUnderMouse(listView, e.GetPosition(listView));
            var paths = GetInternalDragPaths(e.Data);
            e.Effects = canMoveItems() &&
                        target is { IsDirectory: true, IsRecycleBinItem: false } &&
                        paths is not null &&
                        CanMoveToFolder(paths, target.FullPath)
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        };

        listView.Drop += async (_, e) =>
        {
            var target = getEntryUnderMouse(listView, e.GetPosition(listView));
            var paths = GetInternalDragPaths(e.Data);
            e.Handled = true;

            if (!canMoveItems() ||
                target is not { IsDirectory: true, IsRecycleBinItem: false } ||
                paths is null ||
                !CanMoveToFolder(paths, target.FullPath))
            {
                e.Effects = DragDropEffects.None;
                return;
            }

            e.Effects = DragDropEffects.Move;
            await moveItemsToFolder(paths, target.FullPath);
        };
    }

    internal static bool CanMoveToFolder(IReadOnlyList<string> sourcePaths, string destinationFolder)
    {
        if (sourcePaths.Count == 0 || !Directory.Exists(destinationFolder))
        {
            return false;
        }

        var normalizedDestination = FilePathHelper.NormalizeDirectoryPath(destinationFolder);
        foreach (var sourcePath in sourcePaths)
        {
            if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            {
                return false;
            }

            var normalizedSource = Path.GetFullPath(
                sourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.Equals(normalizedSource, normalizedDestination, StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(sourcePath) &&
                FilePathHelper.IsInsideDirectory(normalizedDestination, normalizedSource))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<string>? GetInternalDragPaths(IDataObject data)
    {
        var session = _activeDragSession;
        if (session is null ||
            !data.GetDataPresent(InternalDragFormat, autoConvert: false) ||
            !ReferenceEquals(
                data.GetData(InternalDragFormat, autoConvert: false),
                session.Token))
        {
            return null;
        }

        return session.Paths;
    }

    private static List<string>? ResolveDragPaths(FileSystemEntry? origin, IReadOnlyList<string> selectedPaths)
    {
        if (origin is null || origin.IsRecycleBinItem)
        {
            return null;
        }

        if (selectedPaths.Count > 0 &&
            selectedPaths.Any(path => string.Equals(path, origin.FullPath, StringComparison.OrdinalIgnoreCase)))
        {
            return selectedPaths.ToList();
        }

        return [origin.FullPath];
    }
}
