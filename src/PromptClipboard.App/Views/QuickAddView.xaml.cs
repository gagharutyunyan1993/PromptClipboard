namespace PromptClipboard.App.Views;

using System.Windows;
using System.Windows.Controls;

public partial class QuickAddView : UserControl
{
    public QuickAddView()
    {
        InitializeComponent();
    }

    /// <summary>Puts the caret where the user should type next.</summary>
    public void FocusInput() => (TitleBox.Text.Length == 0 ? TitleBox : BodyBox).Focus();

    private void TagSuggestion_Click(object sender, RoutedEventArgs e)
    {
        TagsBox.Focus();
        TagsBox.CaretIndex = TagsBox.Text.Length;
    }
}
