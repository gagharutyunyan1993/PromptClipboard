namespace PromptClipboard.App.Tests;

using PromptClipboard.App.Tests.Fakes;
using PromptClipboard.App.ViewModels;
using PromptClipboard.Application.Services;
using PromptClipboard.Domain;
using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Models;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.InMemory;
using System.ComponentModel;

public class PaletteViewModelTests
{
    private readonly FakePromptRepository _repo;
    private readonly InMemorySink _sink;
    private readonly PaletteViewModel _vm;

    public PaletteViewModelTests()
    {
        _repo = new FakePromptRepository();
        _sink = new InMemorySink();
        var log = new LoggerConfiguration().WriteTo.Sink(_sink).CreateLogger();
        var searchService = new SearchRankingService(_repo, _repo);
        _vm = new PaletteViewModel(searchService, _repo, log, debounceMs: 0);
    }

    [Fact]
    public async Task Search_WhenRepoThrows_ClearsPromptsAndLogs()
    {
        // Arrange: seed one prompt, load it, then break the repo
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Test", Body = "Body" });
        await _vm.LoadPromptsAsync();
        Assert.Single(_vm.Prompts);

        _repo.ThrowOnSearch = true;

        // Act: trigger debounced search (debounceMs=0 → immediate)
        _vm.SearchText = "fail";
        // Give the fire-and-forget task time to complete
        await Task.Delay(50);

        // Assert
        Assert.Empty(_vm.Prompts);
        Assert.Equal(-1, _vm.SelectedIndex);
        Assert.Null(_vm.SelectedPrompt);
        Assert.Contains(_sink.LogEvents, e => e.Level == LogEventLevel.Error);
        Assert.True(_vm.ShowLoadError);
        Assert.False(_vm.ShowNoResults);
    }

    [Fact]
    public async Task Search_Cancellation_DoesNotThrow()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "B" });

        // Rapid-fire search text changes — each cancels the previous
        _vm.SearchText = "x";
        _vm.SearchText = "xy";
        _vm.SearchText = "xyz";

        // Wait for the last search to settle
        await Task.Delay(100);

        // No exception thrown — test passes if we get here
        Assert.True(true);
    }

    [Fact]
    public void MoveDown_WrapAround()
    {
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 1, Title = "A", Body = "1" }));
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 2, Title = "B", Body = "2" }));
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 3, Title = "C", Body = "3" }));
        _vm.SelectedIndex = 2;
        _vm.SelectedPrompt = _vm.Prompts[2];

        _vm.MoveDownCommand.Execute(null);

        Assert.Equal(0, _vm.SelectedIndex);
        Assert.Equal("A", _vm.SelectedPrompt!.Prompt.Title);
    }

    [Fact]
    public void MoveUp_WrapAround()
    {
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 1, Title = "A", Body = "1" }));
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 2, Title = "B", Body = "2" }));
        _vm.Prompts.Add(new PromptItemViewModel(new Prompt { Id = 3, Title = "C", Body = "3" }));
        _vm.SelectedIndex = 0;
        _vm.SelectedPrompt = _vm.Prompts[0];

        _vm.MoveUpCommand.Execute(null);

        Assert.Equal(2, _vm.SelectedIndex);
        Assert.Equal("C", _vm.SelectedPrompt!.Prompt.Title);
    }

    [Fact]
    public void MoveDown_EmptyList_NoOp()
    {
        Assert.Empty(_vm.Prompts);
        _vm.MoveDownCommand.Execute(null);
        // No exception — test passes
    }

    [Fact]
    public void MoveUp_EmptyList_NoOp()
    {
        Assert.Empty(_vm.Prompts);
        _vm.MoveUpCommand.Execute(null);
        // No exception — test passes
    }

    [Fact]
    public async Task ToggleExpanded_DoesNotTriggerPaste()
    {
        // Arrange: load a long prompt
        var longBody = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"Line {i}"));
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Long", Body = longBody });
        await _vm.LoadPromptsAsync();

        var pasteFired = false;
        _vm.PasteRequested += _ => pasteFired = true;

        // Act: toggle expand on the item
        var item = _vm.Prompts[0];
        _vm.ToggleExpandedCommand.Execute(item);

        // Assert: paste was NOT triggered
        Assert.False(pasteFired);
        Assert.True(item.IsExpanded);
    }

    [Fact]
    public async Task LoadPrompts_QueryChanged_ResetsIsExpanded()
    {
        var longBody = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"Line {i}"));
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Long", Body = longBody });
        await _vm.LoadPromptsAsync();

        // Expand the item
        _vm.Prompts[0].IsExpanded = true;

        await _vm.LoadPromptsAsync("Long");

        Assert.False(_vm.Prompts[0].IsExpanded);
    }

    [Fact]
    public void SearchQueryParser_IsAccessibleFromApp()
    {
        var parsed = SearchQueryParser.Parse("#email lang:en hello");
        Assert.Contains("hello", parsed.FreeTextTerms);
        Assert.Contains("email", parsed.IncludeTags);
        Assert.Equal("en", parsed.LangFilter);
    }

    [Fact]
    public void OnPaletteHidden_PreservesSearchText()
    {
        _vm.SearchText = "my query";
        _vm.OnPaletteHidden();
        Assert.Equal("my query", _vm.SearchText);
    }

    [Fact]
    public void ClearSearch_ResetsSearchText()
    {
        _vm.SearchText = "some text";
        _vm.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, _vm.SearchText);
    }

    [Fact]
    public async Task EmptyDb_ShowsEmptyDatabase()
    {
        // No prompts in repo, totalCount=0
        await _vm.RefreshTotalCountAsync();
        await _vm.LoadPromptsAsync();
        Assert.True(_vm.ShowEmptyDatabase);
        Assert.False(_vm.ShowNoResults);
    }

    [Fact]
    public async Task SearchNoResults_ShowsNoResults()
    {
        // Add prompts so totalCount > 0, but search returns nothing
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Alpha", Body = "Body" });
        await _vm.RefreshTotalCountAsync();
        // Search for something that won't match
        await _vm.LoadPromptsAsync("zzzznonexistent");
        Assert.False(_vm.ShowEmptyDatabase);
        Assert.True(_vm.ShowNoResults);
    }

    [Fact]
    public async Task LoadPrompts_RestoresSelectionById_WhenQueryUnchanged()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "a" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "B", Body = "b" });
        _repo.Prompts.Add(new Prompt { Id = 3, Title = "C", Body = "c" });
        await _vm.LoadPromptsAsync();

        // Select the second item
        _vm.SelectedIndex = 1;
        _vm.SelectedPrompt = _vm.Prompts[1];
        Assert.Equal(2, _vm.SelectedPrompt.Prompt.Id);

        // Reload with same (empty) query
        await _vm.LoadPromptsAsync();
        Assert.Equal(2, _vm.SelectedPrompt!.Prompt.Id);
    }

    [Fact]
    public async Task LoadPrompts_FallbackToFirst_WhenQueryChanged()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Alpha", Body = "alpha content" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "Beta", Body = "beta content" });
        await _vm.LoadPromptsAsync();

        // Select second
        _vm.SelectedIndex = 1;
        _vm.SelectedPrompt = _vm.Prompts[1];

        // Load with different query — should reset to first
        await _vm.LoadPromptsAsync("Alpha");
        Assert.Equal(0, _vm.SelectedIndex);
    }

    [Fact]
    public async Task LoadPrompts_FallbackToFirst_WhenIdNotFound()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "a" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "B", Body = "b" });
        await _vm.LoadPromptsAsync();
        _vm.SelectedIndex = 1;
        _vm.SelectedPrompt = _vm.Prompts[1];

        // Remove the selected prompt and reload
        _repo.Prompts.RemoveAll(p => p.Id == 2);
        await _vm.LoadPromptsAsync();
        Assert.Equal(0, _vm.SelectedIndex);
        Assert.Equal(1, _vm.SelectedPrompt!.Prompt.Id);
    }

    [Fact]
    public async Task ResultCountText_WhenHasMore_ShowsPlus()
    {
        // Add MaxResults+5 prompts to trigger HasMore
        for (int i = 1; i <= SearchDefaults.MaxResults + 5; i++)
            _repo.Prompts.Add(new Prompt { Id = i, Title = $"P{i}", Body = $"Body{i}" });

        await _vm.LoadPromptsAsync("P"); // search with a query to use non-default path
        Assert.Contains("+", _vm.ResultCountText);
    }

    [Fact]
    public async Task ResultCountText_WhenBelowLimit_ShowsExact()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "a", LastUsedAt = DateTime.UtcNow });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "B", Body = "b", LastUsedAt = DateTime.UtcNow });
        await _vm.LoadPromptsAsync("A");
        Assert.Equal("1 prompt", _vm.ResultCountText);
    }

    [Fact]
    public void CreateWithTitle_ParsesDslTokens()
    {
        string? receivedTitle = null;
        string? receivedTag = null;
        string? receivedLang = null;
        _vm.CreateWithTitleRequested += (t, tag, lang) =>
        {
            receivedTitle = t;
            receivedTag = tag;
            receivedLang = lang;
        };
        _vm.SearchText = "#email lang:en hello world";
        _vm.CreateWithTitleCommand.Execute(null);

        Assert.Equal("hello world", receivedTitle);
        Assert.Equal("email", receivedTag);
        Assert.Equal("en", receivedLang);
    }

    [Fact]
    public async Task CollectionChanged_UpdatesComputedProperties()
    {
        var changedProps = new List<string>();
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName != null) changedProps.Add(e.PropertyName); };

        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "a" });
        await _vm.LoadPromptsAsync();

        Assert.Contains("ResultCount", changedProps);
        Assert.Contains("ResultCountText", changedProps);
        Assert.Contains("ShowEmptyDatabase", changedProps);
        Assert.Contains("ShowNoResults", changedProps);
    }

    [Fact]
    public void HandleEscape_ClearsSearch_ThenCloses()
    {
        var closeFired = false;
        _vm.CloseRequested += () => closeFired = true;

        // First Esc: clear search
        _vm.SearchText = "query";
        _vm.HandleEscapeCommand.Execute(null);
        Assert.Equal(string.Empty, _vm.SearchText);
        Assert.False(closeFired);

        // Second Esc: close
        _vm.HandleEscapeCommand.Execute(null);
        Assert.True(closeFired);
    }

    [Fact]
    public async Task LoadPrompts_CaseChange_PreservesSelection()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Test", Body = "test body" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "Other", Body = "other body" });
        await _vm.LoadPromptsAsync("Test");
        _vm.SelectedIndex = 0;
        _vm.SelectedPrompt = _vm.Prompts[0];

        // "test" with different case is same compare key
        await _vm.LoadPromptsAsync("test");
        Assert.Equal(1, _vm.SelectedPrompt!.Prompt.Id);
    }

    [Fact]
    public async Task ShowPalette_LoadFailure_ShowsErrorState()
    {
        _repo.ThrowOnSearch = true;
        await _vm.ReloadAsync();
        Assert.True(_vm.ShowLoadError);
        Assert.False(_vm.ShowEmptyDatabase);
    }

    [Fact]
    public async Task ShowPalette_LoadRecovery_ClearsTransientLoadError()
    {
        _vm.TransientLoadError = "Error occurred";
        Assert.True(_vm.ShowLoadError);

        // Successful load should clear error
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "A", Body = "a" });
        await _vm.LoadPromptsAsync();

        Assert.False(_vm.ShowLoadError);
        Assert.Null(_vm.TransientLoadError);
    }

    // ── P1 chip tests ───────────────────────────────────────────────────

    [Fact]
    public void ChipMergeRules_RecentExcludesPinned()
    {
        _vm.IsFilterPinned = true;
        Assert.True(_vm.IsFilterPinned);

        _vm.IsFilterRecent = true;
        Assert.True(_vm.IsFilterRecent);
        Assert.False(_vm.IsFilterPinned); // mutual exclusion
    }

    [Fact]
    public void ChipMergeRules_PinnedExcludesRecent()
    {
        _vm.IsFilterRecent = true;
        Assert.True(_vm.IsFilterRecent);

        _vm.IsFilterPinned = true;
        Assert.True(_vm.IsFilterPinned);
        Assert.False(_vm.IsFilterRecent); // mutual exclusion
    }

    [Fact]
    public void ChipMergeRules_TemplatesIndependent()
    {
        _vm.IsFilterPinned = true;
        _vm.IsFilterTemplates = true;
        Assert.True(_vm.IsFilterPinned);
        Assert.True(_vm.IsFilterTemplates);
    }

    [Fact]
    public void BuildCurrentQuery_PinnedChip_SetsPinnedFilter()
    {
        _vm.IsFilterPinned = true;
        var q = _vm.BuildCurrentQuery();
        Assert.True(q.PinnedFilter);
        Assert.Equal(SortMode.PinnedFirst, q.Sort);
        Assert.Null(q.RecentLimit);
    }

    [Fact]
    public void BuildCurrentQuery_RecentChip_SetsRecentLimit()
    {
        _vm.IsFilterRecent = true;
        var q = _vm.BuildCurrentQuery();
        Assert.Equal(SearchDefaults.MaxResults, q.RecentLimit);
        Assert.Equal(SortMode.Recent, q.Sort);
        Assert.Null(q.PinnedFilter);
    }

    [Fact]
    public void BuildCurrentQuery_TemplatesChip_SetsHasTemplate()
    {
        _vm.IsFilterTemplates = true;
        var q = _vm.BuildCurrentQuery();
        Assert.True(q.HasTemplate);
    }

    [Fact]
    public void BuildCurrentQuery_SortMode_AppliedWhenNoChipOverrides()
    {
        _vm.CurrentSortMode = SortMode.MostUsed;
        var q = _vm.BuildCurrentQuery();
        Assert.Equal(SortMode.MostUsed, q.Sort);
    }

    [Fact]
    public void BuildCurrentQuery_SortMode_IgnoredWhenPinnedChip()
    {
        _vm.IsFilterPinned = true;
        _vm.CurrentSortMode = SortMode.MostUsed;
        var q = _vm.BuildCurrentQuery();
        Assert.Equal(SortMode.PinnedFirst, q.Sort); // chip wins
    }

    [Fact]
    public void BuildCurrentQuery_WithSearchText_MergesTextAndChips()
    {
        _vm.SearchText = "hello #email";
        _vm.IsFilterTemplates = true;
        var q = _vm.BuildCurrentQuery();
        Assert.Contains("hello", q.FreeTextTerms);
        Assert.Contains("email", q.IncludeTags);
        Assert.True(q.HasTemplate);
    }

    [Fact]
    public async Task LoadPrompts_ChipChange_ResetsSelectionAsQueryChanged()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "P1", Body = "B", IsPinned = true });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "P2", Body = "B", IsPinned = false });
        await _vm.LoadPromptsAsync();
        _vm.SelectedIndex = 1;
        _vm.SelectedPrompt = _vm.Prompts[1];

        // Toggling chip = different query fingerprint → reset to first
        _vm.IsFilterPinned = true;
        await Task.Delay(50); // chip triggers RequeryAsync
        Assert.Equal(0, _vm.SelectedIndex);
    }

    [Fact]
    public void CreateWithTitle_MultiTag_UsesFirstIncludeTag()
    {
        string? capturedTag = null;
        _vm.CreateWithTitleRequested += (_, tag, _) => capturedTag = tag;

        _vm.SearchText = "#email #important hello";
        _vm.CreateWithTitleCommand.Execute(null);

        Assert.Equal("email", capturedTag);
    }

    [Fact]
    public void CreateWithTitle_MultiLang_UsesFirstLangToken()
    {
        string? capturedLang = null;
        _vm.CreateWithTitleRequested += (_, _, lang) => capturedLang = lang;

        _vm.SearchText = "lang:en lang:ru hello";
        _vm.CreateWithTitleCommand.Execute(null);

        Assert.Equal("en", capturedLang);
    }

    // ── P2: QuickAdd integration tests ────────────────────────────────

    [Fact]
    public void EnterQuickAdd_SetsMode()
    {
        var log = new LoggerConfiguration().CreateLogger();
        var quickAdd = new QuickAddViewModel(_repo, _repo, _repo, log);
        _vm.InitializeQuickAdd(quickAdd);

        _vm.EnterQuickAddCommand.Execute(null);

        Assert.Equal(PaletteMode.QuickAdd, _vm.Mode);
    }

    [Fact]
    public void HandleEscape_InQuickAdd_ReturnsToList()
    {
        var log = new LoggerConfiguration().CreateLogger();
        var quickAdd = new QuickAddViewModel(_repo, _repo, _repo, log);
        _vm.InitializeQuickAdd(quickAdd);

        _vm.Mode = PaletteMode.QuickAdd;
        _vm.HandleEscapeCommand.Execute(null);

        Assert.Equal(PaletteMode.List, _vm.Mode);
    }

    [Fact]
    public async Task FocusOnNewPrompt_FoundInCurrentContext_PreservesFilters()
    {
        _repo.Prompts.AddRange(new[]
        {
            new Prompt { Id = 1, Title = "Alpha" },
            new Prompt { Id = 2, Title = "Beta" },
        });

        var log = new LoggerConfiguration().CreateLogger();
        var quickAdd = new QuickAddViewModel(_repo, _repo, _repo, log);
        _vm.InitializeQuickAdd(quickAdd);

        // Simulate prompt creation: QuickAdd fires PromptCreated -> VM switches mode and selects
        _vm.Mode = PaletteMode.QuickAdd;
        var newPrompt = new Prompt { Id = 3, Title = "Gamma" };
        _repo.Prompts.Add(newPrompt);
        newPrompt.Id = 3;

        // Trigger same path as OnPromptCreated
        await _vm.LoadPromptsAsync();
        var target = _vm.Prompts.FirstOrDefault(p => p.Prompt.Id == 3);

        Assert.NotNull(target);
    }

    [Fact]
    public void RequestUpdateCommand_RaisesUpdateRequested()
    {
        var fired = false;
        _vm.UpdateRequested += () => fired = true;

        _vm.RequestUpdateCommand.Execute(null);

        Assert.True(fired);
    }

    [Fact]
    public void RequestUpdateCommand_DoesNotThrow_WhenNoSubscribers()
    {
        var ex = Record.Exception(() => _vm.RequestUpdateCommand.Execute(null));
        Assert.Null(ex);
    }

    [Fact]
    public void QuickAdd_EnterPrefillsFromSearchDSL()
    {
        var log = new LoggerConfiguration().CreateLogger();
        var quickAdd = new QuickAddViewModel(_repo, _repo, _repo, log);
        _vm.InitializeQuickAdd(quickAdd);

        _vm.SearchText = "#email hello world lang:en";
        _vm.EnterQuickAddCommand.Execute(null);

        Assert.Equal("hello world", quickAdd.Title);
        Assert.Equal("email", quickAdd.TagsInput);
        Assert.Equal("en", quickAdd.Lang);
    }

    // ── Long lists ────────────────────────────────────────────────────

    private void AddPrompts(int count)
    {
        for (var i = 1; i <= count; i++)
            _repo.Prompts.Add(new Prompt { Id = i, Title = $"P{i}", Body = $"Body{i}" });
    }

    [Theory]
    [InlineData("")]
    [InlineData("P")]
    public async Task LoadMore_120Prompts_ReachesAllAndKeepsSelection(string search)
    {
        AddPrompts(120);
        _vm.SearchText = search;
        await _vm.LoadPromptsAsync();
        Assert.Equal(50, _vm.Prompts.Count);
        var first50 = _vm.Prompts.ToList();
        _vm.SelectedIndex = 7;
        var selected = _vm.SelectedPrompt;

        await _vm.LoadMoreAsync();
        await _vm.LoadMoreAsync();
        await _vm.LoadMoreAsync();

        Assert.Equal(120, _vm.Prompts.Select(p => p.Prompt.Id).Distinct().Count());
        Assert.Equal(first50, _vm.Prompts.Take(50)); // the same cards in the same order: nothing jumps
        Assert.Same(selected, _vm.SelectedPrompt);
        Assert.Equal("120 prompts", _vm.ResultCountText);
    }

    [Fact]
    public async Task MoveDown_LastLoadedPrompt_LoadsNextPage()
    {
        AddPrompts(60);
        await _vm.LoadPromptsAsync();
        _vm.SelectedIndex = 49;

        await _vm.MoveDownCommand.ExecuteAsync(null);

        Assert.Equal(50, _vm.SelectedIndex);
        Assert.Equal(60, _vm.Prompts.Count);
    }

    [Fact]
    public async Task MoveBy_PastTheEnds_StopsAtFirstAndLast()
    {
        AddPrompts(5);
        await _vm.LoadPromptsAsync();

        _vm.MoveBy(100);
        Assert.Equal(4, _vm.SelectedIndex);
        _vm.MoveBy(-100);
        Assert.Equal(0, _vm.SelectedIndex);
    }

    // ── Reloading ─────────────────────────────────────────────────────

    [Fact]
    public async Task LoadPrompts_SameQuery_KeepsCardsAndExpansion()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Long", Body = new string('x', 300) });
        await _vm.LoadPromptsAsync();
        var card = _vm.Prompts[0];
        card.IsExpanded = true;

        await _vm.LoadPromptsAsync();

        Assert.Same(card, _vm.Prompts[0]);
        Assert.True(card.IsExpanded);
    }

    [Fact]
    public async Task LoadPrompts_SelectedPromptDeleted_SelectsNextOne()
    {
        AddPrompts(5);
        await _vm.LoadPromptsAsync();
        _vm.SelectedIndex = 2;
        var next = _vm.Prompts[3].Prompt.Id;

        _repo.Prompts.RemoveAll(p => p.Id == _vm.SelectedPrompt!.Prompt.Id);
        await _vm.LoadPromptsAsync();

        Assert.Equal(next, _vm.SelectedPrompt!.Prompt.Id);
    }

    [Fact]
    public async Task LoadPrompts_PromptPinned_MovesItWithoutScrolling()
    {
        AddPrompts(5);
        await _vm.LoadPromptsAsync();
        _vm.SelectedIndex = 3;
        var card = _vm.SelectedPrompt!;
        var scrolls = 0;
        _vm.SelectionScrollRequested += () => scrolls++;

        card.Prompt.IsPinned = true;
        await _vm.LoadPromptsAsync();

        Assert.Same(card, _vm.SelectedPrompt);
        Assert.Equal(0, _vm.SelectedIndex);
        Assert.Equal(0, scrolls);
    }

    [Fact]
    public async Task LoadPrompts_OlderLoadFinishesLast_IsIgnored()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Alpha", Body = "a1" });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "Beta", Body = "b2" });
        var gate = new TaskCompletionSource();
        _repo.NextSearchDelay = gate.Task;

        var older = _vm.LoadPromptsAsync("Alpha");
        await _vm.LoadPromptsAsync("Beta");
        gate.SetResult();
        await older;

        Assert.Equal("Beta", Assert.Single(_vm.Prompts).Prompt.Title);
    }

    [Fact]
    public async Task LoadPrompts_ReloadFails_KeepsListAndShowsError()
    {
        AddPrompts(3);
        await _vm.LoadPromptsAsync();
        _repo.ThrowOnSearch = true;

        await _vm.LoadPromptsAsync();

        Assert.Equal(3, _vm.Prompts.Count);
        Assert.True(_vm.ShowLoadError);
    }

    [Fact]
    public async Task Paste_RightAfterTyping_UsesNewResults()
    {
        _repo.Prompts.Add(new Prompt { Id = 1, Title = "Alpha", Body = "a1", IsPinned = true });
        _repo.Prompts.Add(new Prompt { Id = 2, Title = "Beta", Body = "b2" });
        var vm = new PaletteViewModel(new SearchRankingService(_repo, _repo), _repo, new LoggerConfiguration().CreateLogger(), debounceMs: 60_000);
        await vm.LoadPromptsAsync();
        Prompt? pasted = null;
        vm.PasteRequested += p => pasted = p;

        vm.SearchText = "Beta";
        await vm.PasteCommand.ExecuteAsync(null);

        Assert.Equal("Beta", pasted!.Title);
    }

    // ── Saved prompts ─────────────────────────────────────────────────

    [Fact]
    public async Task ReloadAndSelect_PromptVisible_SelectsIt()
    {
        AddPrompts(5);

        await _vm.ReloadAndSelectAsync(2);

        Assert.Equal(2, _vm.SelectedPrompt!.Prompt.Id);
        Assert.False(_vm.ShowNewPromptBanner);
    }

    [Fact]
    public async Task RevealNewPrompt_HiddenBySearch_ClearsFiltersAndSelects()
    {
        AddPrompts(80);
        _vm.SearchText = "NonExistent";
        _vm.IsFilterPinned = true;
        await _vm.ReloadAndSelectAsync(1); // the oldest one, on the second page
        Assert.True(_vm.ShowNewPromptBanner);

        await _vm.RevealNewPromptCommand.ExecuteAsync(null);

        Assert.Equal(1, _vm.SelectedPrompt!.Prompt.Id);
        Assert.Equal(string.Empty, _vm.SearchText);
        Assert.False(_vm.IsFilterPinned);
        Assert.False(_vm.ShowNewPromptBanner);
    }

    [Fact]
    public void QuickAdd_OpenDuplicate_OpensThatPromptInEditor()
    {
        AddPrompts(3);
        var quickAdd = new QuickAddViewModel(_repo, _repo, _repo, new LoggerConfiguration().CreateLogger());
        _vm.InitializeQuickAdd(quickAdd);
        _vm.EnterQuickAddCommand.Execute(null);
        Prompt? edited = null;
        _vm.EditRequested += p => edited = p;

        quickAdd.DuplicateId = 2;
        quickAdd.OpenDuplicateCommand.Execute(null);

        Assert.Equal(2, edited!.Id);
        Assert.Equal(PaletteMode.List, _vm.Mode);
    }

    // ── Copying ───────────────────────────────────────────────────────

    [Fact]
    public async Task ShowCopied_ShowsToastAndMarksCard()
    {
        AddPrompts(2);
        await _vm.LoadPromptsAsync();

        _vm.ShowCopied(1);

        Assert.Equal("Copied to clipboard", _vm.ToastText);
        Assert.False(_vm.ToastIsError);
        Assert.Equal(1, Assert.Single(_vm.Prompts, p => p.IsCopied).Prompt.Id);
    }

    [Fact]
    public async Task CopyPrompt_WithCard_CopiesThatCardNotTheSelectedOne()
    {
        AddPrompts(3);
        await _vm.LoadPromptsAsync();
        Prompt? copied = null;
        _vm.CopyRequested += p => copied = p;

        await _vm.CopyPromptCommand.ExecuteAsync(_vm.Prompts[2]);

        Assert.Same(_vm.Prompts[2].Prompt, copied);
    }

    // ── Search box helpers ────────────────────────────────────────────

    [Fact]
    public void FilterByTag_AddsTagOnce()
    {
        _vm.SearchText = "hello";

        _vm.FilterByTagCommand.Execute("code review");
        _vm.FilterByTagCommand.Execute("code review");

        Assert.Equal("hello #\"code review\"", _vm.SearchText);
        Assert.Equal(["code review"], _vm.BuildCurrentQuery().IncludeTags);
    }

    [Fact]
    public void EnterHint_WithoutTarget_SaysCopy()
    {
        _vm.HasTarget = false;
        Assert.Equal("copy", _vm.EnterHint);
        _vm.HasTarget = true;
        Assert.Equal("paste", _vm.EnterHint);
    }

    // ── Undo ──────────────────────────────────────────────────────────

    [Fact]
    public void UndoDelete_RestoresLastDeletedOnce()
    {
        var restored = new List<Prompt>();
        _vm.UndoDeleteRequested += restored.Add;
        var prompt = new Prompt { Title = "Gone" };

        _vm.ShowDeleted(prompt);
        Assert.True(_vm.ToastOffersUndo);
        _vm.OnPaletteHidden(); // closing the palette does not lose the prompt
        _vm.UndoDeleteCommand.Execute(null);
        _vm.UndoDeleteCommand.Execute(null);

        Assert.Same(prompt, Assert.Single(restored));
        Assert.False(_vm.CanUndoDelete);
    }
}
