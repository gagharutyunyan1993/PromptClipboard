namespace PromptClipboard.App.Tests;

using PromptClipboard.App.Helpers;

public sealed class TagCompletionTests
{
    private static readonly string[] Tags = ["code", "decode", "email", "Перевод"];

    [Theory]
    [InlineData("", "")]
    [InlineData("email, ", "")]
    [InlineData("co", "code,decode")]
    [InlineData("code", "decode")]
    [InlineData("decode, co", "code")]
    [InlineData("пер", "Перевод")]
    public void Suggest_TypedText_ReturnsMatchingUnusedTags(string input, string expected)
        => Assert.Equal(expected, string.Join(",", TagCompletion.Suggest(Tags, input)));

    [Theory]
    [InlineData("em", "email, ")]
    [InlineData("work,em", "work, email, ")]
    public void Accept_ReplacesLastTag(string input, string expected)
        => Assert.Equal(expected, TagCompletion.Accept(input, "email"));
}
