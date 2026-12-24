namespace PromptClipboard.Application.Services;

using PromptClipboard.Domain.Models;
using System.Text.RegularExpressions;

public static partial class SearchQueryParser
{
    private const int MaxTokens = 20;

    /// <summary>The query text that filters by a tag: #email or #"code review".</summary>
    public static string ToTagToken(string tag)
        => tag.Any(char.IsWhiteSpace) || tag.StartsWith('"')
            ? $"#\"{tag.Replace("\"", "\"\"")}\""
            : "#" + tag;

    public static SearchQuery Parse(string rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
            return new SearchQuery();

        var tokens = Token().Matches(rawQuery);

        var freeText = new List<string>();
        var exactTerms = new List<string>();
        var includeTags = new List<string>();
        var excludeTags = new List<string>();
        var excludeWords = new List<string>();
        string? folderFilter = null;
        string? langFilter = null;
        bool? pinnedFilter = null;
        bool? hasTemplate = null;
        int? recentLimit = null;
        var sort = SortMode.Relevance;

        foreach (var token in tokens.Take(MaxTokens))
        {
            var prefix = token.Groups["prefix"].Value.ToLowerInvariant();
            var quoted = token.Groups["quoted"].Success;
            var value = quoted
                ? token.Groups["quoted"].Value.Replace("\"\"", "\"")
                : token.Groups["word"].Value;

            if (value.Length == 0) continue; // empty quotes

            if (prefix == "-#")
            {
                excludeTags.Add(value.ToLowerInvariant());
            }
            else if (prefix == "#")
            {
                includeTags.Add(value.ToLowerInvariant());
            }
            else if (prefix == "-")
            {
                excludeWords.Add(value);
            }
            else if (prefix == "lang:")
            {
                langFilter ??= value;
            }
            else if (prefix == "folder:")
            {
                folderFilter ??= value;
            }
            else if (quoted)
            {
                freeText.Add(value);
                exactTerms.Add(value);
            }
            else if (value.Equals("is:pinned", StringComparison.OrdinalIgnoreCase))
            {
                pinnedFilter = true;
            }
            else if (value.Equals("is:template", StringComparison.OrdinalIgnoreCase))
            {
                hasTemplate = true;
            }
            else
            {
                freeText.Add(value);
            }
        }

        return new SearchQuery
        {
            FreeTextTerms = freeText,
            ExactTerms = exactTerms,
            IncludeTags = includeTags,
            ExcludeTags = excludeTags,
            ExcludeWords = excludeWords,
            FolderFilter = folderFilter,
            LangFilter = langFilter,
            PinnedFilter = pinnedFilter,
            HasTemplate = hasTemplate,
            RecentLimit = recentLimit,
            Sort = sort,
            IsTruncated = tokens.Count > MaxTokens
        };
    }

    /// <summary>
    /// An optional prefix, then a quoted string (with "" for a quote inside it) or a bare word.
    /// A word without a prefix cannot start with a quote, so the search steps over a quote that is never closed.
    /// </summary>
    [GeneratedRegex("""(?>(?<prefix>-?#|(?:-|folder:|lang:)(?=\S))?)(?:"(?<quoted>(?:[^"]|"")*)"|(?<word>(?(prefix)\S|[^\s"])\S*))""", RegexOptions.IgnoreCase)]
    private static partial Regex Token();
}
