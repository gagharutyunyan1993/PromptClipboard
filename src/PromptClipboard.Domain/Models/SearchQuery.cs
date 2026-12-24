namespace PromptClipboard.Domain.Models;

public sealed record SearchQuery
{
    public IReadOnlyList<string> FreeTextTerms { get; init; } = [];

    /// <summary>
    /// The free-text terms that were typed in quotes. They match exactly; all other terms match as prefixes.
    /// Always a subset of <see cref="FreeTextTerms"/>.
    /// </summary>
    public IReadOnlyList<string> ExactTerms { get; init; } = [];

    public IReadOnlyList<string> IncludeTags { get; init; } = [];
    public IReadOnlyList<string> ExcludeTags { get; init; } = [];
    public IReadOnlyList<string> ExcludeWords { get; init; } = [];
    public string? FolderFilter { get; init; }
    public string? LangFilter { get; init; }
    public bool? PinnedFilter { get; init; }
    public bool? HasTemplate { get; init; }
    public int? RecentLimit { get; init; }
    public SortMode Sort { get; init; } = SortMode.Relevance;
    public bool IsTruncated { get; init; }

    /// <summary>
    /// How many prompts to return. It grows by a page when the user scrolls to the end of the list.
    /// It is not a filter: two queries that differ only in Limit are the same search.
    /// </summary>
    public int Limit { get; init; } = SearchDefaults.MaxResults;

    public bool HasPositiveTerms => FreeTextTerms.Count > 0;
    public bool HasNegativeTerms => ExcludeWords.Count > 0 || ExcludeTags.Count > 0;
    public bool IsNegativeOnly => !HasPositiveTerms && HasNegativeTerms;
}

public enum SortMode { Relevance, Recent, MostUsed, PinnedFirst }
