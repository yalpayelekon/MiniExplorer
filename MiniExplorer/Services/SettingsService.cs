using System.Text.Json;
using MiniExplorer.Helpers;
using MiniExplorer.Models;

namespace MiniExplorer.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };
    private readonly string _storagePath;

    public SettingsService()
    {
        _storagePath = PathConstants.GetAppDataFilePath("settings.json");
    }

    public AppSettings Load() =>
        JsonFileHelper.ReadOrDefault(_storagePath, static () => new AppSettings());

    public void Save(AppSettings settings) =>
        JsonFileHelper.Write(_storagePath, settings, SerializerOptions);
}
