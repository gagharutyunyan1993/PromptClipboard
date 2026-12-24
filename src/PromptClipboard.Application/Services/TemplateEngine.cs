namespace PromptClipboard.Application.Services;

using PromptClipboard.Domain;
using System.Text.RegularExpressions;

public sealed class TemplateEngine
{
    private const string DateMacro = "date";
    private const string TimeMacro = "time";
    private const string ClipboardMacro = "clipboard";

    public record TemplateVariable(string Name, string? DefaultValue);

    /// <summary>Every placeholder once, built-in macros included. Names are case-insensitive.</summary>
    public List<TemplateVariable> ExtractVariables(string body)
    {
        var variables = new List<TemplateVariable>();

        foreach (Match match in TemplateSyntax.Placeholder().Matches(body))
        {
            var name = match.Groups["name"].Value;
            var defaultValue = match.Groups["default"].Success ? match.Groups["default"].Value : null;

            var known = variables.FindIndex(v => Same(v.Name, name));
            if (known < 0)
                variables.Add(new TemplateVariable(name, defaultValue));
            else if (variables[known].DefaultValue == null && defaultValue != null)
                variables[known] = variables[known] with { DefaultValue = defaultValue };
        }

        return variables;
    }

    /// <summary>
    /// The placeholders the user has to fill in. {{date}} and {{time}} are computed;
    /// {{clipboard}} is only asked for when the clipboard has no text to offer.
    /// </summary>
    public List<TemplateVariable> ExtractUserVariables(string body, bool hasClipboardText)
        => ExtractVariables(body)
            .Where(v => !Same(v.Name, DateMacro) && !Same(v.Name, TimeMacro)
                        && !(hasClipboardText && Same(v.Name, ClipboardMacro)))
            .ToList();

    public bool UsesClipboard(string body)
        => ExtractVariables(body).Any(v => Same(v.Name, ClipboardMacro));

    /// <summary>
    /// A value is inserted as given, even when it is empty. A placeholder with no value in the dictionary
    /// gets its default, or stays in the text if it has none.
    /// </summary>
    public string Resolve(string body, IReadOnlyDictionary<string, string> values)
    {
        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
            lookup[key] = value;

        return TemplateSyntax.Placeholder().Replace(body, match =>
        {
            var name = match.Groups["name"].Value;

            if (Same(name, DateMacro))
                return DateTime.Now.ToString("yyyy-MM-dd");
            if (Same(name, TimeMacro))
                return DateTime.Now.ToString("HH:mm");

            if (lookup.TryGetValue(name, out var value))
                return value;

            return match.Groups["default"].Success ? match.Groups["default"].Value : match.Value;
        });
    }

    public bool HasVariables(string body) => TemplateSyntax.HasPlaceholders(body);

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
}
