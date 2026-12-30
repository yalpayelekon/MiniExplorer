using System.Collections;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MiniExplorer.Helpers;
using MiniExplorer.Models;
using MiniExplorer.Services;
using MiniExplorer.ViewModels;

namespace MiniExplorer;

public partial class MainWindow : Window
{
    private MainViewModel ViewModel => (MainViewModel)DataContext;
    private bool _syncingSelection;
    private bool _syncingViewModeCombo;
    private bool _iconAssetRequestPending;
    private bool _folderSizeRequestPending;

    public MainWindow()
    {
        InitializeComponent();
        FileList.ContextMenu = CreateContextMenu();
        IconFileList.ContextMenu = CreateContextMenu();
        SidebarList.ContextMenu = CreateContextMenu();
        DataContext = new MainViewModel();
        ViewModel.SelectionRestoreRequested += RestoreSelection;
        ViewModel.ActiveTabScrollCaptureRequested += SaveScrollState;
        ViewModel.ActiveTabRefreshed += ResetActiveTabScroll;
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveTab))
            {
                OnActiveTabChanged();
            }

            if (e.PropertyName == nameof(MainViewModel.SortField) ||
                e.PropertyName == nameof(MainViewModel.SortAscending))
            {
                UpdateSortHeaders();
            }

            if (e.PropertyName == nameof(MainViewModel.ViewMode))
            {
                OnViewModeChanged();
            }
        };
        InitializeViewModeComboBoxes();
        UpdateSortHeaders();
        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            UpdateSortHeaders();
            InitializeViewModeComboBoxes();
        };
        SetupFileListDragDrop();
        SetupFileListMarqueeSelection();
        Loaded += (_, _) => DpiHelper.RefreshScaleIfOnUiThread();
        Activated += (_, _) => ViewModel.SyncClipboardFromSystem();
    }

    private void InitializeViewModeComboBoxes()
    {
        PopulateViewModeComboBox(ListViewModeComboBox);
        PopulateViewModeComboBox(IconViewModeComboBox);
        SyncViewModeComboBoxes();
    }

    private void PopulateViewModeComboBox(ComboBox comboBox)
    {
        comboBox.Items.Clear();
        comboBox.Items.Add(CreateViewModeItem(ViewMode.List, "ViewMode_List"));
        comboBox.Items.Add(CreateViewModeItem(ViewMode.Icons, "ViewMode_Icons"));
        comboBox.DisplayMemberPath = nameof(ViewModeListItem.Label);
    }

    private static ViewModeListItem CreateViewModeItem(ViewMode mode, string labelKey) =>
        new(mode, LocalizationService.Get(labelKey));

    private void SyncViewModeComboBoxes()
    {
        _syncingViewModeCombo = true;
        try
        {
            SelectViewModeComboBox(ListViewModeComboBox, ViewModel.ViewMode);
            SelectViewModeComboBox(IconViewModeComboBox, ViewModel.ViewMode);
        }
        finally
        {
            _syncingViewModeCombo = false;
        }
    }

    private static void SelectViewModeComboBox(ComboBox comboBox, ViewMode viewMode)
    {
        foreach (var item in comboBox.Items.OfType<ViewModeListItem>())
        {
            if (item.Mode == viewMode)
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }

    private void ViewModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingViewModeCombo || sender is not ComboBox comboBox)
        {
            return;
        }

        if (comboBox.SelectedItem is ViewModeListItem item && ViewModel.ViewMode != item.Mode)
        {
            ViewModel.ViewMode = item.Mode;
        }
    }

    private void SetupFileListDragDrop()
    {
        void Attach(ListView listView)
        {
            FileDragDropHelper.Attach(
                listView,
                static (lv, position) =>
                {
                    var item = GetListViewItemUnderMouse(lv, position);
                    return item?.Content as FileSystemEntry;
                },
                () => GetAllSelectedEntries().Select(entry => entry.FullPath).ToList(),
                () => !ViewModel.IsFileTransferInProgress,
                (paths, destination) => ViewModel.MoveDroppedItemsAsync(paths, destination));
        }

        Attach(FileList);
        Attach(IconFileList);
    }

    private void SetupFileListMarqueeSelection()
    {
        void Attach(ListView listView)
        {
            MarqueeSelectionHelper.Attach(
                listView,
                SelectionBoxCanvas,
                SelectionBox,
                IsInteractiveChrome,
                GetListViewItemUnderMouse,
                ApplyMarqueeSelection);
        }

        Attach(FileList);
        Attach(IconFileList);
    }

    private void ApplyMarqueeSelection(ListView listView, IReadOnlyCollection<object> targetItems)
    {
        var targetSet = targetItems as HashSet<object> ?? [.. targetItems];
        var currentSelected = listView.SelectedItems.Cast<object>().ToList();

        if (currentSelected.Count == targetSet.Count &&
            currentSelected.All(targetSet.Contains))
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            var currentSet = currentSelected.ToHashSet();

            foreach (var item in currentSelected)
            {
                if (!targetSet.Contains(item))
                {
                    listView.SelectedItems.Remove(item);
                }
            }

            foreach (var item in targetSet)
            {
                if (!currentSet.Contains(item))
                {
                    listView.SelectedItems.Add(item);
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }

        ViewModel.OnSelectionChanged(GetAllSelectedEntries().ToList());
    }

    private ListView GetActiveFileList() =>
        ViewModel.ViewMode == ViewMode.Icons ? IconFileList : FileList;

    private void OnActiveTabChanged()
    {
        ClearFileSelection();

        if (ViewModel.ActiveTab is not null)
        {
            Dispatcher.BeginInvoke(
                () =>
                {
                    RestoreScrollState(ViewModel.ActiveTab!);
                    RequestVisibleIconAssets();
                    RequestVisibleFolderSizes();
                },
                System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void IconFileList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_iconAssetRequestPending || ViewModel.ViewMode != ViewMode.Icons)
        {
            return;
        }

        _iconAssetRequestPending = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                _iconAssetRequestPending = false;
                RequestVisibleIconAssets();
            },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void FileList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_folderSizeRequestPending || ViewModel.ViewMode != ViewMode.List)
        {
            return;
        }

        _folderSizeRequestPending = true;
        Dispatcher.BeginInvoke(
            () =>
            {
                _folderSizeRequestPending = false;
                RequestVisibleFolderSizes();
            },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private void RequestVisibleIconAssets()
    {
        if (ViewModel.ActiveTab is not { ViewMode: ViewMode.Icons } tab)
        {
            return;
        }

        var visiblePaths = IconFileList.Items
            .OfType<FileSystemEntry>()
            .Where(item => IconFileList.ItemContainerGenerator.ContainerFromItem(item) is ListViewItem)
            .Select(item => item.FullPath)
            .ToArray();
        tab.RequestIconViewAssets(visiblePaths);
    }

    private void RequestVisibleFolderSizes()
    {
        if (ViewModel.ActiveTab is not { ViewMode: ViewMode.List } tab)
        {
            return;
        }

        var visiblePaths = FileList.Items
            .OfType<FileSystemEntry>()
            .Where(item => item.IsDirectory && FileList.ItemContainerGenerator.ContainerFromItem(item) is ListViewItem)
            .Select(item => item.FullPath)
            .ToArray();
        tab.RequestFolderSizes(visiblePaths);
    }

    private void OnViewModeChanged()
    {
        if (ViewModel.ActiveTab is not null)
        {
            SaveScrollState(ViewModel.ActiveTab);
        }

        SyncViewModeComboBoxes();

        if (ViewModel.ActiveTab is not null)
        {
            Dispatcher.BeginInvoke(
                () =>
                {
                    RestoreScrollState(ViewModel.ActiveTab!);
                    RequestVisibleFolderSizes();
                    RequestVisibleIconAssets();
                },
                System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void SaveScrollState(TabViewModel tab)
    {
        if (GetScrollViewer(FileList) is ScrollViewer listScrollViewer)
        {
            tab.ListScrollVerticalOffset = listScrollViewer.VerticalOffset;
            tab.ListScrollHorizontalOffset = listScrollViewer.HorizontalOffset;
        }

        if (GetScrollViewer(IconFileList) is ScrollViewer iconScrollViewer)
        {
            tab.IconScrollVerticalOffset = iconScrollViewer.VerticalOffset;
            tab.IconScrollHorizontalOffset = iconScrollViewer.HorizontalOffset;
        }
    }

    private void RestoreScrollState(TabViewModel tab)
    {
        ApplyScrollState(FileList, tab.ListScrollVerticalOffset, tab.ListScrollHorizontalOffset);
        ApplyScrollState(IconFileList, tab.IconScrollVerticalOffset, tab.IconScrollHorizontalOffset);
    }

    private static void ApplyScrollState(ListView listView, double verticalOffset, double horizontalOffset)
    {
        if (GetScrollViewer(listView) is not ScrollViewer scrollViewer)
        {
            return;
        }

        scrollViewer.ScrollToVerticalOffset(Math.Min(verticalOffset, scrollViewer.ScrollableHeight));
        scrollViewer.ScrollToHorizontalOffset(Math.Min(horizontalOffset, scrollViewer.ScrollableWidth));
    }

    private static ScrollViewer? GetScrollViewer(ListView listView)
    {
        if (listView.Template is null)
        {
            listView.ApplyTemplate();
        }

        return listView.Template?.FindName("PART_ScrollViewer", listView) as ScrollViewer;
    }

    private void ResetActiveTabScroll(TabViewModel tab)
    {
        tab.ListScrollVerticalOffset = 0;
        tab.ListScrollHorizontalOffset = 0;
        tab.IconScrollVerticalOffset = 0;
        tab.IconScrollHorizontalOffset = 0;

        if (!ReferenceEquals(ViewModel.ActiveTab, tab))
        {
            return;
        }

        ResetListScroll(FileList);
        ResetListScroll(IconFileList);
    }

    private static void ResetListScroll(ListView listView)
    {
        if (GetScrollViewer(listView) is ScrollViewer scrollViewer)
        {
            scrollViewer.ScrollToVerticalOffset(0);
            scrollViewer.ScrollToHorizontalOffset(0);
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (ViewModel.IsFileTransferInProgress)
        {
            e.Cancel = true;
            return;
        }

        ViewModel.SaveSession();
        ViewModel.Shutdown();
    }

    private void Window_DpiChanged(object sender, DpiChangedEventArgs e)
    {
        DpiHelper.RefreshScaleIfOnUiThread();
        ViewModel.HandleDpiChanged();
    }

    private void RestoreSelection(IReadOnlyList<string> paths)
    {
        var pathSet = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _syncingSelection = true;
        try
        {
            ClearAllListSelections();
            SelectMatchingItems(GetActiveFileList(), pathSet);
        }
        finally
        {
            _syncingSelection = false;
        }

        ViewModel.OnSelectionChanged(GetAllSelectedEntries().ToList());
    }

    private static void SelectMatchingItems(ListView listView, HashSet<string> paths)
    {
        foreach (var item in listView.Items.Cast<FileSystemEntry>())
        {
            if (paths.Contains(item.FullPath))
            {
                listView.SelectedItems.Add(item);
            }
        }
    }

    private void GridViewColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is GridViewColumnHeader { Tag: SortField sortField })
        {
            ViewModel.ChangeSort(sortField);
        }
    }

    private void UpdateSortHeaders()
    {
        UpdateSortHeader(NameHeader, SortField.Name, "Column_Name");
        UpdateSortHeader(ModifiedHeader, SortField.Modified, "Column_Modified");
        UpdateSortHeader(TypeHeader, SortField.Type, "Column_Type");
        UpdateSortHeader(SizeHeader, SortField.Size, "Column_Size");
        UpdateSortHeader(IconNameHeader, SortField.Name, "Column_Name");
        UpdateSortHeader(IconModifiedHeader, SortField.Modified, "Column_Modified");
        UpdateSortHeader(IconTypeHeader, SortField.Type, "Column_Type");
        UpdateSortHeader(IconSizeHeader, SortField.Size, "Column_Size");
    }

    private void UpdateSortHeader(GridViewColumnHeader header, SortField field, string labelKey)
    {
        var label = LocalizationService.Get(labelKey);
        header.Content = ViewModel.SortField == field
            ? $"{label} {(ViewModel.SortAscending ? "▲" : "▼")}"
            : label;
    }

    private void SidebarSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        ViewModel.SidebarWidth = Math.Clamp(SidebarColumn.ActualWidth, 180, 420);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var textInputFocused = IsTextInputFocused();

        if (e.Key == Key.F5)
        {
            ViewModel.RefreshCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.A:
                    if (textInputFocused)
                    {
                        return;
                    }

                    SelectAllInActiveLists();
                    e.Handled = true;
                    break;
                case Key.X:
                    if (textInputFocused)
                    {
                        return;
                    }

                    ViewModel.CutSelectionCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.C:
                    if (textInputFocused)
                    {
                        return;
                    }

                    ViewModel.CopySelectionCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.V:
                    if (textInputFocused)
                    {
                        return;
                    }

                    ViewModel.PasteCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.T:
                    ViewModel.NewTabCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.W:
                    ViewModel.CloseTabCommand.Execute(ViewModel.ActiveTab);
                    e.Handled = true;
                    break;
            }

            return;
        }

        if (textInputFocused)
        {
            return;
        }

        if (e.Key == Key.Delete)
        {
            var permanently = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            ViewModel.DeleteSelectionCommand.Execute(permanently);
            e.Handled = true;
        }
        else if (e.Key == Key.F2)
        {
            ViewModel.RenameSelectionCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static bool IsTextInputFocused() =>
        Keyboard.FocusedElement is TextBoxBase or PasswordBox;

    private void SelectAllInActiveLists() => GetActiveFileList().SelectAll();

    private void TabHeader_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TabViewModel tab })
        {
            ViewModel.ActiveTab = tab;
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TabViewModel tab })
        {
            ViewModel.CloseTabCommand.Execute(tab);
            e.Handled = true;
        }
    }

    private void FileListPanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInteractiveChrome(source))
        {
            return;
        }

        if (IsClickOnAnyListItem(e))
        {
            return;
        }

        if (e.ChangedButton == MouseButton.Left &&
            Keyboard.Modifiers == ModifierKeys.None)
        {
            ClearFileSelection();
        }
    }

    private bool IsClickOnAnyListItem(MouseButtonEventArgs e)
    {
        var listView = GetActiveFileList();
        return GetListViewItemUnderMouse(listView, e.GetPosition(listView)) is not null;
    }

    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            return;
        }

        var selected = GetActiveFileList().SelectedItems.Cast<FileSystemEntry>().ToList();
        ViewModel.OnSelectionChanged(selected);
    }

    private void FileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListView { SelectedItem: FileSystemEntry entry })
        {
            ViewModel.OpenItemCommand.Execute(entry);
        }
    }

    private void FileList_MouseDown(object sender, MouseButtonEventArgs e) =>
        HandleListMouseDown(GetActiveFileList(), e);

    private void HandleListMouseDown(ListView listView, MouseButtonEventArgs e)
    {
        var itemUnderMouse = GetListViewItemUnderMouse(listView, e.GetPosition(listView));

        if (e.ChangedButton == MouseButton.Right)
        {
            if (itemUnderMouse?.Content is FileSystemEntry rightClickEntry)
            {
                var alreadySelected = GetAllSelectedEntries().Any(i =>
                    string.Equals(i.FullPath, rightClickEntry.FullPath, StringComparison.OrdinalIgnoreCase));

                if (!alreadySelected)
                {
                    _syncingSelection = true;
                    ClearAllListSelections();
                    itemUnderMouse.IsSelected = true;
                    _syncingSelection = false;
                    ViewModel.OnSelectionChanged([rightClickEntry]);
                }
            }
            else
            {
                ClearFileSelection();
            }

            return;
        }

        if (e.ChangedButton == MouseButton.Left &&
            itemUnderMouse is null &&
            Keyboard.Modifiers == ModifierKeys.None)
        {
            ClearFileSelection();
            return;
        }

        if (e.ChangedButton == MouseButton.Middle &&
            itemUnderMouse?.Content is FileSystemEntry entry &&
            entry.IsDirectory)
        {
            ViewModel.OpenItemInNewTabCommand.Execute(entry);
            e.Handled = true;
        }
    }

    private IEnumerable<FileSystemEntry> GetAllSelectedEntries() =>
        GetActiveFileList().SelectedItems.Cast<FileSystemEntry>();

    private void ClearAllListSelections()
    {
        FileList.SelectedItems.Clear();
        IconFileList.SelectedItems.Clear();
    }

    private void ClearFileSelection()
    {
        if (FileList.SelectedItems.Count == 0 && IconFileList.SelectedItems.Count == 0)
        {
            return;
        }

        _syncingSelection = true;
        ClearAllListSelections();
        _syncingSelection = false;
        ViewModel.OnSelectionChanged([]);
    }

    private void SidebarList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SidebarList.SelectedItem is SidebarItem item)
        {
            ViewModel.NavigateSidebarCommand.Execute(item);
        }
    }

    private void SidebarList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Right)
        {
            return;
        }

        var item = GetListBoxItemUnderMouse(SidebarList, e.GetPosition(SidebarList));
        if (item?.Content is SidebarItem sidebarItem && !sidebarItem.IsSectionHeader)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private static ListBoxItem? GetListBoxItemUnderMouse(ListBox listBox, Point position)
    {
        var element = listBox.InputHitTest(position) as DependencyObject;
        while (element is not null and not ListBoxItem)
        {
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        return element as ListBoxItem;
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.NavigateAddressCommand.Execute(null);
        }
    }

    private void FileList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var selected = GetAllSelectedEntries().ToList();
        var targetList = sender as ListView ?? GetActiveFileList();

        if (ViewModel.ActiveTab?.CurrentPath == PathConstants.RecycleBin)
        {
            if (selected.Count == 0)
            {
                e.Handled = true;
                return;
            }

            targetList.ContextMenu = BuildTrashBinContextMenu(selected);
            return;
        }

        if (selected.Count == 0)
        {
            var currentFolder = ViewModel.GetCurrentFolderEntry();
            if (currentFolder is null)
            {
                e.Handled = true;
                return;
            }

            targetList.ContextMenu = BuildFolderContextMenu(currentFolder, isBackground: true);
            return;
        }

        if (selected.Count == 1 && selected[0].IsDirectory)
        {
            targetList.ContextMenu = BuildFolderContextMenu(selected[0], isBackground: false);
            return;
        }

        targetList.ContextMenu = BuildFileContextMenu(selected);
    }

    private void Sidebar_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (SidebarList.SelectedItem is not SidebarItem item || item.IsSectionHeader)
        {
            e.Handled = true;
            return;
        }

        var menu = CreateContextMenu();
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Open"), () => ViewModel.NavigateSidebarCommand.Execute(item)));

        if (item.IsPinned)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Unpin"), () => ViewModel.UnpinFromQuickAccessCommand.Execute(item.Path)));
        }

        SidebarList.ContextMenu = menu;
    }

    private ContextMenu BuildFolderContextMenu(FileSystemEntry folder, bool isBackground)
    {
        var menu = CreateContextMenu();

        if (!isBackground)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Open"), () => ViewModel.OpenItemCommand.Execute(folder)));
        }

        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_OpenNewTab"), () => ViewModel.OpenItemInNewTabCommand.Execute(folder)));
        if (!isBackground)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_ShowSize"), () => ViewModel.ShowFolderSizeCommand.Execute(folder)));
        }
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CreateFile"), () => ViewModel.CreateFileCommand.Execute(folder.FullPath)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CreateFolder"), () => ViewModel.CreateFolderCommand.Execute(folder.FullPath)));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_PinQuickAccess"), () => ViewModel.PinToQuickAccessCommand.Execute(folder)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CopyPath"), () => ViewModel.CopyPathCommand.Execute(folder)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CopyName"), () => ViewModel.CopyNameCommand.Execute(folder)));
        if (!isBackground && FilePathHelper.HasParentDirectory(folder.FullPath))
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CreateShortcut"), () => ViewModel.CreateShortcutCommand.Execute(folder)));
        }

        if (!isBackground && Directory.GetParent(folder.FullPath) is not null)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CompressToZip"), () => ViewModel.CompressToZipCommand.Execute(folder)));
        }
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_OpenWithCode"), () => ViewModel.OpenWithCodeCommand.Execute(folder)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_OpenTerminal"), () => ViewModel.OpenInTerminalCommand.Execute(folder)));
        AddGitMenu(menu, folder.FullPath);

        menu.Items.Add(new Separator());
        if (!isBackground)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Cut"), () => ViewModel.CutSelectionCommand.Execute(null)));
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Copy"), () => ViewModel.CopySelectionCommand.Execute(null)));
        }

        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Paste"), () => ViewModel.PasteCommand.Execute(folder.FullPath)));

        if (!isBackground)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Rename"), () => ViewModel.RenameSelectionCommand.Execute(null)));
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Delete"), () => ViewModel.DeleteSelectionCommand.Execute(null)));
        }
        else
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Refresh"), () => ViewModel.RefreshCommand.Execute(null)));
        }

        return menu;
    }

    private ContextMenu BuildTrashBinContextMenu(IReadOnlyList<FileSystemEntry> selected)
    {
        var menu = CreateContextMenu();

        var restoreLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_Restore")
            : LocalizationService.Get("Menu_RestoreItems", selected.Count);
        menu.Items.Add(CreateMenuItem(restoreLabel, () => ViewModel.RestoreRecycleBinSelectionCommand.Execute(null)));

        var deleteLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_DeletePermanently")
            : LocalizationService.Get("Menu_DeleteItemsPermanently", selected.Count);
        menu.Items.Add(CreateMenuItem(deleteLabel, () => ViewModel.DeleteRecycleBinPermanentlyCommand.Execute(null)));

        menu.Items.Add(new Separator());

        var copyNameLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_CopyName")
            : LocalizationService.Get("Menu_CopyNames", selected.Count);
        menu.Items.Add(CreateMenuItem(copyNameLabel, () => ViewModel.CopyNameCommand.Execute(null)));

        return menu;
    }

    private ContextMenu BuildFileContextMenu(IReadOnlyList<FileSystemEntry> selected)
    {
        var menu = CreateContextMenu();
        var single = selected.Count == 1 ? selected[0] : null;
        var folders = selected.Where(s => s.IsDirectory).ToList();

        if (single is not null)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Open"), () => ViewModel.OpenItemCommand.Execute(single)));

            if (!single.IsDirectory && FilePathHelper.IsExtensionlessFile(single.FullPath))
            {
                menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_EditNotepad"),
                    () => ViewModel.OpenWithNotepadPlusPlusCommand.Execute(single)));
            }

            if (single.IsDirectory)
            {
                menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_OpenNewTab"), () => ViewModel.OpenItemInNewTabCommand.Execute(single)));
            }
        }

        if (folders.Count > 0)
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            var pinLabel = folders.Count == 1
                ? LocalizationService.Get("Menu_PinQuickAccess")
                : LocalizationService.Get("Menu_PinFolders", folders.Count);
            menu.Items.Add(CreateMenuItem(pinLabel, () => ViewModel.PinToQuickAccessCommand.Execute(null)));

            var codeLabel = folders.Count == 1
                ? LocalizationService.Get("Menu_OpenWithCode")
                : LocalizationService.Get("Menu_OpenFoldersWithCode", folders.Count);
            menu.Items.Add(CreateMenuItem(codeLabel, () => ViewModel.OpenWithCodeCommand.Execute(null)));

            var terminalLabel = folders.Count == 1
                ? LocalizationService.Get("Menu_OpenTerminal")
                : LocalizationService.Get("Menu_OpenTerminals", folders.Count);
            menu.Items.Add(CreateMenuItem(terminalLabel, () => ViewModel.OpenInTerminalCommand.Execute(null)));
        }

        if (single is not null && !single.IsDirectory)
        {
            if (ViewModel.ShellService.CanRunAsAdmin(single.FullPath))
            {
                menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_RunAsAdmin"), () => ViewModel.RunAsAdminCommand.Execute(single)));
            }

            if (FilePathHelper.IsJsonFile(single.FullPath))
            {
                var openWithJson = new MenuItem
                {
                    Header = LocalizationService.Get("Menu_OpenWith"),
                    Style = (Style)Application.Current.FindResource(typeof(MenuItem))
                };
                openWithJson.Items.Add(CreateMenuItem(LocalizationService.Get("Dialog_OpenJsonBrowser"),
                    () => ViewModel.OpenJsonInBrowserCommand.Execute(single)));
                openWithJson.Items.Add(CreateMenuItem(LocalizationService.Get("Dialog_OpenJsonNotepad"),
                    () => ViewModel.OpenJsonInNotepadCommand.Execute(single)));
                openWithJson.Items.Add(CreateMenuItem(LocalizationService.Get("Dialog_OpenJsonVsCode"),
                    () => ViewModel.OpenJsonInVsCodeCommand.Execute(single)));
                openWithJson.Items.Add(new Separator());
                openWithJson.Items.Add(CreateMenuItem(LocalizationService.Get("Dialog_OpenWithOther"),
                    () => ViewModel.ShowSystemOpenWithDialogCommand.Execute(single)));
                menu.Items.Add(openWithJson);
            }
            else
            {
                menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_OpenWith"), () => ViewModel.OpenWithDialogCommand.Execute(single)));
            }
        }

        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        var copyPathLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_CopyPath")
            : LocalizationService.Get("Menu_CopyPaths", selected.Count);
        menu.Items.Add(CreateMenuItem(copyPathLabel, () => ViewModel.CopyPathCommand.Execute(null)));

        var copyNameLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_CopyName")
            : LocalizationService.Get("Menu_CopyNames", selected.Count);
        menu.Items.Add(CreateMenuItem(copyNameLabel, () => ViewModel.CopyNameCommand.Execute(null)));

        if (selected.All(item => FilePathHelper.HasParentDirectory(item.FullPath)))
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_CreateShortcut"), () => ViewModel.CreateShortcutCommand.Execute(null)));
        }
        var gitDirectory = single is not null ? Path.GetDirectoryName(single.FullPath) : ViewModel.GetCurrentFolderEntry()?.FullPath;
        if (gitDirectory is not null) AddGitMenu(menu, gitDirectory);

        var compressLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_CompressToZip")
            : LocalizationService.Get("Menu_CompressItemsToZip", selected.Count);
        menu.Items.Add(CreateMenuItem(compressLabel, () => ViewModel.CompressToZipCommand.Execute(null)));

        if (single is { IsDirectory: false } && FileSystemService.IsExtractableArchive(single.Extension))
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_ExtractHere"), () => ViewModel.ExtractArchiveCommand.Execute(single)));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Cut"), () => ViewModel.CutSelectionCommand.Execute(null)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Copy"), () => ViewModel.CopySelectionCommand.Execute(null)));
        menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Paste"), () => ViewModel.PasteCommand.Execute(null)));
        menu.Items.Add(new Separator());

        if (selected.Count == 1)
        {
            menu.Items.Add(CreateMenuItem(LocalizationService.Get("Menu_Rename"), () => ViewModel.RenameSelectionCommand.Execute(null)));
        }

        var deleteLabel = selected.Count == 1
            ? LocalizationService.Get("Menu_Delete")
            : LocalizationService.Get("Menu_DeleteItems", selected.Count);
        menu.Items.Add(CreateMenuItem(deleteLabel, () => ViewModel.DeleteSelectionCommand.Execute(null)));

        return menu;
    }

    private void AddGitMenu(ContextMenu menu, string directory)
    {
        var gitMenu = new MenuItem { Header = LocalizationService.Get("Git_Checking"), IsEnabled = false, Style = (Style)Application.Current.FindResource(typeof(MenuItem)) };
        menu.Items.Add(gitMenu);
        _ = PopulateGitMenuAsync(menu, gitMenu, directory);
    }

    private async Task PopulateGitMenuAsync(ContextMenu menu, MenuItem gitMenu, string directory)
    {
        string? repository;
        try { repository = await Task.Run(() => GitService.FindRepositoryRoot(directory)); }
        catch (Exception) { repository = null; }
        if (repository is null)
        {
            menu.Items.Remove(gitMenu);
            return;
        }
        gitMenu.Header = "Git";
        gitMenu.IsEnabled = true;
        foreach (var (label, action) in new[]
        {
            ("Git_Pull", "pull"), ("Git_Push", "push"), ("Git_Commit", "commit"),
            ("Git_StageAll", "stage"), ("Git_OpenGui", "gui")
        })
        {
            gitMenu.Items.Add(CreateMenuItem(LocalizationService.Get(label), () => _ = ViewModel.RunGitActionAsync(repository, action)));
        }
    }

    private static ContextMenu CreateContextMenu() =>
        new()
        {
            Style = (Style)Application.Current.FindResource(typeof(ContextMenu))
        };

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem
        {
            Header = header,
            Style = (Style)Application.Current.FindResource(typeof(MenuItem))
        };
        item.Click += (_, _) => action();
        return item;
    }

    private static bool IsInteractiveChrome(DependencyObject source)
    {
        while (source is not null)
        {
            if (source is Button or TextBox or ScrollBar or Thumb or RepeatButton or GridViewColumnHeader or ComboBox)
            {
                return true;
            }

            if (source is ListViewItem)
            {
                return false;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private static ListViewItem? GetListViewItemUnderMouse(ListView listView, Point position)
    {
        var element = listView.InputHitTest(position) as DependencyObject;
        while (element is not null and not ListViewItem)
        {
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }

        return element as ListViewItem;
    }

    private sealed record ViewModeListItem(ViewMode Mode, string Label);
}
