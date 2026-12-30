# MiniExplorer

MiniExplorer is a lightweight, tabbed file explorer for Windows built with WPF
and .NET 10.

## Download

[**Download MiniExplorer.exe**](https://github.com/yalpayelekon/MiniExplorer/releases/latest/download/MiniExplorer.exe)

The ready-to-run release supports 64-bit Windows 10 or later and does not
require a separate .NET installation. Because the executable is not currently
code-signed, Windows SmartScreen may display a warning when it is first run.

[View all releases](https://github.com/yalpayelekon/MiniExplorer/releases)

## Screenshots

### File browsing

![MiniExplorer file browser showing calculated folder sizes in the Size column](MiniExplorer/Assets/screenshot-file-list.png)

### Picture gallery

![MiniExplorer picture gallery](MiniExplorer/Assets/screenshot-picture-gallery.png)

### Context menu

![MiniExplorer context menu](MiniExplorer/Assets/screenshot-context-menu.png)

### Settings

![MiniExplorer settings](MiniExplorer/Assets/screenshot-settings.png)

## Features

- Browse folders in multiple tabs with back, forward, up, and refresh navigation
- Restore open tabs between sessions
- Pin folders to Quick Access
- Browse the Trash Bin (Recycle Bin) from the sidebar
- Filter the contents of the current folder
- Preview pictures in a thumbnail layout
- Create files and folders from the toolbar or context menu
- Copy, cut, paste, rename, and move items to the Recycle Bin
- Choose replace, keep both (`file (1).ext`), or skip when a paste or drop name already exists
- Rename the selected item from the toolbar
- Copy item names or full paths from the context menu
- See total folder sizes in the Size column as visible rows load, or calculate them from the context menu
- Paste text into the address or filter box with `Ctrl+V`, and use `F5`, `Ctrl+T`, and `Ctrl+W` while editing
- Compress files and folders to ZIP archives and extract ZIP/RAR files
- Move selected items into folders with in-app drag and drop
- Drag a selection box on empty space to multi-select items in List and Icons views (with `Ctrl` toggle, `Shift` union, and `Esc` cancel)
- Drag files and folders to Explorer, the desktop, and other Windows apps (multi-selection supported)
- Open files with their associated applications
- Open folders in Windows Explorer or Visual Studio Code
- Create shortcuts to files and folders from the context menu
- Stage, commit, pull, and push changes or open Git GUI from a repository context menu
- Open supported files in Notepad++
- Customize the interface in Settings: theme, header style, density, icon size, and toolbar buttons
- Switch between Turkish and English

## Requirements

- Windows 10 or later (64-bit)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) when building
  from source

## Getting started

Clone the repository and run the application:

```powershell
git clone https://github.com/yalpayelekon/MiniExplorer.git
cd MiniExplorer
dotnet run --project .\MiniExplorer\MiniExplorer.csproj
```

To build it without running:

```powershell
dotnet build .\MiniExplorer.slnx
```

## Project structure

MiniExplorer follows an MVVM-oriented structure:

- `Models` contains file-system and session data types.
- `ViewModels` contains navigation and UI state.
- `Views` contains application dialogs.
- `Services` handles file-system, shell, clipboard, session, and thumbnail work.
- `Helpers` and `Converters` contain Windows integration and WPF utilities.

## Contributing

Bug reports and pull requests are welcome. See
[CONTRIBUTING.md](CONTRIBUTING.md) for the development workflow.

## License

MiniExplorer is available under the [MIT License](LICENSE).
