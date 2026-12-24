namespace PromptClipboard.Infrastructure.Platform;

/// <summary>Makes the system title bar of a window dark, to match the dark content below it.</summary>
public static class DarkTitleBar
{
    public static void Apply(IntPtr hwnd)
    {
        var on = 1;
        // Older Windows 10 builds do not know this attribute; they keep the light title bar
        _ = NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
    }
}
