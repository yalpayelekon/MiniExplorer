using System.Windows;
using MiniExplorer.Models;
using MiniExplorer.Services;

namespace MiniExplorer.Views;

public partial class OpenJsonDialog : Window
{
    public JsonOpenOption? SelectedOption { get; private set; }

    public OpenJsonDialog(string fileName)
    {
        InitializeComponent();
        PromptBlock.Text = LocalizationService.Get("Dialog_OpenJsonPrompt", fileName);
    }

    private void Browser_Click(object sender, RoutedEventArgs e) => Accept(JsonOpenOption.Browser);

    private void Notepad_Click(object sender, RoutedEventArgs e) => Accept(JsonOpenOption.Notepad);

    private void VsCode_Click(object sender, RoutedEventArgs e) => Accept(JsonOpenOption.VsCode);

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Accept(JsonOpenOption option)
    {
        SelectedOption = option;
        DialogResult = true;
    }
}
