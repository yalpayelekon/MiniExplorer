using System.IO;
using MiniExplorer.Helpers;

namespace MiniExplorer.Services;

public sealed class FolderSizeCacheService
{
    private const int DefaultCapacity = 256;

    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _cache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<CacheEntry> _lru = new();
    private readonly object _lock = new();
    private readonly int _capacity;
    private long _version;

    public FolderSizeCacheService(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _cache.Count;
            }
        }
    }

    public long Version
    {
        get
        {
            lock (_lock)
            {
                return _version;
            }
        }
    }

    public bool TryGet(string path, out long size)
    {
        size = 0;
        if (!TryNormalize(path, out var key))
        {
            return false;
        }

        lock (_lock)
        {
            if (!_cache.TryGetValue(key, out var node))
            {
                return false;
            }

            Touch(node);
            size = node.Value.Size;
            return true;
        }
    }

    public void Set(string path, long size)
    {
        if (!TryNormalize(path, out var key))
        {
            return;
        }

        lock (_lock)
        {
            SetCore(key, size);
        }
    }

    public bool TrySet(string path, long size, long expectedVersion)
    {
        if (!TryNormalize(path, out var key))
        {
            return false;
        }

        lock (_lock)
        {
            if (_version != expectedVersion)
            {
                return false;
            }

            SetCore(key, size);
            return true;
        }
    }

    public void InvalidateDirectory(string directoryPath)
    {
        if (!TryNormalize(directoryPath, out var key))
        {
            return;
        }

        lock (_lock)
        {
            _version++;
            RemoveExact(key);

            var prefix = GetDescendantPrefix(key);
            var toRemove = _cache.Keys
                .Where(cached => cached.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var cached in toRemove)
            {
                RemoveExact(cached);
            }
        }
    }

    public void InvalidateForPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || PathConstants.IsVirtualPath(path))
        {
            return;
        }

        string? current;
        try
        {
            current = IsDriveRootPath(path)
                ? Path.GetPathRoot(Path.GetFullPath(EnsureDriveRoot(path)))
                : Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        catch
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(current))
        {
            return;
        }

        lock (_lock)
        {
            _version++;
            while (!string.IsNullOrWhiteSpace(current))
            {
                if (TryNormalize(current, out var key))
                {
                    RemoveExact(key);
                }

                if (IsDriveRootPath(current))
                {
                    break;
                }

                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrWhiteSpace(parent) ||
                    string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                current = parent;
            }
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _version++;
            _cache.Clear();
            _lru.Clear();
        }
    }

    private void SetCore(string key, long size)
    {
        if (_cache.TryGetValue(key, out var existing))
        {
            _lru.Remove(existing);
            existing.Value = new CacheEntry(key, size);
            _lru.AddLast(existing);
            return;
        }

        var node = _lru.AddLast(new CacheEntry(key, size));
        _cache[key] = node;
        EvictIfNeeded();
    }

    private void EvictIfNeeded()
    {
        while (_cache.Count > _capacity && _lru.First is { } oldest)
        {
            _lru.RemoveFirst();
            _cache.Remove(oldest.Value.Key);
        }
    }

    private void Touch(LinkedListNode<CacheEntry> node)
    {
        _lru.Remove(node);
        _lru.AddLast(node);
    }

    private void RemoveExact(string key)
    {
        if (_cache.Remove(key, out var node))
        {
            _lru.Remove(node);
        }
    }

    private static string GetDescendantPrefix(string key) =>
        key.EndsWith(Path.DirectorySeparatorChar) || key.EndsWith(Path.AltDirectorySeparatorChar)
            ? key
            : key + Path.DirectorySeparatorChar;

    internal static bool TryNormalize(string path, out string key)
    {
        key = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || PathConstants.IsVirtualPath(path))
        {
            return false;
        }

        try
        {
            if (IsDriveRootPath(path))
            {
                var root = Path.GetPathRoot(Path.GetFullPath(EnsureDriveRoot(path)));
                if (string.IsNullOrWhiteSpace(root))
                {
                    return false;
                }

                key = root;
                return true;
            }

            key = Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return !string.IsNullOrWhiteSpace(key);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDriveRootPath(string path)
    {
        try
        {
            var full = Path.GetFullPath(EnsureDriveRoot(path));
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            var normalizedPath = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string EnsureDriveRoot(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 2 && trimmed[1] == Path.VolumeSeparatorChar)
        {
            return trimmed + Path.DirectorySeparatorChar;
        }

        return trimmed;
    }

    private sealed record CacheEntry(string Key, long Size);
}
