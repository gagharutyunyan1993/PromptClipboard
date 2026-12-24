namespace PromptClipboard.App.Views;

using PromptClipboard.App.ViewModels;
using PromptClipboard.Infrastructure.Platform;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

public partial class TemplateDialog : Window
{
    public TemplateDialog()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height * 0.9;
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) => FieldList.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    public void Initialize(TemplateDialogViewModel vm)
    {
        DataContext = vm;
        vm.RequestClose += confirmed => DialogResult = confirmed;
    }
}
