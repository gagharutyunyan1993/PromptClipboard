namespace PromptClipboard.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PromptClipboard.Application.Models;
using PromptClipboard.Application.Services;
using PromptClipboard.Domain;
using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Interfaces;
using PromptClipboard.Domain.Models;
using Serilog;
using System.Collections.ObjectModel;

public sealed record SortOption(SortMode Mode, string Name)
{
    public override string ToString() => Name;
}

public partial class PaletteViewModel : ObservableObject
{
    private readonly SearchRankingService _searchService;
    private readonly IPromptRepository _repository;
    private readonly ILogger _log;
    private readonly int _debounceMs;

    private CancellationTokenSource? _searchCts;
    private Task _pendingSearch = Task.CompletedTask;
    private int _loadGeneration;
    private bool _isLoadingMore;
    private bool _suppressRequery;

    // What the list on the screen was loaded with
    private string? _loadedQueryKey;
    private int _limit = SearchDefaults.MaxResults;
    private bool _hasMoreResults;
    private bool _isTruncated;
    private int _totalCount;

    private int _toastGeneration;
    private Prompt? _lastDeleted;

    [ObservableProperty]
    private PaletteMode _mode = PaletteMode.List;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private PromptItemViewModel? _selectedPrompt;

    [ObservableProperty]
    private bool _isPasting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnterHint))]
    private bool _hasTarget;

    [ObservableProperty]
    private SortMode _currentSortMode = SortMode.Relevance;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeSort))]
    private bool _isFilterPinned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeSort))]
    private bool _isFilterRecent;

    [ObservableProperty]
    private bool _isFilterTemplates;

    [ObservableProperty]
    private string? _updateVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoadError))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyDatabase))]
    [NotifyPropertyChangedFor(nameof(ShowNoResults))]
    private string? _transientLoadError;

    /// <summary>A saved prompt that the current search hides; the banner offers to show it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNewPromptBanner))]
    private long? _pendingNewPromptId;

    [ObservableProperty]
    private string? _toastText;

    [ObservableProperty]
    private bool _toastIsError;

    [ObservableProperty]
    private bool _toastOffersUndo;

    public ObservableCollection<PromptItemViewModel> Prompts { get; } = [];

    public IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new(SortMode.Relevance, "Relevance"),
        new(SortMode.Recent, "Recently used"),
        new(SortMode.MostUsed, "Most used"),
        new(SortMode.PinnedFirst, "Pinned first"),
    ];

    /// <summary>Position of <see cref="SelectedPrompt"/> in the list, -1 when nothing is selected.</summary>
    public int SelectedIndex
    {
        get => SelectedPrompt == null ? -1 : Prompts.IndexOf(SelectedPrompt);
        set => SelectedPrompt = value >= 0 && value < Prompts.Count ? Prompts[value] : null;
    }

    public int ResultCount => Prompts.Count;

    public string ResultCountText
    {
        get
        {
            var text = Prompts.Count switch
            {
                0 => string.Empty,
                1 when !_hasMoreResults => "1 prompt",
                _ => $"{Prompts.Count}{(_hasMoreResults ? "+" : string.Empty)} prompts",
            };
            return _isTruncated ? $"{text} (only the first 20 words were used)".Trim() : text;
        }
    }

    public bool ShowEmptyDatabase => Prompts.Count == 0 && _totalCount == 0 && !ShowLoadError;
    public bool ShowNoResults => Prompts.Count == 0 && _totalCount > 0 && !ShowLoadError;
    public bool ShowLoadError => TransientLoadError != null;
    public bool ShowNewPromptBanner => PendingNewPromptId.HasValue;

    /// <summary>The Pinned and Recent chips bring their own order.</summary>
    public bool CanChangeSort => !IsFilterPinned && !IsFilterRecent;

    /// <summary>What Enter does: without a target window there is nowhere to paste.</summary>
    public string EnterHint => HasTarget ? "paste" : "copy";

    public QuickAddViewModel? QuickAdd { get; private set; }

    public event Action<Prompt>? PasteRequested;
    public event Action<Prompt>? PasteAsTextRequested;
    public event Action<Prompt>? CopyRequested;
    public event Action<Prompt>? CopyRawRequested;
    public event Action<string>? CopyTextRequested;
    public event Action<Prompt>? EditRequested;
    public event Action<Prompt>? DuplicateRequested;
    public event Action<Prompt>? PinToggleRequested;
    public event Action<Prompt>? DeleteRequested;
    public event Action? CreateRequested;
    public event Action<string, string?, string?>? CreateWithTitleRequested;
    public event Action<Prompt>? UndoDeleteRequested;
    public event Action? SettingsRequested;
    public event Action? UpdateRequested;
    public event Action? CloseRequested;

    // For the view. A mouse click does not raise SelectionScrollRequested: a card that moves
    // between the two clicks of a double-click would make the second one hit its neighbour.
    public event Action? SelectionScrollRequested;
    public event Action? ScrollToTopRequested;
    public event Action? SearchFocusRequested;

    public PaletteViewModel(SearchRankingService searchService, IPromptRepository repository, ILogger log, int debounceMs = 150)
    {
        _searchService = searchService;
        _repository = repository;
        _log = log;
        _debounceMs = debounceMs;
        Prompts.CollectionChanged += (_, _) => NotifyListState();
    }

    public void InitializeQuickAdd(QuickAddViewModel quickAdd)
    {
        QuickAdd = quickAdd;
        quickAdd.PromptCreated += id =>
        {
            Mode = PaletteMode.List;
            _ = ReloadAndSelectAsync(id);
        };
        quickAdd.Cancelled += () => Mode = PaletteMode.List;
        quickAdd.OpenExistingRequested += id => _ = OpenExistingAsync(id);
        OnPropertyChanged(nameof(QuickAdd));
    }

    public void OnPaletteHidden()
    {
        // SearchText stays: the next opening continues the same search
        PendingNewPromptId = null;
        HideToast();
        foreach (var item in Prompts)
            item.IsExpanded = false;
    }

    // ── Loading ─────────────────────────────────────────────────────────

    /// <summary>Loads the list for the current search and filters. Never throws: a failure shows the error banner.</summary>
    /// <param name="query">Search text to use instead of <see cref="SearchText"/>.</param>
    public Task LoadPromptsAsync(string? query = null, CancellationToken ct = default)
        => LoadAsync(query ?? SearchText, limit: null, ct);

    /// <summary>Reloads the list and the total count after prompts were changed.</summary>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        await RefreshTotalCountAsync();
        await LoadPromptsAsync();
    }

    /// <summary>Reloads the list and selects the prompt. If the current search hides it, offers to show it.</summary>
    public async Task ReloadAndSelectAsync(long id)
    {
        await ReloadAsync();
        if (!TrySelect(id))
            PendingNewPromptId = id;
    }

    /// <summary>Adds the next page to the end of the list.</summary>
    public async Task LoadMoreAsync()
    {
        if (!_hasMoreResults || _isLoadingMore) return;

        _isLoadingMore = true;
        try
        {
            await LoadAsync(SearchText, _limit + SearchDefaults.MaxResults, CancellationToken.None);
        }
        finally
        {
            _isLoadingMore = false;
        }
    }

    public async Task RefreshTotalCountAsync(CancellationToken ct = default)
    {
        try
        {
            _totalCount = await _repository.GetCountAsync(ct);
        }
        catch (Exception ex)
        {
            // The list load that goes with it fails too and tells the user
            _log.Warning(ex, "Counting prompts failed");
        }
        NotifyListState();
    }

    private async Task LoadAsync(string text, int? limit, CancellationToken ct)
    {
        var generation = ++_loadGeneration;
        var query = BuildQuery(text);
        var key = BuildQueryKey(query);
        var sameQuery = string.Equals(key, _loadedQueryKey, StringComparison.OrdinalIgnoreCase);
        var take = limit ?? (sameQuery ? _limit : SearchDefaults.MaxResults);

        SearchResult result;
        try
        {
            result = await _searchService.SearchAsync(query with { Limit = take }, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation != _loadGeneration) return;

            _log.Error(ex, "Loading prompts failed for query '{Query}'", text);
            if (!sameQuery)
            {
                // The old list does not match the new search
                Prompts.Clear();
                SelectedPrompt = null;
                _loadedQueryKey = null;
            }
            TransientLoadError = "Couldn't load prompts. The log in the data folder has the details.";
            return;
        }

        // Reads run in parallel: an older one may finish last
        if (generation != _loadGeneration) return;

        _loadedQueryKey = key;
        _limit = take;
        _hasMoreResults = result.HasMore;
        _isTruncated = result.IsTruncated;
        TransientLoadError = null;

        if (sameQuery)
            UpdateList(result.Items);
        else
            ReplaceList(result.Items);
        NotifyListState();
    }

    private void ReplaceList(IReadOnlyList<Prompt> prompts)
    {
        Prompts.Clear();
        foreach (var prompt in prompts)
            Prompts.Add(new PromptItemViewModel(prompt));

        SelectedIndex = 0;
        ScrollToTopRequested?.Invoke();
    }

    /// <summary>Applies a reload of the same search in place, so the list keeps its scroll position.</summary>
    private void UpdateList(IReadOnlyList<Prompt> prompts)
    {
        var selected = SelectedPrompt;
        var index = SelectedIndex;

        var ids = prompts.Select(p => p.Id).ToHashSet();
        for (var i = Prompts.Count - 1; i >= 0; i--)
        {
            if (!ids.Contains(Prompts[i].Prompt.Id))
                Prompts.RemoveAt(i);
        }

        for (var i = 0; i < prompts.Count; i++)
        {
            var at = i;
            while (at < Prompts.Count && Prompts[at].Prompt.Id != prompts[i].Id)
                at++;

            if (at == Prompts.Count)
            {
                Prompts.Insert(i, new PromptItemViewModel(prompts[i]));
                continue;
            }
            if (at != i)
                Prompts.Move(at, i);
            Prompts[i].Update(prompts[i]);
        }

        // When the selected prompt is gone, the next one takes its place
        if (selected != null && Prompts.Contains(selected))
            SelectedPrompt = selected;
        else
            SelectedIndex = Math.Min(Math.Max(index, 0), Prompts.Count - 1);

        // A prompt that only moved, such as a pinned one, does not take the view along
        if (SelectedPrompt != selected)
            SelectionScrollRequested?.Invoke();
    }

    private void NotifyListState()
    {
        OnPropertyChanged(nameof(ResultCount));
        OnPropertyChanged(nameof(ResultCountText));
        OnPropertyChanged(nameof(ShowEmptyDatabase));
        OnPropertyChanged(nameof(ShowNoResults));
    }

    // ── Search and filters ──────────────────────────────────────────────

    partial void OnSearchTextChanged(string value)
    {
        PendingNewPromptId = null;
        Requery(_debounceMs);
    }

    partial void OnIsFilterPinnedChanged(bool value)
    {
        if (value) IsFilterRecent = false;
        Requery();
    }

    partial void OnIsFilterRecentChanged(bool value)
    {
        if (value) IsFilterPinned = false;
        Requery();
    }

    partial void OnIsFilterTemplatesChanged(bool value) => Requery();

    partial void OnCurrentSortModeChanged(SortMode value) => Requery();

    private void Requery(int delayMs = 0)
    {
        if (!_suppressRequery)
            _pendingSearch = SearchAsync(delayMs);
    }

    private async Task SearchAsync(int delayMs)
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;

        try
        {
            await Task.Delay(delayMs, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        await LoadPromptsAsync(ct: ct);
    }

    /// <summary>Enter pressed right after typing has to act on the new results, not on the list from before.</summary>
    private Task FinishPendingSearchAsync()
    {
        if (!_pendingSearch.IsCompleted)
            _pendingSearch = SearchAsync(0);
        return _pendingSearch;
    }

    public SearchQuery BuildCurrentQuery() => BuildQuery(SearchText);

    private SearchQuery BuildQuery(string text)
    {
        var query = SearchQueryParser.Parse(text);

        if (IsFilterPinned)
            query = query with { PinnedFilter = true, Sort = SortMode.PinnedFirst };
        else if (IsFilterRecent)
            query = query with { RecentLimit = SearchDefaults.MaxResults, Sort = SortMode.Recent };
        else if (CurrentSortMode != SortMode.Relevance)
            query = query with { Sort = CurrentSortMode };

        return IsFilterTemplates ? query with { HasTemplate = true } : query;
    }

    /// <summary>
    /// Two loads with the same key show the same search, so the list is updated in place.
    /// Limit is left out on purpose: a longer list is still the same search.
    /// </summary>
    private static string BuildQueryKey(SearchQuery q)
    {
        static string Join(IEnumerable<string> values) => string.Join('\u001f', values);

        return string.Join('\u001e',
            Join(q.FreeTextTerms),
            Join(q.ExactTerms),
            Join(q.IncludeTags),
            Join(q.ExcludeTags),
            Join(q.ExcludeWords),
            q.LangFilter,
            q.FolderFilter,
            q.PinnedFilter,
            q.HasTemplate,
            q.RecentLimit,
            q.Sort);
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
        SearchFocusRequested?.Invoke();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        ResetFilters();
        Requery();
        SearchFocusRequested?.Invoke();
    }

    private void ResetFilters()
    {
        _suppressRequery = true;
        try
        {
            SearchText = string.Empty;
            IsFilterPinned = false;
            IsFilterRecent = false;
            IsFilterTemplates = false;
            CurrentSortMode = SortMode.Relevance;
        }
        finally
        {
            _suppressRequery = false;
        }
    }

    [RelayCommand]
    private void FilterByTag(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return;

        if (!SearchQueryParser.Parse(SearchText).IncludeTags.Contains(tag))
            SearchText = $"{SearchText} {SearchQueryParser.ToTagToken(tag)}".Trim();
        SearchFocusRequested?.Invoke();
    }

    // ── Selection ───────────────────────────────────────────────────────

    [RelayCommand]
    private async Task MoveDown()
    {
        if (_hasMoreResults && SelectedIndex == Prompts.Count - 1)
        {
            // Key repeat while the next page is on its way must not wrap to the top
            if (_isLoadingMore) return;
            await LoadMoreAsync();
        }
        if (Prompts.Count > 0)
            Select((SelectedIndex + 1) % Prompts.Count);
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (Prompts.Count > 0)
            Select(SelectedIndex <= 0 ? Prompts.Count - 1 : SelectedIndex - 1);
    }

    /// <summary>Moves the selection by several cards, stopping at the ends of the list.</summary>
    public void MoveBy(int delta)
    {
        if (Prompts.Count > 0)
            Select(Math.Clamp(SelectedIndex + delta, 0, Prompts.Count - 1));
    }

    private void Select(int index)
    {
        SelectedIndex = index;
        SelectionScrollRequested?.Invoke();
    }

    private bool TrySelect(long id)
    {
        if (Prompts.FirstOrDefault(p => p.Prompt.Id == id) is not { } item) return false;

        Select(Prompts.IndexOf(item));
        return true;
    }

    [RelayCommand]
    private void ToggleExpanded(PromptItemViewModel? item)
    {
        item ??= SelectedPrompt;
        if (item is not { IsLongBody: true }) return;

        item.IsExpanded = !item.IsExpanded;
        SelectedPrompt = item;
        SelectionScrollRequested?.Invoke();
    }

    [RelayCommand]
    private async Task RevealNewPrompt()
    {
        if (PendingNewPromptId is not { } id) return;
        PendingNewPromptId = null;

        ResetFilters();
        // Far enough to reach the prompt even behind several pages of pinned ones
        await LoadAsync(SearchText, Math.Max(_totalCount, SearchDefaults.MaxResults), CancellationToken.None);
        TrySelect(id);
    }

    // ── Actions on a prompt: the given card, or the selected one ────────

    [RelayCommand]
    private Task Paste() => IsPasting ? Task.CompletedTask : RaiseAsync(PasteRequested, null);

    [RelayCommand]
    private Task PasteAsText() => IsPasting ? Task.CompletedTask : RaiseAsync(PasteAsTextRequested, null);

    [RelayCommand]
    private Task CopyPrompt(PromptItemViewModel? item) => RaiseAsync(CopyRequested, item);

    [RelayCommand]
    private Task CopyRaw(PromptItemViewModel? item) => RaiseAsync(CopyRawRequested, item);

    /// <summary>Copies a part of a prompt that the user selected in the card.</summary>
    public void CopyText(string text) => CopyTextRequested?.Invoke(text);

    [RelayCommand]
    private Task OpenEditor(PromptItemViewModel? item) => RaiseAsync(EditRequested, item);

    [RelayCommand]
    private Task DuplicatePrompt(PromptItemViewModel? item) => RaiseAsync(DuplicateRequested, item);

    [RelayCommand]
    private Task TogglePin(PromptItemViewModel? item) => RaiseAsync(PinToggleRequested, item);

    [RelayCommand]
    private Task DeletePrompt(PromptItemViewModel? item) => RaiseAsync(DeleteRequested, item);

    private async Task RaiseAsync(Action<Prompt>? request, PromptItemViewModel? item)
    {
        if (item == null)
        {
            await FinishPendingSearchAsync();
            item = SelectedPrompt;
        }
        if (item != null)
            request?.Invoke(item.Prompt);
    }

    // ── Other commands ──────────────────────────────────────────────────

    [RelayCommand]
    private void Create() => CreateRequested?.Invoke();

    [RelayCommand]
    private void CreateWithTitle()
    {
        var (title, tag, lang) = ParsePrefill();
        CreateWithTitleRequested?.Invoke(title, tag, lang);
    }

    [RelayCommand]
    private void EnterQuickAdd()
    {
        if (QuickAdd == null) return;

        var (title, tag, lang) = ParsePrefill();
        QuickAdd.Show(title, tag, lang);
        Mode = PaletteMode.QuickAdd;
    }

    /// <summary>What a new prompt takes over from the search text.</summary>
    private (string Title, string? Tag, string? Lang) ParsePrefill()
    {
        var parsed = SearchQueryParser.Parse(SearchText);
        return (string.Join(" ", parsed.FreeTextTerms).Trim(), parsed.IncludeTags.FirstOrDefault(), parsed.LangFilter);
    }

    private async Task OpenExistingAsync(long id)
    {
        try
        {
            if (await _repository.GetByIdAsync(id) is { } prompt)
                EditRequested?.Invoke(prompt);
            else
                ShowToast("This prompt no longer exists", isError: true);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Opening prompt {Id} failed", id);
            ShowToast("Couldn't open the prompt", isError: true);
        }
    }

    [RelayCommand]
    private void OpenSettings() => SettingsRequested?.Invoke();

    [RelayCommand]
    private void RequestUpdate() => UpdateRequested?.Invoke();

    [RelayCommand]
    private void DismissError() => TransientLoadError = null;

    [RelayCommand]
    private void HandleEscape()
    {
        if (Mode == PaletteMode.QuickAdd)
            QuickAdd?.CancelCommand.Execute(null); // comes back through Cancelled
        else if (SearchText.Length > 0)
            SearchText = string.Empty;
        else
            CloseRequested?.Invoke();
    }

    // ── Toast ───────────────────────────────────────────────────────────

    /// <summary>Confirms a copy: a toast, and a check mark on the card if a whole prompt was copied.</summary>
    public void ShowCopied(long? id, string text = "Copied to clipboard")
    {
        ShowToast(text);
        if (Prompts.FirstOrDefault(p => p.Prompt.Id == id) is { } item)
            _ = item.FlashCopiedAsync();
    }

    /// <summary>Shows a short message over the list.</summary>
    public void ShowToast(string text, bool isError = false)
    {
        ToastIsError = isError;
        ToastOffersUndo = false;
        ToastText = text;
        _ = HideToastLaterAsync(++_toastGeneration, isError ? 5000 : 2500);
    }

    /// <summary>The last deleted prompt can be restored until the app exits, also after the toast is gone.</summary>
    public bool CanUndoDelete => _lastDeleted != null;

    public void ShowDeleted(Prompt prompt)
    {
        _lastDeleted = prompt;
        ShowToast($"Deleted \"{Prompt.TitleFromBody(prompt.Title)}\"");
        ToastOffersUndo = true;
        _ = HideToastLaterAsync(++_toastGeneration, 8000);
    }

    [RelayCommand]
    private void UndoDelete()
    {
        if (_lastDeleted is not { } prompt) return;

        _lastDeleted = null; // a second Ctrl+Z must not restore it twice
        HideToast();
        UndoDeleteRequested?.Invoke(prompt);
    }

    private async Task HideToastLaterAsync(int generation, int delayMs)
    {
        await Task.Delay(delayMs);
        if (generation == _toastGeneration)
            HideToast();
    }

    private void HideToast() => ToastText = null;
}
