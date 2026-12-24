namespace PromptClipboard.App.Helpers;

using System.Windows.Input;

public static class HotkeyText
{
    /// <summary>Whether the combination can be a global hotkey without taking a common shortcut from other apps.</summary>
    public static bool IsAllowed(ModifierKeys modifiers, Key key)
    {
        if (IsModifier(key) || key is Key.None or Key.Escape or Key.Tab) return false;
        if (modifiers == ModifierKeys.Alt && key == Key.F4) return false;

        var count = new[] { ModifierKeys.Control, ModifierKeys.Alt, ModifierKeys.Shift, ModifierKeys.Windows }
            .Count(m => modifiers.HasFlag(m));
        return count >= 2 || (count == 1 && modifiers != ModifierKeys.Shift && key is >= Key.F1 and <= Key.F24);
    }

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    /// <summary>For example Ctrl+Shift+Q. The numbers are the ones of the Win32 RegisterHotKey function.</summary>
    public static string Format(uint modifiers, uint vk)
    {
        // ModifierKeys has the same values as MOD_ALT, MOD_CONTROL, MOD_SHIFT and MOD_WIN
        var mods = (ModifierKeys)modifiers;
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(FormatKey(KeyInterop.KeyFromVirtualKey((int)vk)));
        return string.Join("+", parts);
    }

    private static string FormatKey(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.Oem1 => ";",
        Key.Oem2 => "/",
        Key.Oem3 => "`",
        Key.Oem4 => "[",
        Key.Oem5 => "\\",
        Key.Oem6 => "]",
        Key.Oem7 => "'",
        Key.Return => "Enter",
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        _ => key.ToString(),
    };
}
