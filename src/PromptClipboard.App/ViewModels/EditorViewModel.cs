namespace PromptClipboard.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PromptClipboard.App.Helpers;
using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Interfaces;
using Serilog;
using System.Collections.ObjectModel;

public partial class EditorViewModel : ObservableObject
{
    private readonly IPromptRepository _repository;
    private readonly ITagSuggestionRepository _tagRepo;
    private readonly ILogger _log;
    private List<string> _allTags = [];
    private object? _saved;
    private Prompt? _original;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _body = string.Empty;

    [ObservableProperty]
    private string _tagsInput = string.Empty;

    [ObservableProperty]
    private string _folder = string.Empty;

    [ObservableProperty]
    private string _lang = string.Empty;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private string _windowTitle = "New prompt";

    [ObservableProperty]
    private bool _canDelete;

    [ObservableProperty]
    private string? _errorText;

    /// <summary>Id of the prompt this editor created, null if it created none.</summary>
    public long? CreatedPromptId { get; private set; }

    /// <summary>The prompt this editor deleted, null if it deleted none.</summary>
    public Prompt? DeletedPrompt { get; private set; }

    public ObservableCollection<string> TagSuggestions { get; } = [];

    /// <summary>Whether closing now would lose something the user typed.</summary>
    public bool HasUnsavedChanges => !Equals(_saved, Snapshot());

    public event Action<bool>? RequestClose;

    public EditorViewModel(IPromptRepository repository, ITagSuggestionRepository tagRepo, ILogger log)
    {
        _repository = repository;
        _tagRepo = tagRepo;
        _log = log;
    }

    public void LoadForCreate(string? title = null, string? tag = null, string? lang = null)
        => Load(new Prompt { Title = title ?? string.Empty, Lang = lang ?? string.Empty }, tag ?? string.Empty, "New prompt", original: null);

    public void LoadForEdit(Prompt prompt)
        => Load(prompt, string.Join(", ", prompt.GetTags()), "Edit prompt", prompt);

    /// <summary>A new prompt that starts as a copy of the given one.</summary>
    public void LoadForDuplicate(Prompt prompt)
    {
        Load(prompt, string.Join(", ", prompt.GetTags()), "Duplicate prompt", original: null);
        Title = $"{prompt.Title} (copy)";
        IsPinned = false;
        _saved = Snapshot();
    }

    private void Load(Prompt source, string tags, string windowTitle, Prompt? original)
    {
        _original = original;
        CanDelete = original != null;
        ErrorText = null;
        WindowTitle = windowTitle;
        Title = source.Title;
        Body = source.Body;
        TagsInput = tags;
        Folder = source.Folder;
        Lang = source.Lang;
        IsPinned = source.IsPinned;
        _saved = Snapshot();
        _ = LoadTagsAsync();
    }

    private object Snapshot() => (Title, Body, TagsInput, Folder, Lang, IsPinned);

    private async Task LoadTagsAsync()
    {
        try
        {
            _allTags = await _tagRepo.GetAllTagsAsync();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Failed to load tags for autocomplete");
        }
    }

    partial void OnTagsInputChanged(string value)
    {
        TagSuggestions.Clear();
        foreach (var tag in TagCompletion.Suggest(_allTags, value))
            TagSuggestions.Add(tag);
    }

    [RelayCommand]
    private void AcceptTag(string tag) => TagsInput = TagCompletion.Accept(TagsInput, tag);

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Body))
        {
            ErrorText = "A prompt needs a title and a text.";
            return;
        }

        var prompt = _original ?? new Prompt();
        prompt.Title = Title.Trim();
        prompt.Body = Body;
        prompt.Folder = Folder.Trim();
        prompt.Lang = Lang.Trim();
        prompt.IsPinned = IsPinned;
        prompt.UpdatedAt = DateTime.UtcNow;
        prompt.SetTags(TagsInput.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        try
        {
            if (_original == null)
                CreatedPromptId = await _repository.CreateAsync(prompt);
            else
                await _repository.UpdateAsync(prompt);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Saving prompt {Id} failed", prompt.Id);
            ErrorText = "Couldn't save the prompt. Your text is still here, try again.";
            return;
        }

        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_original != null)
        {
            try
            {
                await _repository.DeleteAsync(_original.Id);
                DeletedPrompt = _original;
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Deleting prompt {Id} failed", _original.Id);
                ErrorText = "Couldn't delete the prompt, try again.";
                return;
            }
        }
        RequestClose?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        RequestClose?.Invoke(false);
    }
}
