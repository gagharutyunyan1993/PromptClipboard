namespace PromptClipboard.App.Routing;

using System.Windows.Input;

public enum KeyRoutingAction
{
    None,
    MoveDown,
    MoveUp,
    PageDown,
    PageUp,
    MoveToFirst,
    MoveToLast,
    ScrollDown,
    ScrollUp,
    ToggleExpanded,
    Paste,
    PasteAsText,
    Copy,
    CopyRaw,
    OpenEditor,
    Duplicate,
    TogglePin,
    Delete,
    UndoDelete,
    HandleEscape,
    FocusSearch,
    OpenSettings,
    EnterQuickAdd,
    Create,
    CreateWithTitle,
    QuickAddSave,
}

/// <summary>What has the keyboard focus inside the palette.</summary>
public enum PaletteFocus
{
    SearchBox,
    Button,
    ComboBox,
    OpenComboBox,
    Other,
}

public record KeyInput(
    Key Key,
    ModifierKeys Modifiers,
    bool IsQuickAddMode,
    PaletteFocus Focus = PaletteFocus.SearchBox,
    bool HasTextSelection = false,
    bool HasSearchText = false,
    bool CanUndoDelete = false);

public record KeyRoutingResult(KeyRoutingAction Action, bool Handled);

public static class PaletteKeyboardRouter
{
    private const ModifierKeys None = ModifierKeys.None;
    private const ModifierKeys Ctrl = ModifierKeys.Control;
    private const ModifierKeys Alt = ModifierKeys.Alt;
    private const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift;
    private const ModifierKeys CtrlAlt = ModifierKeys.Control | ModifierKeys.Alt;

    private static readonly KeyRoutingResult PassThrough = new(KeyRoutingAction.None, false);

    public static KeyRoutingResult Route(KeyInput input)
        => input.IsQuickAddMode ? RouteQuickAdd(input) : RouteList(input);

    private static KeyRoutingResult RouteQuickAdd(KeyInput input) => (input.Modifiers, input.Key) switch
    {
        (Ctrl, Key.Enter or Key.S) => Handle(KeyRoutingAction.QuickAddSave),
        (_, Key.Escape) => Handle(KeyRoutingAction.HandleEscape),

        // The form is already open: starting over would lose the typed text
        (Ctrl or CtrlShift, Key.N) or (Alt, Key.Enter) => Handle(KeyRoutingAction.None),

        _ => PassThrough,
    };

    private static KeyRoutingResult RouteList(KeyInput input)
    {
        // An open drop-down needs the arrows, Enter and Esc itself
        if (input.Focus == PaletteFocus.OpenComboBox)
            return PassThrough;

        return (input.Modifiers, input.Key) switch
        {
            (None, Key.Up or Key.Down) when input.Focus == PaletteFocus.ComboBox => PassThrough,
            (None, Key.Enter or Key.Space) when input.Focus == PaletteFocus.Button => PassThrough,

            (None, Key.Down) => Handle(KeyRoutingAction.MoveDown),
            (None, Key.Up) => Handle(KeyRoutingAction.MoveUp),
            (None, Key.PageDown) => Handle(KeyRoutingAction.PageDown),
            (None, Key.PageUp) => Handle(KeyRoutingAction.PageUp),
            (Ctrl, Key.Home) => Handle(KeyRoutingAction.MoveToFirst),
            (Ctrl, Key.End) => Handle(KeyRoutingAction.MoveToLast),
            (Ctrl, Key.Down) => Handle(KeyRoutingAction.ScrollDown),
            (Ctrl, Key.Up) => Handle(KeyRoutingAction.ScrollUp),
            (Ctrl, Key.Space) => Handle(KeyRoutingAction.ToggleExpanded),

            (None, Key.Enter) => Handle(KeyRoutingAction.Paste),
            (Ctrl, Key.Enter) => Handle(KeyRoutingAction.PasteAsText),
            (Ctrl, Key.C) when !input.HasTextSelection => Handle(KeyRoutingAction.Copy),
            (CtrlShift, Key.C) => Handle(KeyRoutingAction.CopyRaw),
            (Alt, Key.Enter) or (Ctrl, Key.E) => Handle(KeyRoutingAction.OpenEditor),
            (Ctrl, Key.D) => Handle(KeyRoutingAction.Duplicate),
            (Ctrl, Key.P) => Handle(KeyRoutingAction.TogglePin),
            (None, Key.Delete) when input.Focus != PaletteFocus.SearchBox || !input.HasSearchText
                => Handle(KeyRoutingAction.Delete),

            // With text in the search box Ctrl+Z belongs to the text
            (Ctrl, Key.Z) when input.CanUndoDelete && (input.Focus != PaletteFocus.SearchBox || !input.HasSearchText)
                => Handle(KeyRoutingAction.UndoDelete),

            (_, Key.Escape) => Handle(KeyRoutingAction.HandleEscape),
            (Ctrl, Key.F) => Handle(KeyRoutingAction.FocusSearch),
            (Ctrl, Key.OemComma) => Handle(KeyRoutingAction.OpenSettings),
            (Ctrl, Key.N) => Handle(KeyRoutingAction.EnterQuickAdd),
            (CtrlAlt, Key.N) => Handle(KeyRoutingAction.Create),
            (CtrlShift, Key.N) => Handle(KeyRoutingAction.CreateWithTitle),

            _ => PassThrough,
        };
    }

    private static KeyRoutingResult Handle(KeyRoutingAction action) => new(action, true);
}
