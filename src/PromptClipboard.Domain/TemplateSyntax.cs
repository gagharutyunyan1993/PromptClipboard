namespace PromptClipboard.Domain;

using System.Text.RegularExpressions;

/// <summary>
/// The one definition of a template placeholder: {{name}} or {{name|default=value}}.
/// The template engine, the "Template" badge and the is:template filter all use it,
/// so a prompt cannot be marked as a template and then be pasted without being filled in.
/// </summary>
public static partial class TemplateSyntax
{
    /// <summary>Groups: "name" and, when a default is given, "default".</summary>
    [GeneratedRegex(@"\{\{\s*(?<name>\w+(?:[ \-]+\w+)*)\s*(?:\|\s*default\s*=(?<default>[^}]*))?\}\}")]
    public static partial Regex Placeholder();

    public static bool HasPlaceholders(string? text)
        => !string.IsNullOrEmpty(text) && Placeholder().IsMatch(text);
}
