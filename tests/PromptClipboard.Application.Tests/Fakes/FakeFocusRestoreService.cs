namespace PromptClipboard.Application.Tests.Fakes;

using PromptClipboard.Domain.Interfaces;

internal sealed class FakeFocusRestoreService : IFocusRestoreService
{
    public bool RestoreFocusResult { get; set; } = true;

    public Action? OnRestore { get; set; }

    public bool RestoreFocus(IntPtr targetHwnd)
    {
        OnRestore?.Invoke();
        return RestoreFocusResult;
    }
}
