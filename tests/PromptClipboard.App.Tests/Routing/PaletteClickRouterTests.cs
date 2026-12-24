namespace PromptClipboard.App.Tests.Routing;

using PromptClipboard.App.Routing;

public sealed class PaletteClickRouterTests
{
    [Theory]
    [InlineData(1, false, ClickRoutingAction.Select)]
    [InlineData(2, false, ClickRoutingAction.SelectAndPaste)]
    [InlineData(3, false, ClickRoutingAction.SelectAndPaste)]
    [InlineData(1, true, ClickRoutingAction.Select)]
    [InlineData(2, true, ClickRoutingAction.Select)]
    public void MouseDown_ClickCountAndTarget_ReturnsAction(int clickCount, bool isInteractive, ClickRoutingAction expected)
        => Assert.Equal(expected, PaletteClickRouter.RouteMouseDown(clickCount, isInteractive));
}
