using System.Windows;
using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.Views;

public partial class FileConflictDialog : Window
{
    public FileConflictAction SelectedAction { get; private set; }
    public bool ApplyToAll { get; private set; }

    public FileConflictDialog(string fileName)
    {
        InitializeComponent();
        PromptBlock.Text = LocalizationService.Get("Dialog_FileConflictPrompt", fileName);
    }

    private void Replace_Click(object sender, RoutedEventArgs e) => Accept(FileConflictAction.Replace);

    private void Rename_Click(object sender, RoutedEventArgs e) => Accept(FileConflictAction.Rename);

    private void Skip_Click(object sender, RoutedEventArgs e) => Accept(FileConflictAction.Skip);

    private void Accept(FileConflictAction action)
    {
        SelectedAction = action;
        ApplyToAll = ApplyToAllCheckBox.IsChecked == true;
        DialogResult = true;
    }
}
