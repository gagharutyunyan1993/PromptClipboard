namespace PromptClipboard.App.Tests;

using PromptClipboard.App.Helpers;
using System.Windows.Input;

public sealed class HotkeyTextTests
{
    [Theory]
    [InlineData(6u, 0x51u, "Ctrl+Shift+Q")]
    [InlineData(3u, 0x31u, "Ctrl+Alt+1")]
    [InlineData(8u, 0x78u, "Win+F9")]
    [InlineData(6u, 0x20u, "Ctrl+Shift+Space")]
    public void Format_ReturnsReadableName(uint modifiers, uint vk, string expected)
        => Assert.Equal(expected, HotkeyText.Format(modifiers, vk));

    [Theory]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, Key.Q, true)]
    [InlineData(ModifierKeys.Control, Key.F9, true)]
    [InlineData(ModifierKeys.Control, Key.C, false)]
    [InlineData(ModifierKeys.Shift, Key.F9, false)]
    [InlineData(ModifierKeys.None, Key.F5, false)]
    [InlineData(ModifierKeys.Alt, Key.F4, false)]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, Key.LeftShift, false)]
    public void IsAllowed_RejectsCommonShortcuts(ModifierKeys modifiers, Key key, bool expected)
        => Assert.Equal(expected, HotkeyText.IsAllowed(modifiers, key));
}
