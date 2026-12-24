namespace PromptClipboard.App.Views;

using PromptClipboard.Infrastructure.Platform;
using System.Windows;
using System.Windows.Interop;

/// <summary>Asks before something that cannot be undone.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string message, string confirmText)
    {
        InitializeComponent();
        Message.Text = message;
        ConfirmButton.Content = confirmText;
        SourceInitialized += (_, _) => DarkTitleBar.Apply(new WindowInteropHelper(this).Handle);
    }

    public static bool Ask(Window owner, string message, string confirmText)
        => new ConfirmDialog(message, confirmText) { Owner = owner }.ShowDialog() == true;

    private void ConfirmButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
