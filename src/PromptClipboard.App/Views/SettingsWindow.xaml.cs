namespace PromptClipboard.App.Views;

using Microsoft.Win32;
using PromptClipboard.App.Helpers;
using PromptClipboard.App.ViewModels;
using PromptClipboard.Infrastructure.Platform;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

public partial class SettingsWindow : Window
{
    private const string FileFilter = "Prompt Clipboard export (*.json)|*.json|All files (*.*)|*.*";
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Keyboard.Modifiers leaves the Windows key out
        var modifiers = Keyboard.Modifiers;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) modifiers |= ModifierKeys.Windows;

        // Tab and Esc keep moving the focus and closing the window
        if (key is Key.Tab or Key.Escape || (modifiers == ModifierKeys.Alt && key == Key.F4)) return;

        e.Handled = true;
        if (!HotkeyText.IsModifier(key))
            _viewModel.SetHotkey(modifiers, key);
    }

    private async void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = FileFilter, FileName = $"prompts-{DateTime.Now:yyyy-MM-dd}.json" };
        if (dialog.ShowDialog(this) == true)
            await _viewModel.ExportAsync(dialog.FileName);
    }

    private async void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) == true)
            await _viewModel.ImportAsync(dialog.FileName);
    }
}
