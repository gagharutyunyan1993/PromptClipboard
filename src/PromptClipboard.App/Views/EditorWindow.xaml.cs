namespace PromptClipboard.App.Views;

using PromptClipboard.App.ViewModels;
using PromptClipboard.Infrastructure.Platform;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;

public partial class EditorWindow : Window
{
    public EditorWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);
    }

    public void Initialize(EditorViewModel vm)
    {
        DataContext = vm;
        vm.RequestClose += saved => DialogResult = saved;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (DialogResult != true && DataContext is EditorViewModel { HasUnsavedChanges: true }
            && !ConfirmDialog.Ask(this, "Close without saving? Your changes will be lost.", "Discard changes"))
        {
            e.Cancel = true;
        }
    }

    private void TagSuggestion_Click(object sender, RoutedEventArgs e)
    {
        TagsBox.Focus();
        TagsBox.CaretIndex = TagsBox.Text.Length;
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        var vm = (EditorViewModel)DataContext;
        if (ConfirmDialog.Ask(this, $"Delete \"{vm.Title}\"?", "Delete"))
            vm.DeleteCommand.Execute(null);
    }
}
