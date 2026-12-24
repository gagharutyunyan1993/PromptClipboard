namespace PromptClipboard.App.Tests.Routing;

using System.Windows.Input;
using PromptClipboard.App.Routing;

public sealed class PaletteKeyboardRouterTests
{
    // --- Arrow keys in QuickAdd = pass-through ---

    [Fact]
    public void ArrowDown_QuickAdd_ReturnsNone()
    {
        var result = Route(Key.Down, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    [Fact]
    public void ArrowUp_QuickAdd_ReturnsNone()
    {
        var result = Route(Key.Up, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    // --- Arrow keys in List mode = navigation ---

    [Fact]
    public void ArrowDown_ListMode_ReturnsMoveDown()
    {
        var result = Route(Key.Down);
        Assert.Equal(KeyRoutingAction.MoveDown, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void ArrowUp_ListMode_ReturnsMoveUp()
    {
        var result = Route(Key.Up);
        Assert.Equal(KeyRoutingAction.MoveUp, result.Action);
        Assert.True(result.Handled);
    }

    // --- Enter variants ---

    [Fact]
    public void Enter_NoMod_ListMode_ReturnsPaste()
    {
        var result = Route(Key.Enter);
        Assert.Equal(KeyRoutingAction.Paste, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void Enter_NoMod_QuickAdd_ReturnsNone()
    {
        var result = Route(Key.Enter, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    [Fact]
    public void Enter_Ctrl_ListMode_ReturnsPasteAsText()
    {
        var result = Route(Key.Enter, ModifierKeys.Control);
        Assert.Equal(KeyRoutingAction.PasteAsText, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void Enter_Ctrl_QuickAdd_ReturnsQuickAddSave()
    {
        var result = Route(Key.Enter, ModifierKeys.Control, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.QuickAddSave, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void Enter_Alt_ListMode_ReturnsOpenEditor()
    {
        var result = Route(Key.Enter, ModifierKeys.Alt);
        Assert.Equal(KeyRoutingAction.OpenEditor, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void Enter_Alt_QuickAdd_HandledNoAction()
    {
        var result = Route(Key.Enter, ModifierKeys.Alt, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.True(result.Handled);
    }

    // --- Ctrl+S ---

    [Fact]
    public void CtrlS_QuickAdd_ReturnsQuickAddSave()
    {
        var result = Route(Key.S, ModifierKeys.Control, isQuickAdd: true);
        Assert.Equal(KeyRoutingAction.QuickAddSave, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void CtrlS_ListMode_ReturnsNone()
    {
        var result = Route(Key.S, ModifierKeys.Control);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    // --- Escape ---

    [Fact]
    public void Escape_ReturnsHandleEscape()
    {
        var result = Route(Key.Escape);
        Assert.Equal(KeyRoutingAction.HandleEscape, result.Action);
        Assert.True(result.Handled);
    }

    // --- Create shortcuts ---

    [Fact]
    public void CtrlN_ReturnsEnterQuickAdd()
    {
        var result = Route(Key.N, ModifierKeys.Control);
        Assert.Equal(KeyRoutingAction.EnterQuickAdd, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void CtrlAltN_ReturnsCreate()
    {
        var result = Route(Key.N, ModifierKeys.Control | ModifierKeys.Alt);
        Assert.Equal(KeyRoutingAction.Create, result.Action);
        Assert.True(result.Handled);
    }

    [Fact]
    public void CtrlShiftN_ReturnsCreateWithTitle()
    {
        var result = Route(Key.N, ModifierKeys.Control | ModifierKeys.Shift);
        Assert.Equal(KeyRoutingAction.CreateWithTitle, result.Action);
        Assert.True(result.Handled);
    }

    // --- Unrecognized keys ---

    [Fact]
    public void UnrecognizedKey_ReturnsNone()
    {
        var result = Route(Key.F12);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    [Fact]
    public void Letter_NoModifier_ReturnsNone()
    {
        var result = Route(Key.A);
        Assert.Equal(KeyRoutingAction.None, result.Action);
        Assert.False(result.Handled);
    }

    // --- Copy ---

    [Fact]
    public void CtrlC_NoSelection_CopiesPrompt()
        => AssertHandled(KeyRoutingAction.Copy, Route(Key.C, ModifierKeys.Control));

    [Fact]
    public void CtrlC_TextSelected_LeftToTextBox()
        => AssertPassThrough(PaletteKeyboardRouter.Route(new KeyInput(Key.C, ModifierKeys.Control, false, HasTextSelection: true)));

    [Fact]
    public void CtrlC_QuickAdd_LeftToTextBox()
        => AssertPassThrough(Route(Key.C, ModifierKeys.Control, isQuickAdd: true));

    [Fact]
    public void CtrlN_QuickAdd_HandledNoAction()
        => AssertHandled(KeyRoutingAction.None, Route(Key.N, ModifierKeys.Control, isQuickAdd: true));

    // --- Focus ---

    [Theory]
    [InlineData(Key.Enter, PaletteFocus.Button)]
    [InlineData(Key.Space, PaletteFocus.Button)]
    [InlineData(Key.Down, PaletteFocus.ComboBox)]
    [InlineData(Key.Enter, PaletteFocus.OpenComboBox)]
    [InlineData(Key.Escape, PaletteFocus.OpenComboBox)]
    public void Key_FocusedControlNeedsIt_PassesThrough(Key key, PaletteFocus focus)
        => AssertPassThrough(PaletteKeyboardRouter.Route(new KeyInput(key, ModifierKeys.None, false, focus)));

    [Theory]
    [InlineData(PaletteFocus.SearchBox, false, true)]
    [InlineData(PaletteFocus.SearchBox, true, false)]
    [InlineData(PaletteFocus.Other, true, true)]
    public void Delete_DependsOnFocusAndSearchText(PaletteFocus focus, bool hasSearchText, bool deletesPrompt)
    {
        var result = PaletteKeyboardRouter.Route(new KeyInput(Key.Delete, ModifierKeys.None, false, focus, HasSearchText: hasSearchText));
        Assert.Equal(deletesPrompt ? KeyRoutingAction.Delete : KeyRoutingAction.None, result.Action);
        Assert.Equal(deletesPrompt, result.Handled);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void CtrlZ_UndoesDeleteUnlessTheTextNeedsIt(bool canUndo, bool hasSearchText, bool undoes)
    {
        var result = PaletteKeyboardRouter.Route(new KeyInput(
            Key.Z, ModifierKeys.Control, false, HasSearchText: hasSearchText, CanUndoDelete: canUndo));
        Assert.Equal(new KeyRoutingResult(undoes ? KeyRoutingAction.UndoDelete : KeyRoutingAction.None, undoes), result);
    }

    // --- List shortcuts ---

    [Theory]
    [InlineData(Key.PageDown, ModifierKeys.None, KeyRoutingAction.PageDown)]
    [InlineData(Key.PageUp, ModifierKeys.None, KeyRoutingAction.PageUp)]
    [InlineData(Key.Home, ModifierKeys.Control, KeyRoutingAction.MoveToFirst)]
    [InlineData(Key.End, ModifierKeys.Control, KeyRoutingAction.MoveToLast)]
    [InlineData(Key.Down, ModifierKeys.Control, KeyRoutingAction.ScrollDown)]
    [InlineData(Key.Up, ModifierKeys.Control, KeyRoutingAction.ScrollUp)]
    [InlineData(Key.Space, ModifierKeys.Control, KeyRoutingAction.ToggleExpanded)]
    [InlineData(Key.C, ModifierKeys.Control | ModifierKeys.Shift, KeyRoutingAction.CopyRaw)]
    [InlineData(Key.E, ModifierKeys.Control, KeyRoutingAction.OpenEditor)]
    [InlineData(Key.D, ModifierKeys.Control, KeyRoutingAction.Duplicate)]
    [InlineData(Key.P, ModifierKeys.Control, KeyRoutingAction.TogglePin)]
    [InlineData(Key.F, ModifierKeys.Control, KeyRoutingAction.FocusSearch)]
    [InlineData(Key.OemComma, ModifierKeys.Control, KeyRoutingAction.OpenSettings)]
    public void Shortcut_ListMode_ReturnsAction(Key key, ModifierKeys modifiers, KeyRoutingAction expected)
    {
        AssertHandled(expected, Route(key, modifiers));
        AssertPassThrough(Route(key, modifiers, isQuickAdd: true));
    }

    // --- Helpers ---

    private static void AssertHandled(KeyRoutingAction expected, KeyRoutingResult result)
        => Assert.Equal(new KeyRoutingResult(expected, true), result);

    private static void AssertPassThrough(KeyRoutingResult result)
        => Assert.Equal(new KeyRoutingResult(KeyRoutingAction.None, false), result);

    private static KeyRoutingResult Route(
        Key key,
        ModifierKeys modifiers = ModifierKeys.None,
        bool isQuickAdd = false)
        => PaletteKeyboardRouter.Route(new KeyInput(key, modifiers, isQuickAdd));
}
