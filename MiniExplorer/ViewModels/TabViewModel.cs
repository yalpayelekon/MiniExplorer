using System.Diagnostics;
using System.IO;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Channels;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using MiniExplorer.Helpers;
using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.ViewModels;

public partial class TabViewModel : ObservableObject
{
    private static readonly TimeSpan WatchDebounceDelay = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan FilterDebounceDelay = TimeSpan.FromMilliseconds(200);
    private const int TileIconWorkerCount = 3;
    private const int InitialIconAssetCount = 32;
    private const int InitialFolderSizeCount = 32;
    private const int MaxRetainedIconAssets = 96;

    private readonly FileSystemService _fileSystemService;
    private readonly ShellService _shellService;
    private readonly ThumbnailService _thumbnailService;
    private readonly DirectoryCacheService _directoryCacheService;
    private readonly FolderSizeCacheService _folderSizeCacheService;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _watchDebounceCts;
    private CancellationTokenSource? _filterDebounceCts;
    private FileSystemWatcher? _watcher;
    private readonly object _watchLock = new();
    private readonly object _loadLock = new();
    private readonly object _watcherDisposalLock = new();
    private readonly object _folderSizeQueueLock = new();
    private readonly SemaphoreSlim _iconLoadGate = new(1, 1);
    private readonly SemaphoreSlim _folderSizeGate = new(1, 1);
    private readonly HashSet<string> _changedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _iconAssetLru = new();
    private readonly Dictionary<string, LinkedListNode<string>> _iconAssetNodes =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _folderSizeQueue = new();
    private readonly HashSet<string> _folderSizeQueued = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folderSizeInFlight = new(StringComparer.OrdinalIgnoreCase);
    private bool _watchingRequested;
    private int _watchGeneration;
    private int _loadGeneration;
    private int _loadedItemCount;
    private int _loadedImageCount;

    private readonly Stack<string> _backStack = new();
    private readonly Stack<string> _forwardStack = new();
    private double _tileIconLogicalSize = 187;

    public TabViewModel(
        FileSystemService fileSystemService,
        ShellService shellService,
        ThumbnailService thumbnailService,
        DirectoryCacheService directoryCacheService,
        FolderSizeCacheService folderSizeCacheService,
        string initialPath)
    {
        _fileSystemService = fileSystemService;
        _shellService = shellService;
        _thumbnailService = thumbnailService;
        _directoryCacheService = directoryCacheService;
        _folderSizeCacheService = folderSizeCacheService;
        CurrentPath = initialPath;
        AddressText = LocalizationService.GetPathDisplayName(initialPath);
        _ = LoadAsync();
    }

    public ObservableCollection<FileSystemEntry> Items { get; } = [];

    [ObservableProperty]
    private string _currentPath;

    [ObservableProperty]
    private string _addressText;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private FileSystemEntry? _selectedItem;

    [ObservableProperty]
    private SortField _sortField = SortField.Name;

    [ObservableProperty]
    private bool _sortAscending = true;

    public ViewMode ViewMode { get; set; } = ViewMode.List;

    public double ListScrollVerticalOffset { get; set; }
    public double ListScrollHorizontalOffset { get; set; }
    public double IconScrollVerticalOffset { get; set; }
    public double IconScrollHorizontalOffset { get; set; }

    public ObservableCollection<FileSystemEntry> SelectedItems { get; } = [];

    public event Action<IReadOnlyList<string>>? SelectionRestoreRequested;

    public void SetSelectedItems(IEnumerable<FileSystemEntry> items)
    {
        SelectedItems.Clear();
        foreach (var item in items)
        {
            SelectedItems.Add(item);
        }

        SelectedItem = SelectedItems.FirstOrDefault();
        OnPropertyChanged(nameof(SelectionStatus));
    }

    public string SelectionStatus => SelectedItems.Count switch
    {
        0 => StatusMessage,
        1 => StatusMessage,
        _ => LocalizationService.Get("Status_ItemsSelected", SelectedItems.Count)
    };

    public string Title => PathConstants.IsVirtualPath(CurrentPath)
        ? LocalizationService.GetPathDisplayName(CurrentPath)
        : Path.GetFileName(CurrentPath.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name
            ? name
            : CurrentPath;

    public bool CanGoBack => _backStack.Count > 0;
    public bool CanGoForward => _forwardStack.Count > 0;
    public bool CanGoUp => CurrentPath != PathConstants.ThisPc;

    public async Task NavigateToAsync(string path, bool addToHistory = true)
    {
        if (PathConstants.IsRecycleBinBackingPath(path))
        {
            return;
        }

        var restartWatcher = _watchingRequested;
        StopWatching();
        var watchGeneration = _watchGeneration;

        if (addToHistory && !string.Equals(path, CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Push(CurrentPath);
            _forwardStack.Clear();
            OnPropertyChanged(nameof(CanGoBack));
            OnPropertyChanged(nameof(CanGoForward));
        }

        CurrentPath = path;
        AddressText = LocalizationService.GetPathDisplayName(path);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanGoUp));
        await LoadAsync();
        if (restartWatcher && watchGeneration == _watchGeneration)
        {
            StartWatching();
        }
    }

    public async Task GoBackAsync()
    {
        if (!CanGoBack)
        {
            return;
        }

        var restartWatcher = _watchingRequested;
        StopWatching();
        var watchGeneration = _watchGeneration;
        _forwardStack.Push(CurrentPath);
        var previous = _backStack.Pop();
        CurrentPath = previous;
        AddressText = LocalizationService.GetPathDisplayName(previous);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CanGoUp));
        await LoadAsync();
        if (restartWatcher && watchGeneration == _watchGeneration)
        {
            StartWatching();
        }
    }

    public async Task GoForwardAsync()
    {
        if (!CanGoForward)
        {
            return;
        }

        var restartWatcher = _watchingRequested;
        StopWatching();
        var watchGeneration = _watchGeneration;
        _backStack.Push(CurrentPath);
        var next = _forwardStack.Pop();
        CurrentPath = next;
        AddressText = LocalizationService.GetPathDisplayName(next);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CanGoUp));
        await LoadAsync();
        if (restartWatcher && watchGeneration == _watchGeneration)
        {
            StartWatching();
        }
    }

    public async Task GoUpAsync()
    {
        var parent = _fileSystemService.GetParentPath(CurrentPath);
        if (parent is null)
        {
            return;
        }

        await NavigateToAsync(parent);
    }

    public async Task RefreshAsync()
    {
        CancelScheduledAutoRefresh();
        _directoryCacheService.InvalidateDirectory(CurrentPath);
        _folderSizeCacheService.InvalidateDirectory(CurrentPath);
        await LoadAsync(bypassDirectoryCache: true);
    }

    public void RequestFolderSizes(IEnumerable<string> paths)
    {
        if (PathConstants.IsVirtualPath(CurrentPath) || CurrentPath == PathConstants.RecycleBin)
        {
            return;
        }

        var requestedPaths = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (requestedPaths.Length == 0)
        {
            return;
        }

        var misses = new List<string>();
        foreach (var path in requestedPaths)
        {
            var entry = Items.FirstOrDefault(item =>
                item.IsDirectory &&
                !item.IsRecycleBinItem &&
                string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Size is not null)
            {
                continue;
            }

            if (_folderSizeCacheService.TryGet(entry.FullPath, out var cachedSize))
            {
                entry.Size = cachedSize;
                continue;
            }

            misses.Add(entry.FullPath);
        }

        if (misses.Count == 0)
        {
            return;
        }

        EnqueueFolderSizeRequests(misses);
        _ = ProcessFolderSizeQueueAsync(_loadCts?.Token ?? CancellationToken.None, _loadGeneration);
    }

    public void ApplyFolderSize(string path, long size)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        // Caller is responsible for publishing to the shared cache when appropriate.
        var entry = Items.FirstOrDefault(item =>
            item.IsDirectory &&
            string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            entry.Size = size;
        }
    }

    public async Task OnViewModeChangedAsync()
    {
        if (ViewMode == ViewMode.Icons && Items.Count > 0)
        {
            var token = _loadCts?.Token ?? CancellationToken.None;
            await LoadInitialIconViewAssetsAsync(token);
        }
    }

    public void RequestIconViewAssets(IEnumerable<string> paths)
    {
        if (ViewMode != ViewMode.Icons)
        {
            return;
        }

        var requestedPaths = paths
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (requestedPaths.Length == 0)
        {
            return;
        }

        TouchIconAssets(requestedPaths);
        var requestedSet = requestedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _ = LoadIconViewAssetsAsync(
            _loadCts?.Token ?? CancellationToken.None,
            prioritizePaths: requestedSet,
            restrictToPaths: requestedSet);
    }

    public void SetTileIconLogicalSize(double logicalSize)
    {
        if (Math.Abs(_tileIconLogicalSize - logicalSize) < 0.5)
        {
            return;
        }

        _tileIconLogicalSize = logicalSize;
        foreach (var entry in Items)
        {
            entry.TileIcon = null;
        }

        if (ViewMode == ViewMode.Icons && Items.Count > 0)
        {
            _ = LoadInitialIconViewAssetsAsync(_loadCts?.Token ?? CancellationToken.None);
        }
    }

    public async Task ReloadIconViewAssetsAsync()
    {
        if (ViewMode == ViewMode.Icons && Items.Count > 0)
        {
            await LoadInitialIconViewAssetsAsync(_loadCts?.Token ?? CancellationToken.None);
        }
    }

    internal void ReloadTileIconsForDpiChange()
    {
        foreach (var entry in Items)
        {
            entry.TileIcon = null;
            entry.Thumbnail = null;
        }

        if (ViewMode == ViewMode.Icons && Items.Count > 0)
        {
            _ = LoadInitialIconViewAssetsAsync(_loadCts?.Token ?? CancellationToken.None);
        }
    }

    partial void OnFilterTextChanged(string value) => ScheduleFilterReload();

    public async Task LoadAsync(
        bool showLoading = true,
        bool restoreSelection = false,
        bool bypassDirectoryCache = false,
        int? requiredWatchGeneration = null)
    {
        var selectedPaths = restoreSelection
            ? SelectedItems.Select(item => item.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        CancelScheduledFilterReload();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        ClearFolderSizeQueue();
        var loadCts = new CancellationTokenSource();
        _loadCts = loadCts;
        var token = loadCts.Token;
        int loadGeneration;
        lock (_loadLock)
        {
            loadGeneration = ++_loadGeneration;
        }

        try
        {
            if (showLoading)
            {
                IsLoading = true;
                StatusMessage = LocalizationService.Get("Common_Loading");
            }

            var entries = await _fileSystemService.ListDirectoryAsync(
                CurrentPath,
                FilterText,
                token,
                SortField,
                SortAscending,
                bypassDirectoryCache);
            if (!IsLoadCurrent(loadGeneration, token))
            {
                return;
            }

            if (requiredWatchGeneration is int generation &&
                (!_watchingRequested || generation != _watchGeneration))
            {
                return;
            }

            if (!IsLoadCurrent(loadGeneration, token))
            {
                return;
            }

            var existingByPath = Items.ToDictionary(
                item => item.FullPath,
                StringComparer.OrdinalIgnoreCase);

            Items.Clear();

            foreach (var entry in entries)
            {
                if (existingByPath.TryGetValue(entry.FullPath, out var existing))
                {
                    TransferVisuals(
                        existing,
                        entry,
                        forceRefresh => _shellService.GetListIcon(
                            entry.FullPath,
                            entry.IsDirectory,
                            forceRefresh));
                }
                else
                {
                    entry.Icon = _shellService.GetListIcon(entry.FullPath, entry.IsDirectory);
                }

                Items.Add(entry);
            }

            _loadedItemCount = Items.Count;
            _loadedImageCount = Items.Count(e => !e.IsDirectory && PicturesPathHelper.IsImageFile(e.FullPath));
            RecomputeStatusMessage();
            ApplyCachedFolderSizes();
            if (SortField == SortField.Size)
            {
                // ListDirectoryAsync sorted while folder sizes were still null.
                ReorderEntries();
            }

            RequestInitialFolderSizes();

            if (ViewMode == ViewMode.Icons)
            {
                // Populate shell images progressively. Directory navigation should
                // not remain in the loading state while every icon is decoded.
                _ = LoadInitialIconViewAssetsAsync(token);
            }

            OnPropertyChanged(nameof(SelectionStatus));

            if (selectedPaths is not null)
            {
                var survivingPaths = entries
                    .Select(entry => entry.FullPath)
                    .Where(selectedPaths.Contains)
                    .ToList();
                SelectionRestoreRequested?.Invoke(survivingPaths);
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancelled loads.
        }
        catch (Exception ex)
        {
            if (!IsLoadCurrent(loadGeneration, token))
            {
                return;
            }

            Items.Clear();
            StatusMessage = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_loadCts, loadCts) && IsLoadCurrent(loadGeneration, token))
            {
                IsLoading = false;
                RecomputeStatusMessage();
                OnPropertyChanged(nameof(SelectionStatus));
            }
        }
    }

    public void SetSortOptions(SortField sortField, bool sortAscending)
    {
        var changed = SortField != sortField || SortAscending != sortAscending;
        SortField = sortField;
        SortAscending = sortAscending;
        if (changed)
        {
            _ = LoadAsync(showLoading: false, restoreSelection: true);
        }
    }

    public async Task ActivateAsync()
    {
        var hadCachedListing = _directoryCacheService.Contains(CurrentPath);
        StartWatching();
        var generation = _watchGeneration;
        await LoadAsync(
            showLoading: false,
            restoreSelection: true,
            bypassDirectoryCache: hadCachedListing,
            requiredWatchGeneration: generation);
    }

    private bool IsLoadCurrent(int loadGeneration, CancellationToken token)
    {
        lock (_loadLock)
        {
            return !token.IsCancellationRequested && loadGeneration == _loadGeneration;
        }
    }

    public void StartWatching()
    {
        _watchGeneration++;
        _watchingRequested = true;
        RecreateWatcher();
    }

    public void StopWatching()
    {
        _watchGeneration++;
        _watchingRequested = false;
        _loadCts?.Cancel();
        CancelScheduledAutoRefresh();
        CancelScheduledFilterReload();
        DisposeWatcher();
    }

    private void CancelScheduledFilterReload()
    {
        _filterDebounceCts?.Cancel();
        _filterDebounceCts?.Dispose();
        _filterDebounceCts = null;
    }

    private void ScheduleFilterReload()
    {
        CancelScheduledFilterReload();
        _filterDebounceCts = new CancellationTokenSource();
        var token = _filterDebounceCts.Token;
        _ = DebounceFilterReloadAsync(token);
    }

    private async Task DebounceFilterReloadAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(FilterDebounceDelay, token);
            await LoadAsync(showLoading: false, restoreSelection: true);
        }
        catch (OperationCanceledException)
        {
            // A newer filter change replaced this reload.
        }
    }

    private void CancelScheduledAutoRefresh()
    {
        lock (_watchLock)
        {
            _watchDebounceCts?.Cancel();
            _watchDebounceCts?.Dispose();
            _watchDebounceCts = null;
            _changedPaths.Clear();
        }
    }

    private void RecreateWatcher()
    {
        lock (_watcherDisposalLock)
        {
            DisposeWatcher();

            if (!_watchingRequested ||
                PathConstants.IsVirtualPath(CurrentPath) ||
                !Directory.Exists(CurrentPath))
            {
                return;
            }

            try
            {
                var watcher = new FileSystemWatcher(CurrentPath)
                {
                    // Nested writes must invalidate measured folder totals for
                    // displayed child folders even when the listing row is unchanged.
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName |
                                   NotifyFilters.DirectoryName |
                                   NotifyFilters.LastWrite |
                                   NotifyFilters.Size,
                    Filter = "*",
                    EnableRaisingEvents = false
                };

                watcher.Created += Watcher_Changed;
                watcher.Changed += Watcher_Changed;
                watcher.Deleted += Watcher_Changed;
                watcher.Renamed += Watcher_Renamed;
                watcher.Error += Watcher_Error;
                _watcher = watcher;
                watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TabViewModel] Failed to create FileSystemWatcher for {CurrentPath}: {ex.Message}");
                DisposeWatcher();
            }
        }
    }

    private void Watcher_Changed(object sender, FileSystemEventArgs e)
    {
        if (ReferenceEquals(sender, _watcher))
        {
            ScheduleAutoRefresh(e.FullPath);
        }
    }

    private void Watcher_Renamed(object sender, RenamedEventArgs e)
    {
        if (ReferenceEquals(sender, _watcher))
        {
            ScheduleAutoRefresh(e.FullPath, e.OldFullPath);
        }
    }

    private void Watcher_Error(object sender, ErrorEventArgs e)
    {
        if (!ReferenceEquals(sender, _watcher))
        {
            return;
        }

        DisposeWatcher();
        ScheduleAutoRefresh();
    }

    private void ScheduleAutoRefresh(params string[] paths)
    {
        if (!_watchingRequested)
        {
            return;
        }

        CancellationToken token;
        lock (_watchLock)
        {
            foreach (var path in paths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    _changedPaths.Add(path);
                }
            }

            _watchDebounceCts?.Cancel();
            _watchDebounceCts?.Dispose();
            _watchDebounceCts = new CancellationTokenSource();
            token = _watchDebounceCts.Token;
        }

        _ = DebounceAutoRefreshAsync(token);
    }

    private async Task DebounceAutoRefreshAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(WatchDebounceDelay, token);

            string[] changedPaths;
            lock (_watchLock)
            {
                token.ThrowIfCancellationRequested();
                changedPaths = _changedPaths.ToArray();
                _changedPaths.Clear();
            }

            await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                if (!_watchingRequested || token.IsCancellationRequested)
                {
                    return;
                }

                var directChanges = changedPaths
                    .Where(path => !string.IsNullOrWhiteSpace(path) && IsDirectChild(path))
                    .ToArray();

                InvalidateFolderSizesForChanges(changedPaths);

                if (directChanges.Length > 0)
                {
                    if (PicturesPathHelper.IsUnderPictures(CurrentPath))
                    {
                        await RefreshChangedEntriesAsync(directChanges, token);
                    }
                    else
                    {
                        _directoryCacheService.InvalidateDirectory(CurrentPath);
                        _folderSizeCacheService.InvalidateDirectory(CurrentPath);
                        await LoadAsync(showLoading: false, restoreSelection: true);
                    }
                }

                if (_watcher is null && _watchingRequested)
                {
                    RecreateWatcher();
                }
            }).Task.Unwrap();
        }
        catch (OperationCanceledException)
        {
            // A newer file-system event replaced this refresh.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TabViewModel] Auto-refresh failed for {CurrentPath}: {ex.Message}");
        }
    }

    private void DisposeWatcher()
    {
        lock (_watcherDisposalLock)
        {
            var watcher = Interlocked.Exchange(ref _watcher, null);
            if (watcher is null)
            {
                return;
            }

            watcher.EnableRaisingEvents = false;
            watcher.Created -= Watcher_Changed;
            watcher.Changed -= Watcher_Changed;
            watcher.Deleted -= Watcher_Changed;
            watcher.Renamed -= Watcher_Renamed;
            watcher.Error -= Watcher_Error;
            watcher.Dispose();
        }
    }

    private async Task RefreshChangedEntriesAsync(string[] changedPaths, CancellationToken token)
    {
        var selectedPaths = SelectedItems
            .Select(item => item.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refreshedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in changedPaths)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path) || !IsDirectChild(path))
            {
                continue;
            }

            _directoryCacheService.InvalidateForPath(path);
            _folderSizeCacheService.InvalidateForPath(path);

            if (!File.Exists(path) && !Directory.Exists(path))
            {
                removedPaths.Add(path);
                continue;
            }

            refreshedPaths.Add(path);
        }

        if (removedPaths.Count > 0)
        {
            RemoveEntries(removedPaths);
        }

        foreach (var path in refreshedPaths)
        {
            token.ThrowIfCancellationRequested();
            var entry = _fileSystemService.TryGetEntry(path);
            if (entry is null)
            {
                continue;
            }

            if (!MatchesCurrentFilter(entry))
            {
                removedPaths.Add(path);
                continue;
            }

            var existing = FindExistingEntry(path);
            if (existing is not null)
            {
                ReplaceEntry(existing, entry);
                continue;
            }

            entry.Icon = _shellService.GetListIcon(entry.FullPath, entry.IsDirectory);
            Items.Add(entry);
        }

        if (removedPaths.Count > 0)
        {
            RemoveEntries(removedPaths);
        }

        token.ThrowIfCancellationRequested();
        ReorderEntries();
        _loadedItemCount = Items.Count;
        _loadedImageCount = Items.Count(e => !e.IsDirectory && PicturesPathHelper.IsImageFile(e.FullPath));
        RecomputeStatusMessage();
        OnPropertyChanged(nameof(SelectionStatus));
        SelectionRestoreRequested?.Invoke(
            Items.Select(item => item.FullPath).Where(selectedPaths.Contains).ToList());

        if (ViewMode == ViewMode.Icons && refreshedPaths.Count > 0)
        {
            var prioritizePaths = refreshedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
            await LoadIconViewAssetsAsync(
                token,
                prioritizePaths: prioritizePaths,
                restrictToPaths: prioritizePaths);
        }
    }

    private bool IsDirectChild(string path)
    {
        var parent = Path.GetDirectoryName(path);
        return string.Equals(parent, CurrentPath, StringComparison.OrdinalIgnoreCase);
    }

    private bool MatchesCurrentFilter(FileSystemEntry entry)
    {
        if (string.IsNullOrWhiteSpace(FilterText))
        {
            return true;
        }

        return entry.Name.Contains(FilterText.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private FileSystemEntry? FindExistingEntry(string fullPath) =>
        Items.FirstOrDefault(item => string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase));

    private void RemoveEntries(IEnumerable<string> paths)
    {
        var pathSet = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (pathSet.Contains(Items[i].FullPath))
            {
                Items.RemoveAt(i);
            }
        }
    }

    private void ReplaceEntry(FileSystemEntry existing, FileSystemEntry updated)
    {
        var index = Items.IndexOf(existing);
        if (index < 0)
        {
            return;
        }

        TransferVisuals(
            existing,
            updated,
            forceRefresh => _shellService.GetListIcon(
                updated.FullPath,
                updated.IsDirectory,
                forceRefresh));

        Items[index] = updated;
    }

    internal static void TransferVisuals(
        FileSystemEntry existing,
        FileSystemEntry updated,
        Func<bool, System.Windows.Media.ImageSource?> loadIcon)
    {
        // Folder Size is filled lazily and is not authoritative listing metadata.
        var metadataUnchanged =
            existing.Modified == updated.Modified &&
            (existing.IsDirectory || existing.Size == updated.Size);

        if (!metadataUnchanged)
        {
            updated.Icon = loadIcon(true);
            updated.TileIcon = null;
            updated.Thumbnail = null;
            return;
        }

        updated.Icon = existing.Icon ?? loadIcon(false);
        updated.TileIcon = existing.TileIcon;
        updated.Thumbnail = existing.Thumbnail;
    }

    private void ReorderEntries()
    {
        var sorted = FileSystemEntrySorter.SortToList(Items, SortField, SortAscending);
        if (Items.Select(item => item.FullPath).SequenceEqual(
                sorted.Select(item => item.FullPath),
                StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Items.Clear();
        foreach (var item in sorted)
        {
            Items.Add(item);
        }
    }

    private Task LoadInitialIconViewAssetsAsync(CancellationToken token)
    {
        var initialPaths = Items
            .Take(InitialIconAssetCount)
            .Select(entry => entry.FullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        TouchIconAssets(initialPaths);
        return LoadIconViewAssetsAsync(token, initialPaths, initialPaths);
    }

    private async Task LoadIconViewAssetsAsync(
        CancellationToken token,
        IReadOnlySet<string>? prioritizePaths = null,
        IReadOnlySet<string>? restrictToPaths = null)
    {
        await _iconLoadGate.WaitAsync(token);
        try
        {
            var entries = Items
                .Where(entry => restrictToPaths is null || restrictToPaths.Contains(entry.FullPath))
                .Select((entry, index) => (entry, index))
                .OrderByDescending(x => prioritizePaths?.Contains(x.entry.FullPath) == true)
                .ThenBy(x => x.index)
                .Select(x => x.entry)
                .ToList();

            var thumbnailTask = LoadThumbnailsBoundedAsync(entries, token, prioritizePaths);
            var tileIconTask = LoadTileIconsBoundedAsync(entries, token, prioritizePaths);
            await Task.WhenAll(thumbnailTask, tileIconTask);
        }
        catch (OperationCanceledException)
        {
            // A newer navigation/load owns the icon queue now.
        }
        finally
        {
            _iconLoadGate.Release();
            OnPropertyChanged(nameof(SelectionStatus));
        }
    }

    private void TouchIconAssets(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (_iconAssetNodes.Remove(path, out var existingNode))
            {
                _iconAssetLru.Remove(existingNode);
            }

            var node = _iconAssetLru.AddLast(path);
            _iconAssetNodes[path] = node;
        }

        while (_iconAssetLru.Count > MaxRetainedIconAssets)
        {
            var oldest = _iconAssetLru.First;
            if (oldest is null)
            {
                break;
            }

            _iconAssetLru.RemoveFirst();
            _iconAssetNodes.Remove(oldest.Value);
            var entry = Items.FirstOrDefault(
                item => string.Equals(item.FullPath, oldest.Value, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                entry.Thumbnail = null;
                entry.TileIcon = null;
            }
        }
    }

    private async Task LoadSingleTileIconAsync(FileSystemEntry entry, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var tileIcon = await Task.Run(
                () => _shellService.GetTileIcon(entry.FullPath, entry.IsDirectory, _tileIconLogicalSize),
                token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            await Application.Current.Dispatcher.InvokeAsync(() => entry.TileIcon = tileIcon);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancelled loads.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TabViewModel] Failed to load tile icon for {entry.FullPath}: {ex.Message}");
        }
    }

    private async Task LoadTileIconsBoundedAsync(
        IReadOnlyList<FileSystemEntry> orderedEntries,
        CancellationToken token,
        IReadOnlySet<string>? prioritizePaths = null)
    {
        var channel = Channel.CreateBounded<FileSystemEntry>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false
        });

        var producer = Task.Run(async () =>
        {
            foreach (var entry in orderedEntries
                .Where(entry => !PicturesPathHelper.IsImageFile(entry.FullPath))
                .Where(entry => entry.TileIcon is null || prioritizePaths?.Contains(entry.FullPath) == true)
                .OrderByDescending(entry => prioritizePaths?.Contains(entry.FullPath) == true))
            {
                await channel.Writer.WriteAsync(entry, token);
            }

            channel.Writer.TryComplete();
        }, token);

        var workers = Enumerable.Range(0, TileIconWorkerCount).Select(_ => Task.Run(async () =>
        {
            await foreach (var entry in channel.Reader.ReadAllAsync(token))
            {
                await LoadSingleTileIconAsync(entry, token);
            }
        }, token)).ToArray();

        try
        {
            await Task.WhenAll(workers.Prepend(producer));
        }
        finally
        {
            channel.Writer.TryComplete();
        }
    }

    private async Task LoadThumbnailsBoundedAsync(
        IReadOnlyList<FileSystemEntry> orderedEntries,
        CancellationToken token,
        IReadOnlySet<string>? prioritizePaths = null)
    {
        var channel = Channel.CreateBounded<FileSystemEntry>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = true,
            SingleReader = false
        });

        var producer = Task.Run(async () =>
        {
            foreach (var entry in orderedEntries
            .Where(entry => !entry.IsDirectory && PicturesPathHelper.IsImageFile(entry.FullPath))
            .OrderByDescending(entry => prioritizePaths?.Contains(entry.FullPath) == true)
            .ThenByDescending(entry => entry.Modified ?? DateTime.MinValue))
            {
                await channel.Writer.WriteAsync(entry, token);
            }

            channel.Writer.TryComplete();
        }, token);

        var workers = Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            await foreach (var entry in channel.Reader.ReadAllAsync(token))
            {
                await LoadSingleThumbnailAsync(
                    entry,
                    token,
                    retryIfMissing: prioritizePaths?.Contains(entry.FullPath) == true);
            }
        }, token)).ToArray();

        try
        {
            await Task.WhenAll(workers.Prepend(producer));
        }
        finally
        {
            channel.Writer.TryComplete();
        }
    }

    private async Task LoadSingleThumbnailAsync(
        FileSystemEntry entry,
        CancellationToken token,
        bool retryIfMissing)
    {
        if (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            if (entry.Thumbnail is not null && !retryIfMissing)
            {
                return;
            }

            var thumbnail = await _thumbnailService.GetThumbnailAsync(
                entry.FullPath,
                token,
                retryIfMissing: retryIfMissing);
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (thumbnail is not null)
            {
                await Application.Current.Dispatcher.InvokeAsync(() => entry.Thumbnail = thumbnail);
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore cancelled loads.
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TabViewModel] Failed to load thumbnail for {entry.FullPath}: {ex.Message}");
        }
    }

    public void RefreshLocalization()
    {
        if (PathConstants.IsVirtualPath(CurrentPath))
        {
            AddressText = LocalizationService.GetPathDisplayName(CurrentPath);
            _ = LoadAsync(showLoading: false, restoreSelection: true);
        }

        RecomputeStatusMessage();
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SelectionStatus));
        NotifyEntryDisplayChanged(Items);
    }

    private static void NotifyEntryDisplayChanged(IEnumerable<FileSystemEntry> entries)
    {
        foreach (var entry in entries)
        {
            entry.NotifyDisplayChanged();
        }
    }

    private void RecomputeStatusMessage()
    {
        if (IsLoading)
        {
            StatusMessage = LocalizationService.Get("Common_Loading");
            return;
        }

        if (PicturesPathHelper.IsUnderPictures(CurrentPath) && _loadedImageCount > 0)
        {
            StatusMessage = LocalizationService.Get("Status_ItemCountWithImages", _loadedItemCount, _loadedImageCount);
        }
        else if (_loadedItemCount > 0 || !string.IsNullOrEmpty(StatusMessage))
        {
            StatusMessage = LocalizationService.Get("Status_ItemCount", _loadedItemCount);
        }
    }

    public void CancelPendingLoad()
    {
        StopWatching();
        CancelScheduledFilterReload();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        ClearFolderSizeQueue();
        _iconAssetLru.Clear();
        _iconAssetNodes.Clear();
        foreach (var entry in Items)
        {
            entry.Thumbnail = null;
            entry.TileIcon = null;
        }
    }

    private void ApplyCachedFolderSizes()
    {
        foreach (var entry in Items)
        {
            if (!entry.IsDirectory || entry.IsRecycleBinItem || entry.Size is not null)
            {
                continue;
            }

            if (_folderSizeCacheService.TryGet(entry.FullPath, out var cachedSize))
            {
                entry.Size = cachedSize;
            }
        }
    }

    private void RequestInitialFolderSizes()
    {
        if (PathConstants.IsVirtualPath(CurrentPath))
        {
            return;
        }

        var initialPaths = Items
            .Where(entry => entry.IsDirectory && !entry.IsRecycleBinItem && entry.Size is null)
            .Take(InitialFolderSizeCount)
            .Select(entry => entry.FullPath)
            .ToArray();
        RequestFolderSizes(initialPaths);
    }

    private void EnqueueFolderSizeRequests(IEnumerable<string> paths)
    {
        lock (_folderSizeQueueLock)
        {
            foreach (var path in paths)
            {
                if (_folderSizeQueued.Contains(path) || _folderSizeInFlight.Contains(path))
                {
                    continue;
                }

                _folderSizeQueue.Enqueue(path);
                _folderSizeQueued.Add(path);
            }
        }
    }

    private void ClearFolderSizeQueue()
    {
        lock (_folderSizeQueueLock)
        {
            _folderSizeQueue.Clear();
            _folderSizeQueued.Clear();
            _folderSizeInFlight.Clear();
        }
    }

    private async Task ProcessFolderSizeQueueAsync(CancellationToken token, int loadGeneration)
    {
        if (!await _folderSizeGate.WaitAsync(0, token))
        {
            return;
        }

        try
        {
            while (IsLoadCurrent(loadGeneration, token))
            {
                string? path;
                lock (_folderSizeQueueLock)
                {
                    if (_folderSizeQueue.Count == 0)
                    {
                        return;
                    }

                    path = _folderSizeQueue.Dequeue();
                    _folderSizeQueued.Remove(path);
                    _folderSizeInFlight.Add(path);
                }

                try
                {
                    var shouldMeasure = false;
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        shouldMeasure = ShouldMeasureFolder(path, loadGeneration, token);
                    });
                    if (!shouldMeasure)
                    {
                        continue;
                    }

                    var cacheVersion = _folderSizeCacheService.Version;
                    var size = await Task.Run(
                        () => _fileSystemService.GetDirectorySize(path, token),
                        token);
                    if (!IsLoadCurrent(loadGeneration, token))
                    {
                        return;
                    }

                    if (!_folderSizeCacheService.TrySet(path, size, cacheVersion))
                    {
                        continue;
                    }

                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (!IsLoadCurrent(loadGeneration, token))
                        {
                            return;
                        }

                        var entry = Items.FirstOrDefault(item =>
                            item.IsDirectory &&
                            string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
                        if (entry is not null)
                        {
                            entry.Size = size;
                        }
                    });
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    _folderSizeCacheService.InvalidateForPath(path);
                }
                catch (IOException)
                {
                    // Skip folders that become inaccessible while scanning.
                }
                catch (UnauthorizedAccessException)
                {
                    // Skip folders that cannot be enumerated.
                }
                finally
                {
                    lock (_folderSizeQueueLock)
                    {
                        _folderSizeInFlight.Remove(path);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer navigation/load owns the folder-size queue now.
        }
        finally
        {
            _folderSizeGate.Release();
            HandOffFolderSizeQueue();
        }
    }

    private void HandOffFolderSizeQueue()
    {
        bool hasPending;
        lock (_folderSizeQueueLock)
        {
            hasPending = _folderSizeQueue.Count > 0;
        }

        if (!hasPending)
        {
            return;
        }

        var currentToken = _loadCts?.Token ?? CancellationToken.None;
        if (currentToken.IsCancellationRequested)
        {
            return;
        }

        int currentGeneration;
        lock (_loadLock)
        {
            currentGeneration = _loadGeneration;
        }

        _ = ProcessFolderSizeQueueAsync(currentToken, currentGeneration);
    }

    private void InvalidateFolderSizesForChanges(IEnumerable<string> changedPaths)
    {
        var foldersToRemeasure = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in changedPaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            _folderSizeCacheService.InvalidateForPath(path);
            if (TryGetDisplayedChildFolder(path, out var folderPath))
            {
                foldersToRemeasure.Add(folderPath);
            }
        }

        if (foldersToRemeasure.Count == 0)
        {
            return;
        }

        foreach (var folderPath in foldersToRemeasure)
        {
            var entry = FindExistingEntry(folderPath);
            if (entry is { IsDirectory: true })
            {
                entry.Size = null;
            }
        }

        RequestFolderSizes(foldersToRemeasure);
    }

    private bool TryGetDisplayedChildFolder(string path, out string folderPath)
    {
        folderPath = string.Empty;
        if (PathConstants.IsVirtualPath(CurrentPath) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (!FolderSizeCacheService.TryNormalize(CurrentPath, out var currentPath))
            {
                return false;
            }

            var fullPath = Path.GetFullPath(path);
            var prefix = currentPath.EndsWith(Path.DirectorySeparatorChar) ||
                         currentPath.EndsWith(Path.AltDirectorySeparatorChar)
                ? currentPath
                : currentPath + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var relative = fullPath[prefix.Length..];
            var separatorIndex = relative.IndexOfAny([
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar
            ]);
            var childName = separatorIndex >= 0 ? relative[..separatorIndex] : relative;
            if (string.IsNullOrWhiteSpace(childName))
            {
                return false;
            }

            folderPath = Path.Combine(currentPath, childName);
            var entry = FindExistingEntry(folderPath);
            return entry is { IsDirectory: true };
        }
        catch
        {
            return false;
        }
    }

    private bool ShouldMeasureFolder(string path, int loadGeneration, CancellationToken token)
    {
        if (!IsLoadCurrent(loadGeneration, token))
        {
            return false;
        }

        var entry = Items.FirstOrDefault(item =>
            item.IsDirectory &&
            !item.IsRecycleBinItem &&
            string.Equals(item.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (entry is null || entry.Size is not null)
        {
            return false;
        }

        if (_folderSizeCacheService.TryGet(path, out var cachedSize))
        {
            entry.Size = cachedSize;
            return false;
        }

        return true;
    }
}
