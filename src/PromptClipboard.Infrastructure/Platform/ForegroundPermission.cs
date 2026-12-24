namespace PromptClipboard.Infrastructure.Platform;

public static class ForegroundPermission
{
    private const int ASFW_ANY = -1;

    /// <summary>Lets another process activate its window. Works only while this one may do it itself.</summary>
    public static void GrantToAll() => NativeMethods.AllowSetForegroundWindow(ASFW_ANY);
}
