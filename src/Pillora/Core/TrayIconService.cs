using System.Runtime.InteropServices;

namespace Pillora.Core;

public sealed class TrayIconService : IDisposable
{
    public const uint CallbackMessage = NativeMethods.WM_APP + 42;
    private const uint TrayIconId = 1001;

    private const uint CmdTogglePill = 1;
    private const uint CmdFocus25 = 2;
    private const uint CmdPrivacy = 3;
    private const uint CmdLivingLight = 4;
    private const uint CmdSoundSync = 11;
    private const uint CmdClipboard = 5;
    private const uint CmdNote = 6;
    private const uint CmdUndo = 7;
    private const uint CmdTour = 8;
    private const uint CmdPreferences = 9;
    private const uint CmdQuit = 10;

    private readonly IntPtr _hwnd;
    private IntPtr _hIcon;
    private bool _added;

    public event Action? TogglePillRequested;
    public event Action? ToggleFocusRequested;
    public event Action? TogglePrivacyRequested;
    public event Action? TriggerLivingLightRequested;
    public event Action? ToggleSoundSyncRequested;
    public event Action? OpenClipboardRequested;
    public event Action? OpenNoteRequested;
    public event Action? OpenUndoRequested;
    public event Action? OpenTourRequested;
    public event Action? OpenPreferencesRequested;
    public event Action? QuitRequested;

    public bool IsPrivacyActive { get; set; }
    public bool IsFocusRunning { get; set; }
    public bool IsSoundSyncActive { get; set; }

    public TrayIconService(IntPtr hwnd)
    {
        _hwnd = hwnd;
        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(icoPath))
        {
            _hIcon = NativeMethods.LoadImageW(IntPtr.Zero, icoPath, NativeMethods.IMAGE_ICON, 32, 32, NativeMethods.LR_LOADFROMFILE);
        }

        var data = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TrayIconId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = CallbackMessage,
            hIcon = _hIcon,
            szTip = "PILLORA — Everything, one little pill."
        };
        _added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data);
    }

    public void HandleTrayMessage(IntPtr lParam)
    {
        uint msg = (uint)(lParam.ToInt64() & 0xFFFF);
        if (msg == NativeMethods.WM_LBUTTONUP) TogglePillRequested?.Invoke();
        else if (msg == NativeMethods.WM_RBUTTONUP || msg == NativeMethods.WM_CONTEXTMENU) ShowContextMenu();
    }

    private void ShowContextMenu()
    {
        var menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdTogglePill, "Show / Expand Pill  (Ctrl+Alt+Space)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdClipboard, "Clipboard History  (Ctrl+Alt+V)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdNote, "Floating Note  (Ctrl+Alt+N)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdUndo, "Undo & Recents  (Ctrl+Alt+Z)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING | (IsFocusRunning ? NativeMethods.MF_CHECKED : 0), CmdFocus25, IsFocusRunning ? "Pause Focus Timer  (Ctrl+Alt+F)" : "Start 25m Focus  (Ctrl+Alt+F)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING | (IsPrivacyActive ? NativeMethods.MF_CHECKED : 0), CmdPrivacy, "Privacy Shield  (Ctrl+Alt+P)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdLivingLight, "Flash Living Light");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING | (IsSoundSyncActive ? NativeMethods.MF_CHECKED : 0), CmdSoundSync, "Sound-Sync Edge Lighting");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdTour, "Welcome Tour");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdPreferences, "Preferences...  (Ctrl+Alt+,)");
            NativeMethods.AppendMenuW(menu, NativeMethods.MF_STRING, CmdQuit, "Quit PILLORA");

            NativeMethods.GetCursorPos(out var pt);
            NativeMethods.SetForegroundWindow(_hwnd);
            uint cmd = NativeMethods.TrackPopupMenu(
                menu,
                NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_NONOTIFY,
                pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);

            switch (cmd)
            {
                case CmdTogglePill: TogglePillRequested?.Invoke(); break;
                case CmdClipboard: OpenClipboardRequested?.Invoke(); break;
                case CmdNote: OpenNoteRequested?.Invoke(); break;
                case CmdUndo: OpenUndoRequested?.Invoke(); break;
                case CmdFocus25: ToggleFocusRequested?.Invoke(); break;
                case CmdPrivacy: TogglePrivacyRequested?.Invoke(); break;
                case CmdLivingLight: TriggerLivingLightRequested?.Invoke(); break;
                case CmdSoundSync: ToggleSoundSyncRequested?.Invoke(); break;
                case CmdTour: OpenTourRequested?.Invoke(); break;
                case CmdPreferences: OpenPreferencesRequested?.Invoke(); break;
                case CmdQuit: QuitRequested?.Invoke(); break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = new NativeMethods.NOTIFYICONDATA
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = TrayIconId
            };
            NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
            _added = false;
        }
        if (_hIcon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }
}
