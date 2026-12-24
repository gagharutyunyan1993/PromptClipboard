namespace PromptClipboard.Infrastructure.Platform;

using PromptClipboard.Domain.Interfaces;
using System.Windows.Interop;
using Serilog;

public sealed class Win32HotkeyService : IHotkeyService
{
    // Two ids, so that a new hotkey can be registered before the old one is given up
    private int _hotkeyId = 1;
    private (uint Modifiers, uint Vk) _current;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private readonly ILogger _log;
    private bool _registered;

    public event Action? HotkeyPressed;

    public Win32HotkeyService(ILogger log)
    {
        _log = log;
    }

    public void Initialize(HwndSource hwndSource)
    {
        _hwndSource = hwndSource;
        _hwnd = hwndSource.Handle;
        hwndSource.AddHook(WndProc);
    }

    /// <summary>Replaces the current hotkey. If the new one is taken, the current one stays.</summary>
    public bool Register(uint modifiers, uint vk)
    {
        if (_hwnd == IntPtr.Zero)
        {
            _log.Error("Cannot register hotkey: HwndSource not initialized");
            return false;
        }

        if (_registered && _current == (modifiers, vk)) return true;

        var newId = 3 - _hotkeyId;
        if (NativeMethods.RegisterHotKey(_hwnd, newId, modifiers | NativeMethods.MOD_NOREPEAT, vk))
        {
            Unregister();
            _hotkeyId = newId;
            _current = (modifiers, vk);
            _registered = true;
            _log.Information("Hotkey registered: modifiers=0x{Modifiers:X}, vk=0x{Vk:X}", modifiers, vk);
            return true;
        }

        _log.Warning("Failed to register hotkey (may be occupied by another application)");
        return false;
    }

    public void Unregister()
    {
        if (_registered && _hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, _hotkeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == _hotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _hwndSource?.RemoveHook(WndProc);
    }
}
