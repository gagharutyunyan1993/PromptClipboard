namespace PromptClipboard.App.Helpers;

/// <summary>Completes the last tag of a comma separated list.</summary>
public static class TagCompletion
{
    private const int MaxSuggestions = 5;

    public static IEnumerable<string> Suggest(IEnumerable<string> allTags, string input)
    {
        var typed = input.Split(',').Select(t => t.Trim()).ToList();
        var last = typed[^1];
        if (last.Length == 0) return [];

        return allTags
            .Where(t => t.Contains(last, StringComparison.OrdinalIgnoreCase) && !typed.Contains(t, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(t => t.StartsWith(last, StringComparison.OrdinalIgnoreCase))
            .Take(MaxSuggestions);
    }

    /// <summary>Replaces the last, half typed tag and gets ready for the next one.</summary>
    public static string Accept(string input, string tag)
    {
        var comma = input.LastIndexOf(',');
        return (comma < 0 ? string.Empty : input[..comma] + ", ") + tag + ", ";
    }
}
