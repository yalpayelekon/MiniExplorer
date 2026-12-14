using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using MiniExplorer.Helpers;
using MiniExplorer.Localization;
using MiniExplorer.Models;
using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Common;
using SharpCompress.Readers;
using VB = Microsoft.VisualBasic.FileIO;

namespace MiniExplorer.Services;

public sealed class FileSystemService
{
    private const int NotSameDeviceHResult = unchecked((int)0x80070011);

    private readonly DirectoryCacheService? _directoryCache;

    public FileSystemService(DirectoryCacheService? directoryCache = null)
    {
        _directoryCache = directoryCache;
    }

    public IReadOnlyList<FileSystemEntry> GetDrives()
    {
        return DriveInfo.GetDrives()
            .Where(d => d.IsReady)
            .Select(d => new FileSystemEntry
            {
                FullPath = d.RootDirectory.FullName,
                Name = string.IsNullOrWhiteSpace(d.VolumeLabel)
                    ? LocalizationService.Get("Error_LocalDisk", d.Name.TrimEnd('\\'))
                    : $"{d.VolumeLabel} ({d.Name.TrimEnd('\\')})",
                IsDirectory = true,
                Modified = null,
                Size = null
            })
            .ToList();
    }

    public async Task<IReadOnlyList<FileSystemEntry>> ListDirectoryAsync(
        string path,
        string? filter,
        CancellationToken cancellationToken,
        SortField sortField = SortField.Name,
        bool sortAscending = true,
        bool bypassCache = false)
    {
        if (path == PathConstants.ThisPc)
        {
            return await Task.Run(() => GetDrives(), cancellationToken);
        }

        if (path == PathConstants.RecycleBin)
        {
            return await Task.Run(
                () => ApplyFilterAndSorting(GetRecycleBinItems(), filter, sortField, sortAscending),
                cancellationToken);
        }

        if (!bypassCache && _directoryCache?.TryGet(path, out var cached) == true)
        {
            return await Task.Run(
                () => ApplyFilterAndSorting(cached, filter, sortField, sortAscending)
                    .Select(CloneEntry)
                    .ToList(),
                cancellationToken);
        }

        return await Task.Run(() =>
        {
            var entries = new List<FileSystemEntry>();
            var directory = new DirectoryInfo(path);

            foreach (var dir in directory.EnumerateDirectories())
            {
                cancellationToken.ThrowIfCancellationRequested();
                DateTime? modified = null;
                try
                {
                    modified = dir.LastWriteTime;
                }
                catch (IOException)
                {
                    // Ignore inaccessible metadata.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore inaccessible metadata.
                }

                entries.Add(new FileSystemEntry
                {
                    FullPath = dir.FullName,
                    Name = dir.Name,
                    IsDirectory = true,
                    Modified = modified
                });
            }

            foreach (var file in directory.EnumerateFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                long? size = null;
                DateTime? modified = null;
                try
                {
                    size = file.Length;
                    modified = file.LastWriteTime;
                }
                catch (IOException)
                {
                    // Ignore inaccessible metadata.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore inaccessible metadata.
                }

                entries.Add(new FileSystemEntry
                {
                    FullPath = file.FullName,
                    Name = file.Name,
                    IsDirectory = false,
                    Extension = file.Extension,
                    Size = size,
                    Modified = modified
                });
            }

            _directoryCache?.Set(path, entries);
            return ApplyFilterAndSorting(entries, filter, sortField, sortAscending);
        }, cancellationToken);
    }

    private static IReadOnlyList<FileSystemEntry> ApplyFilterAndSorting(
        IReadOnlyList<FileSystemEntry> entries,
        string? filter,
        SortField sortField,
        bool sortAscending)
    {
        var filtered = string.IsNullOrWhiteSpace(filter)
            ? entries
            : entries.Where(entry => MatchesFilter(entry.Name, filter)).ToList();
        return ApplySorting(filtered, sortField, sortAscending);
    }

    private static FileSystemEntry CloneEntry(FileSystemEntry entry) => new()
    {
        FullPath = entry.FullPath,
        Name = entry.Name,
        IsDirectory = entry.IsDirectory,
        IsRecycleBinItem = entry.IsRecycleBinItem,
        Size = entry.Size,
        Modified = entry.Modified,
        Extension = entry.Extension
    };

    public FileSystemEntry? TryGetEntry(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                var dir = new DirectoryInfo(path);
                DateTime? modified = null;
                try
                {
                    modified = dir.LastWriteTime;
                }
                catch (IOException)
                {
                    // Ignore inaccessible metadata.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore inaccessible metadata.
                }

                return new FileSystemEntry
                {
                    FullPath = dir.FullName,
                    Name = dir.Name,
                    IsDirectory = true,
                    Modified = modified
                };
            }

            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                long? size = null;
                DateTime? modified = null;
                try
                {
                    size = file.Length;
                    modified = file.LastWriteTime;
                }
                catch (IOException)
                {
                    // Ignore inaccessible metadata.
                }
                catch (UnauthorizedAccessException)
                {
                    // Ignore inaccessible metadata.
                }

                return new FileSystemEntry
                {
                    FullPath = file.FullName,
                    Name = file.Name,
                    IsDirectory = false,
                    Extension = file.Extension,
                    Size = size,
                    Modified = modified
                };
            }
        }
        catch (IOException)
        {
            // Ignore inaccessible paths.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore inaccessible paths.
        }

        return null;
    }

    public long GetDirectorySize(string path, CancellationToken cancellationToken = default)
    {
        long totalSize = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        cancellationToken.ThrowIfCancellationRequested();
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                totalSize += file.Length;
            }
            catch (IOException)
            {
                // Ignore files that disappear or become unavailable while scanning.
            }
            catch (UnauthorizedAccessException)
            {
                // Ignore files that cannot be read.
            }
        }

        return totalSize;
    }

    private static IReadOnlyList<FileSystemEntry> ApplySorting(
        IReadOnlyList<FileSystemEntry> entries,
        SortField sortField,
        bool sortAscending)
    {
        var list = entries as List<FileSystemEntry> ?? entries.ToList();
        FileSystemEntrySorter.Sort(list, sortField, sortAscending);
        return list;
    }

    public void Rename(string path, string newName)
    {
        var trimmedName = newName.Trim();
        ValidateItemName(trimmedName);

        var parent = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException(LocalizationService.Get("Error_InvalidPath"));
        var destination = Path.GetFullPath(Path.Combine(parent, trimmedName));

        if (!FilePathHelper.IsDirectChildPath(parent, destination))
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_InvalidDestination"));
        }

        if (Directory.Exists(path))
        {
            Directory.Move(path, destination);
            return;
        }

        File.Move(path, destination);
    }

    public string CreateFile(string directoryPath, string name)
    {
        var path = GetNewItemPath(directoryPath, name);
        using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
        }

        _directoryCache?.InvalidateDirectory(directoryPath);
        return path;
    }

    public string CreateFolder(string directoryPath, string name)
    {
        var path = GetNewItemPath(directoryPath, name);
        Directory.CreateDirectory(path);
        _directoryCache?.InvalidateDirectory(directoryPath);
        return path;
    }

    public void CopyItems(
        IEnumerable<string> sourcePaths,
        string destinationDirectory,
        bool move,
        Func<string, FileConflictAction>? onConflict = null)
    {
        foreach (var sourcePath in sourcePaths)
        {
            var normalizedSourcePath = FilePathHelper.NormalizeDirectoryPath(sourcePath);
            var name = Path.GetFileName(normalizedSourcePath);
            if (name.Length == 0)
            {
                throw new InvalidOperationException(LocalizationService.Get("Error_InvalidPath"));
            }

            var destinationPath = Path.GetFullPath(Path.Combine(destinationDirectory, name));
            if (move && string.Equals(normalizedSourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var conflict = File.Exists(destinationPath) || Directory.Exists(destinationPath);
            if (conflict)
            {
                var action = onConflict?.Invoke(name) ?? FileConflictAction.Rename;
                if (action == FileConflictAction.Skip)
                {
                    continue;
                }

                if (action == FileConflictAction.Rename)
                {
                    destinationPath = Path.GetFullPath(GetUniqueDestinationPath(destinationDirectory, name));
                    conflict = false;
                }
            }

            if (Directory.Exists(normalizedSourcePath))
            {
                var replace = conflict && Directory.Exists(destinationPath);
                if (FilePathHelper.IsInsideDirectory(destinationPath, normalizedSourcePath))
                {
                    throw new InvalidOperationException(LocalizationService.Get(
                        move ? "Error_CannotMoveIntoSelf" : "Error_CannotCopyIntoSelf"));
                }

                if (replace && FilePathHelper.IsInsideDirectory(normalizedSourcePath, destinationPath))
                {
                    throw new InvalidOperationException(LocalizationService.Get("Error_CannotReplaceSourceParent"));
                }

                TransferDirectory(normalizedSourcePath, destinationPath, move, replace);
                continue;
            }

            if (move)
            {
                if (conflict && File.Exists(destinationPath))
                {
                    File.Delete(destinationPath);
                }

                File.Move(normalizedSourcePath, destinationPath);
            }
            else
            {
                File.Copy(normalizedSourcePath, destinationPath, overwrite: conflict);
            }
        }
    }

    public void DeleteToRecycleBin(IEnumerable<string> paths)
    {
        DeletePaths(paths, VB.RecycleOption.SendToRecycleBin);
    }

    public void DeletePermanently(IEnumerable<string> paths)
    {
        DeletePaths(paths, VB.RecycleOption.DeletePermanently);
    }

    private static void DeletePaths(IEnumerable<string> paths, VB.RecycleOption recycleOption)
    {
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                VB.FileSystem.DeleteDirectory(
                    path,
                    VB.UIOption.OnlyErrorDialogs,
                    recycleOption);
                continue;
            }

            VB.FileSystem.DeleteFile(
                path,
                VB.UIOption.OnlyErrorDialogs,
                recycleOption);
        }
    }

    public string CreateZip(
        IReadOnlyList<string> sourcePaths,
        string destinationDirectory,
        string archiveBaseName)
    {
        if (sourcePaths.Count == 0)
        {
            throw new ArgumentException("At least one source path is required.", nameof(sourcePaths));
        }

        if (!Directory.Exists(destinationDirectory))
        {
            throw new DirectoryNotFoundException(LocalizationService.Get("Error_FolderNotFound"));
        }

        var archiveName = $"{archiveBaseName}.zip";
        ValidateItemName(archiveName);
        var archivePath = GetUniqueDestinationPath(destinationDirectory, archiveName);
        var temporaryPath = Path.Combine(destinationDirectory, $".{Guid.NewGuid():N}.tmp");

        try
        {
            using (var archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
            {
                foreach (var sourcePath in sourcePaths)
                {
                    if (Directory.Exists(sourcePath))
                    {
                        var rootName = sourcePaths.Count == 1
                            ? string.Empty
                            : Path.GetFileName(sourcePath.TrimEnd(
                                Path.DirectorySeparatorChar,
                                Path.AltDirectorySeparatorChar));
                        AddDirectoryToArchive(archive, sourcePath, rootName);
                    }
                    else if (File.Exists(sourcePath))
                    {
                        if ((File.GetAttributes(sourcePath) & FileAttributes.ReparsePoint) != 0)
                        {
                            throw new IOException(LocalizationService.Get("Error_ZipLinksNotSupported"));
                        }

                        archive.CreateEntryFromFile(
                            sourcePath,
                            Path.GetFileName(sourcePath),
                            CompressionLevel.Optimal);
                    }
                    else
                    {
                        throw new FileNotFoundException(LocalizationService.Get("Error_LocationNotFound"), sourcePath);
                    }
                }
            }

            File.Move(temporaryPath, archivePath);
            return archivePath;
        }
        catch
        {
            TryDeleteFile(temporaryPath);

            throw;
        }
    }

    public static bool IsExtractableArchive(string? extension) =>
        string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(extension, ".rar", StringComparison.OrdinalIgnoreCase);

    public string ExtractArchive(string archivePath)
    {
        if (!File.Exists(archivePath))
        {
            throw new FileNotFoundException(LocalizationService.Get("Error_LocationNotFound"), archivePath);
        }

        var extension = Path.GetExtension(archivePath);
        if (!IsExtractableArchive(extension))
        {
            throw new NotSupportedException(LocalizationService.Get("Error_ArchiveFormatNotSupported"));
        }

        var destinationDirectory = Path.GetDirectoryName(archivePath)
            ?? throw new InvalidOperationException(LocalizationService.Get("Error_InvalidPath"));
        var folderName = Path.GetFileNameWithoutExtension(archivePath);
        if (string.IsNullOrWhiteSpace(folderName))
        {
            folderName = LocalizationService.Get("Archive_DefaultName");
        }
        var extractionPath = GetUniqueDestinationPath(destinationDirectory, folderName);

        try
        {
            if (string.Equals(extension, ".rar", StringComparison.OrdinalIgnoreCase))
            {
                ExtractRarToDirectory(archivePath, extractionPath);
            }
            else
            {
                ZipFile.ExtractToDirectory(archivePath, extractionPath, overwriteFiles: false);
            }

            return extractionPath;
        }
        catch
        {
            TryDeleteDirectory(extractionPath);

            throw;
        }
    }

    private static void ExtractRarToDirectory(string archivePath, string extractionPath)
    {
        Directory.CreateDirectory(extractionPath);

        using var archive = RarArchive.OpenArchive(archivePath, ReaderOptions.ForFilePath);
        archive.WriteToDirectory(
            extractionPath,
            new ExtractionOptions
            {
                ExtractFullPath = true,
                Overwrite = false
            });
    }

    public string? GetParentPath(string path)
    {
        if (path == PathConstants.ThisPc)
        {
            return null;
        }

        if (path == PathConstants.RecycleBin)
        {
            return PathConstants.ThisPc;
        }

        var parent = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(parent) ? PathConstants.ThisPc : parent;
    }

    public IReadOnlyList<FileSystemEntry> GetRecycleBinItems()
    {
        var entries = new List<FileSystemEntry>();

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
            {
                return entries;
            }

            dynamic shell = Activator.CreateInstance(shellType)
                ?? throw new InvalidOperationException();
            // 10 = ssfBITBUCKET (Recycle Bin)
            dynamic? folder = shell.NameSpace(10);
            if (folder is null)
            {
                return entries;
            }

            foreach (var item in folder.Items())
            {
                string? name = item.Name;
                string? itemPath = item.Path;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(itemPath))
                {
                    continue;
                }

                bool isDirectory = item.IsFolder == true;
                long? size = null;
                DateTime? modified = null;

                try
                {
                    if (!isDirectory)
                    {
                        var sizeText = (string?)folder.GetDetailsOf(item, 3);
                        if (!string.IsNullOrWhiteSpace(sizeText) &&
                            long.TryParse(
                                sizeText.Replace(" ", string.Empty),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out long parsedSize))
                        {
                            size = parsedSize;
                        }
                    }
                }
                catch
                {
                    // Size detail is optional.
                }

                try
                {
                    var dateText = (string?)folder.GetDetailsOf(item, 2);
                    if (!string.IsNullOrWhiteSpace(dateText) &&
                        DateTime.TryParse(dateText, CultureInfo.CurrentCulture, DateTimeStyles.None, out DateTime deleted))
                    {
                        modified = deleted;
                    }
                }
                catch
                {
                    // Date deleted is optional.
                }

                entries.Add(new FileSystemEntry
                {
                    FullPath = itemPath,
                    Name = name,
                    IsDirectory = isDirectory,
                    IsRecycleBinItem = true,
                    Extension = isDirectory ? string.Empty : Path.GetExtension(name),
                    Size = size,
                    Modified = modified
                });
            }
        }
        catch
        {
            // Recycle Bin may be unavailable; return whatever we collected.
        }

        return entries;
    }

    public void RestoreRecycleBinItems(IEnumerable<string> paths) =>
        InvokeRecycleBinVerb(paths, "undelete");

    public void DeleteRecycleBinItemsPermanently(IEnumerable<string> paths) =>
        InvokeRecycleBinVerb(paths, "delete");

    private static void InvokeRecycleBinVerb(IEnumerable<string> paths, string verb)
    {
        var targets = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (targets.Count == 0)
        {
            return;
        }

        var shellType = Type.GetTypeFromProgID("Shell.Application")
            ?? throw new InvalidOperationException(LocalizationService.Get("Error_RecycleBinUnavailable"));

        dynamic shell = Activator.CreateInstance(shellType)
            ?? throw new InvalidOperationException(LocalizationService.Get("Error_RecycleBinUnavailable"));
        dynamic? folder = shell.NameSpace(10);
        if (folder is null)
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_RecycleBinUnavailable"));
        }

        var remaining = new HashSet<string>(targets, StringComparer.OrdinalIgnoreCase);
        foreach (var item in folder.Items())
        {
            string? itemPath = item.Path;
            if (itemPath is null || !remaining.Contains(itemPath))
            {
                continue;
            }

            item.InvokeVerb(verb);
            remaining.Remove(itemPath);
            if (remaining.Count == 0)
            {
                break;
            }
        }

        if (remaining.Count > 0)
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_RecycleBinItemNotFound"));
        }
    }

    private static bool MatchesFilter(string name, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        return name.Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string GetUniqueDestinationPath(string directory, string name)
    {
        var destination = Path.Combine(directory, name);
        if (!File.Exists(destination) && !Directory.Exists(destination))
        {
            return destination;
        }

        var baseName = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var counter = 1;

        while (true)
        {
            var candidateName = $"{baseName} ({counter}){extension}";
            destination = Path.Combine(directory, candidateName);
            if (!File.Exists(destination) && !Directory.Exists(destination))
            {
                return destination;
            }

            counter++;
        }
    }

    private static string GetNewItemPath(string directoryPath, string name)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException(LocalizationService.Get("Error_FolderNotFound"));
        }

        var trimmedName = name.Trim();
        ValidateItemName(trimmedName);
        var path = Path.GetFullPath(Path.Combine(directoryPath, trimmedName));
        if (!FilePathHelper.IsDirectChildPath(directoryPath, path))
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_InvalidDestination"));
        }

        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new IOException(LocalizationService.Get("Error_ItemAlreadyExists"));
        }

        return path;
    }

    private static void ValidateItemName(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_InvalidName"));
        }

        var trimmed = newName.Trim();
        if (trimmed is "." or "..")
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_NameReserved"));
        }

        if (Path.IsPathRooted(trimmed) ||
            trimmed.Contains(Path.DirectorySeparatorChar) ||
            trimmed.Contains(Path.AltDirectorySeparatorChar))
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_NameContainsPath"));
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException(LocalizationService.Get("Error_InvalidCharacters"));
        }
    }

    private static void TransferDirectory(string source, string destination, bool move, bool replace)
    {
        if (move && string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                InstallDirectory(source, destination, replace);
                return;
            }
            catch (IOException ex) when (ex.HResult == NotSameDeviceHResult)
            {
                // A volume can also be mounted inside another drive's directory tree.
            }
        }

        var temporaryPath = GetTemporaryTransferPath(destination);
        try
        {
            CopyDirectory(source, temporaryPath);
            InstallDirectory(temporaryPath, destination, replace);
        }
        catch
        {
            TryDeleteDirectory(temporaryPath);
            throw;
        }

        if (move)
        {
            DeleteDirectoryWithReadOnlyFiles(source);
        }
    }

    private static void InstallDirectory(string preparedDirectory, string destination, bool replace)
    {
        if (!replace)
        {
            Directory.Move(preparedDirectory, destination);
            return;
        }

        var previousDestination = GetTemporaryTransferPath(destination);
        Directory.Move(destination, previousDestination);
        try
        {
            Directory.Move(preparedDirectory, destination);
        }
        catch
        {
            Directory.Move(previousDestination, destination);
            throw;
        }

        DeleteDirectoryWithReadOnlyFiles(previousDestination);
    }

    private static string GetTemporaryTransferPath(string destination) =>
        Path.Combine(Path.GetDirectoryName(destination)!, $".MiniExplorer-{Guid.NewGuid():N}");

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var target = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, target, overwrite: false);
        }

        foreach (var directory in Directory.GetDirectories(sourceDir))
        {
            var target = Path.Combine(destinationDir, Path.GetFileName(directory));
            CopyDirectory(directory, target);
        }
    }

    private static void DeleteDirectoryWithReadOnlyFiles(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
            return;
        }
        catch (UnauthorizedAccessException)
        {
            var directory = new DirectoryInfo(path);
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw;
            }

            var clearedReadOnly = false;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            };
            foreach (var file in directory.EnumerateFiles("*", options))
            {
                if (file.IsReadOnly)
                {
                    file.IsReadOnly = false;
                    clearedReadOnly = true;
                }
            }

            if (!clearedReadOnly)
            {
                throw;
            }
        }

        Directory.Delete(path, recursive: true);
    }

    private static void AddDirectoryToArchive(
        ZipArchive archive,
        string sourceDirectory,
        string entryPrefix)
    {
        if ((File.GetAttributes(sourceDirectory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(LocalizationService.Get("Error_ZipLinksNotSupported"));
        }

        var normalizedPrefix = entryPrefix.Replace(Path.DirectorySeparatorChar, '/');
        if (!string.IsNullOrEmpty(normalizedPrefix))
        {
            archive.CreateEntry($"{normalizedPrefix}/");
        }

        foreach (var file in Directory.EnumerateFiles(sourceDirectory))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException(LocalizationService.Get("Error_ZipLinksNotSupported"));
            }

            var entryName = string.IsNullOrEmpty(normalizedPrefix)
                ? Path.GetFileName(file)
                : $"{normalizedPrefix}/{Path.GetFileName(file)}";
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
        }

        foreach (var directory in Directory.EnumerateDirectories(sourceDirectory))
        {
            var directoryName = Path.GetFileName(directory);
            var childPrefix = string.IsNullOrEmpty(normalizedPrefix)
                ? directoryName
                : $"{normalizedPrefix}/{directoryName}";
            AddDirectoryToArchive(archive, directory, childPrefix);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Preserve the original archive error.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                DeleteDirectoryWithReadOnlyFiles(path);
            }
        }
        catch
        {
            // Preserve the original operation error.
        }
    }
}
