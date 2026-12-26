using System.Runtime.InteropServices;
using System.Text;

namespace Pillora.Services;

public sealed class OpenAppWindow
{
    public IntPtr Hwnd { get; init; }
    public string Title { get; init; } = "";
    public bool OnCurrentDesktop { get; init; }
}

/// <summary>
/// Opt-in Windows Virtual Desktops helper using the official public IVirtualDesktopManager COM interface
/// plus reliable SendInput(Win+Ctrl+Left/Right) switching compatible with every Windows 10/11 build.
/// </summary>
public static class DesktopsService
{
    [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
    private class VirtualDesktopManagerCoClass { }

    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);
        int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
        int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    public static List<OpenAppWindow> GetOpenWindows(IntPtr ignoreHwnd)
    {
        var list = new List<OpenAppWindow>();
        IVirtualDesktopManager? vdm = null;
        try { vdm = (IVirtualDesktopManager)new VirtualDesktopManagerCoClass(); } catch { }

        EnumWindows((hwnd, _) =>
        {
            if (hwnd == ignoreHwnd || !IsWindowVisible(hwnd)) return true;
            int len = GetWindowTextLengthW(hwnd);
            if (len <= 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowTextW(hwnd, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title) || title == "Program Manager" || title == "PILLORA") return true;

            bool onCurrent = true;
            try { vdm?.IsWindowOnCurrentVirtualDesktop(hwnd, out onCurrent); } catch { }
            list.Add(new OpenAppWindow { Hwnd = hwnd, Title = title, OnCurrentDesktop = onCurrent });
            return list.Count < 16;
        }, IntPtr.Zero);

        if (vdm is not null) { try { Marshal.ReleaseComObject(vdm); } catch { } }
        return list;
    }

    public static void FocusWindow(IntPtr hwnd)
    {
        try
        {
            ShowWindow(hwnd, 9 /*SW_RESTORE*/);
            SetForegroundWindow(hwnd);
        }
        catch { }
    }

    public static void SwitchDesktop(bool right)
    {
        const uint INPUT_KEYBOARD = 1;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const ushort VK_LWIN = 0x5B;
        const ushort VK_CONTROL = 0x11;
        ushort arrow = right ? (ushort)0x27 /*VK_RIGHT*/ : (ushort)0x25 /*VK_LEFT*/;

        INPUT[] seq =
        [
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_LWIN } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_CONTROL } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = arrow } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = arrow, dwFlags = KEYEVENTF_KEYUP } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_CONTROL, dwFlags = KEYEVENTF_KEYUP } },
            new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = VK_LWIN, dwFlags = KEYEVENTF_KEYUP } }
        ];
        SendInput((uint)seq.Length, seq, Marshal.SizeOf<INPUT>());
    }
}
