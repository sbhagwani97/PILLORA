using Pillora.Core;

namespace Pillora.Services;

public sealed class HotkeyService : IDisposable
{
    public const int IdTogglePill = 9001;
    public const int IdTogglePrivacy = 9002;
    public const int IdToggleFocus = 9003;
    public const int IdOpenPrefs = 9004;

    private readonly IntPtr _hwnd;
    private bool _registered;

    public event Action? TogglePillPressed;
    public event Action? TogglePrivacyPressed;
    public event Action? ToggleFocusPressed;
    public event Action? OpenPrefsPressed;

    public HotkeyService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
        NativeMethods.RegisterHotKey(_hwnd, IdTogglePill, mods, NativeMethods.VK_SPACE);
        NativeMethods.RegisterHotKey(_hwnd, IdTogglePrivacy, mods, NativeMethods.VK_P);
        NativeMethods.RegisterHotKey(_hwnd, IdToggleFocus, mods, NativeMethods.VK_F);
        NativeMethods.RegisterHotKey(_hwnd, IdOpenPrefs, mods, NativeMethods.VK_OEM_COMMA);
        _registered = true;
    }

    public void HandleHotkey(IntPtr wParam)
    {
        switch (wParam.ToInt32())
        {
            case IdTogglePill: TogglePillPressed?.Invoke(); break;
            case IdTogglePrivacy: TogglePrivacyPressed?.Invoke(); break;
            case IdToggleFocus: ToggleFocusPressed?.Invoke(); break;
            case IdOpenPrefs: OpenPrefsPressed?.Invoke(); break;
        }
    }

    public void Dispose()
    {
        if (!_registered) return;
        NativeMethods.UnregisterHotKey(_hwnd, IdTogglePill);
        NativeMethods.UnregisterHotKey(_hwnd, IdTogglePrivacy);
        NativeMethods.UnregisterHotKey(_hwnd, IdToggleFocus);
        NativeMethods.UnregisterHotKey(_hwnd, IdOpenPrefs);
        _registered = false;
    }
}
