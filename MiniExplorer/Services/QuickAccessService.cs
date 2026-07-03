using System.IO;
using System.Text.Json;
using MiniExplorer.Helpers;

namespace MiniExplorer.Services;

public sealed class QuickAccessService
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private readonly string _storagePath;
    private readonly List<string> _pinnedPaths = [];

    public event Action? Changed;

    public QuickAccessService()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MiniExplorer");
        Directory.CreateDirectory(directory);
        _storagePath = Path.Combine(directory, "quickaccess.json");
        Load();
    }

    public IReadOnlyList<string> GetPinnedPaths() => _pinnedPaths.ToList();

    public bool IsPinned(string path) =>
        _pinnedPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    public void Pin(string path)
    {
        if (_pinnedPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _pinnedPaths.Add(path);
        Save();
        Changed?.Invoke();
    }

    public void Unpin(string path)
    {
        var removed = _pinnedPaths.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        Save();
        Changed?.Invoke();
    }

    private void Load()
    {
        try
        {
            var items = JsonFileHelper.Read<List<string>>(_storagePath) ?? [];
            _pinnedPaths.Clear();
            _pinnedPaths.AddRange(items.Where(Directory.Exists));
        }
        catch
        {
            _pinnedPaths.Clear();
        }
    }

    private void Save() =>
        JsonFileHelper.Write(_storagePath, _pinnedPaths, SerializerOptions);
}
