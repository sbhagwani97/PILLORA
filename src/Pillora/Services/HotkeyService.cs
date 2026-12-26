using Pillora.Core;

namespace Pillora.Services;

public sealed class HotkeyService : IDisposable
{
    public const int IdTogglePill = 9001;
    public const int IdTogglePrivacy = 9002;
    public const int IdToggleFocus = 9003;
    public const int IdOpenPrefs = 9004;
    public const int IdOpenClipboard = 9005;
    public const int IdOpenNote = 9006;
    public const int IdOpenUndo = 9007;

    private readonly IntPtr _hwnd;
    private bool _registered;

    public event Action? TogglePillPressed;
    public event Action? TogglePrivacyPressed;
    public event Action? ToggleFocusPressed;
    public event Action? OpenPrefsPressed;
    public event Action? OpenClipboardPressed;
    public event Action? OpenNotePressed;
    public event Action? OpenUndoPressed;

    public HotkeyService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
        NativeMethods.RegisterHotKey(_hwnd, IdTogglePill, mods, NativeMethods.VK_SPACE);
        NativeMethods.RegisterHotKey(_hwnd, IdTogglePrivacy, mods, NativeMethods.VK_P);
        NativeMethods.RegisterHotKey(_hwnd, IdToggleFocus, mods, NativeMethods.VK_F);
        NativeMethods.RegisterHotKey(_hwnd, IdOpenPrefs, mods, NativeMethods.VK_OEM_COMMA);
        NativeMethods.RegisterHotKey(_hwnd, IdOpenClipboard, mods, 0x56 /* VK_V */);
        NativeMethods.RegisterHotKey(_hwnd, IdOpenNote, mods, 0x4E /* VK_N */);
        NativeMethods.RegisterHotKey(_hwnd, IdOpenUndo, mods, 0x5A /* VK_Z */);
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
            case IdOpenClipboard: OpenClipboardPressed?.Invoke(); break;
            case IdOpenNote: OpenNotePressed?.Invoke(); break;
            case IdOpenUndo: OpenUndoPressed?.Invoke(); break;
        }
    }

    public void Dispose()
    {
        if (!_registered) return;
        NativeMethods.UnregisterHotKey(_hwnd, IdTogglePill);
        NativeMethods.UnregisterHotKey(_hwnd, IdTogglePrivacy);
        NativeMethods.UnregisterHotKey(_hwnd, IdToggleFocus);
        NativeMethods.UnregisterHotKey(_hwnd, IdOpenPrefs);
        NativeMethods.UnregisterHotKey(_hwnd, IdOpenClipboard);
        NativeMethods.UnregisterHotKey(_hwnd, IdOpenNote);
        NativeMethods.UnregisterHotKey(_hwnd, IdOpenUndo);
        _registered = false;
    }
}
