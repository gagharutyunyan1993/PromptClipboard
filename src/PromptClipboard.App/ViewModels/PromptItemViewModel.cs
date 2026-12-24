namespace PromptClipboard.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using PromptClipboard.App.Helpers;
using PromptClipboard.Domain.Entities;

public partial class PromptItemViewModel : ObservableObject
{
    public Prompt Prompt { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewText))]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    private bool _isExpanded;

    /// <summary>True for a moment after the prompt was copied: the copy button shows a check mark.</summary>
    [ObservableProperty]
    private bool _isCopied;

    public bool IsLongBody => BodyPreviewHelper.IsLongBody(Prompt.Body);

    public string PreviewText
    {
        get
        {
            if (!IsLongBody)
                return Prompt.Body;

            return IsExpanded
                ? BodyPreviewHelper.GetExpandedPreview(Prompt.Body)
                : BodyPreviewHelper.GetCollapsedPreview(Prompt.Body);
        }
    }

    public string MetaLabel => BodyPreviewHelper.GetMetaLabel(Prompt.Body);

    public string ToggleLabel => IsExpanded ? "Show less" : "Show more";

    public PromptItemViewModel(Prompt prompt)
    {
        Prompt = prompt;
    }

    /// <summary>Takes the reloaded data. The card itself stays: selected, expanded and in view as it was.</summary>
    public void Update(Prompt prompt)
    {
        Prompt = prompt;
        if (!IsLongBody)
            IsExpanded = false;
        OnPropertyChanged(string.Empty);
    }

    public async Task FlashCopiedAsync()
    {
        IsCopied = true;
        await Task.Delay(1500);
        IsCopied = false;
    }
}
