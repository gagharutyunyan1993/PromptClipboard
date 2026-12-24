namespace PromptClipboard.App.Routing;

public enum ClickRoutingAction
{
    Select,
    SelectAndPaste,
}

public static class PaletteClickRouter
{
    /// <param name="isInteractive">The press landed on something that handles clicks itself: a button or selectable text.</param>
    public static ClickRoutingAction RouteMouseDown(int clickCount, bool isInteractive)
        => clickCount >= 2 && !isInteractive ? ClickRoutingAction.SelectAndPaste : ClickRoutingAction.Select;
}
