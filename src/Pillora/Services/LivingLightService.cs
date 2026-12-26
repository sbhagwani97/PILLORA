using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Pillora.Core;

namespace Pillora.Services;

/// <summary>
/// On-demand Living Light edge glow overlay.
/// Creates a click-through transparent layered window ONLY while pulsing (~1.3s), then immediately destroys it (0% idle).
/// </summary>
public sealed class LivingLightService
{
    private const string WindowClassName = "PilloraLivingLightClass";
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint WS_EX_TRANSPARENT = 0x00000020;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const uint ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0;
    private const byte AC_SRC_ALPHA = 1;

    private static bool _classRegistered;
    private static readonly NativeMethods.WndProcDelegate StaticWndProc = WndProc;

    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private bool _isPlaying;

    public LivingLightService(DispatcherQueue dispatcher, SettingsService settings, SoundService sound)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _sound = sound;
    }

    public void Pulse(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2, bool playSound = true)
    {
        var s = _settings.Current;
        if (!s.LivingLightEnabled || s.ReduceMotion || _isPlaying) return;

        EnsureClass();
        _isPlaying = true;
        if (playSound) _sound.Play(PilloraSound.LivingLight);

        var edge = s.LivingLightEdge;
        var rect = GetTargetMonitorRect(s.MonitorIndex);
        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;

        int fullW = Math.Min(width, 2560);
        int fullH = Math.Min(height, 1440);

        IntPtr hwnd = NativeMethods.CreateWindowExW(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            WindowClassName,
            "PilloraLivingLight",
            WS_POPUP,
            rect.Left, rect.Top, fullW, fullH,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
        {
            _isPlaying = false;
            return;
        }

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = fullW,
            biHeight = -fullH, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };

        IntPtr dib = NativeMethods.CreateDIBSection(memDc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr oldBmp = NativeMethods.SelectObject(memDc, dib);
        FillGlowBitmap(bits, fullW, fullH, r1, g1, b1, r2, g2, b2, edge);

        NativeMethods.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/);

        var startTick = Environment.TickCount64;
        const double durationMs = 1280.0;
        var timer = _dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) =>
        {
            double t = (Environment.TickCount64 - startTick) / durationMs;
            if (t >= 1.0)
            {
                timer.Stop();
                NativeMethods.SelectObject(memDc, oldBmp);
                NativeMethods.DeleteObject(dib);
                NativeMethods.DeleteDC(memDc);
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                NativeMethods.DestroyWindow(hwnd);
                _isPlaying = false;
                return;
            }

            // Smooth bell envelope: fast bright rise (0..0.22), soft luminous decay (0.22..1.0)
            double intensity = t < 0.22
                ? Math.Sin((t / 0.22) * Math.PI * 0.5)
                : Math.Pow(1.0 - (t - 0.22) / 0.78, 1.8);

            var ptDst = new NativeMethods.POINT { X = rect.Left, Y = rect.Top };
            var size = new NativeMethods.SIZE { cx = fullW, cy = fullH };
            var ptSrc = new NativeMethods.POINT { X = 0, Y = 0 };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = (byte)Math.Clamp(intensity * 235.0, 0, 255),
                AlphaFormat = AC_SRC_ALPHA
            };
            NativeMethods.UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
        };
        timer.Start();
    }

    private static unsafe void FillGlowBitmap(
        IntPtr bits, int w, int h,
        byte r1, byte g1, byte b1,
        byte r2, byte g2, byte b2,
        LivingLightEdge edge)
    {
        if (bits == IntPtr.Zero) return;
        byte* ptr = (byte*)bits.ToPointer();
        int band = Math.Clamp(Math.Min(w, h) / 14, 34, 96);
        int topBottomBand = Math.Max(22, band / 2);

        for (int y = 0; y < h; y++)
        {
            double ty = y / (double)Math.Max(1, h - 1);
            double dyTop = y < topBottomBand ? 1.0 - (y / (double)topBottomBand) : 0.0;
            double dyBot = (h - 1 - y) < topBottomBand ? 1.0 - ((h - 1 - y) / (double)topBottomBand) : 0.0;
            double vAlpha = Math.Max(dyTop * dyTop, dyBot * dyBot) * 0.72;

            for (int x = 0; x < w; x++)
            {
                double dxLeft = (edge is LivingLightEdge.Both or LivingLightEdge.Left) && x < band
                    ? 1.0 - (x / (double)band)
                    : 0.0;
                double dxRight = (edge is LivingLightEdge.Both or LivingLightEdge.Right) && (w - 1 - x) < band
                    ? 1.0 - ((w - 1 - x) / (double)band)
                    : 0.0;

                double a = Math.Max(Math.Max(dxLeft * dxLeft * dxLeft, dxRight * dxRight * dxRight), vAlpha);
                int idx = (y * w + x) * 4;
                if (a <= 0.004)
                {
                    ptr[idx] = ptr[idx + 1] = ptr[idx + 2] = ptr[idx + 3] = 0;
                    continue;
                }

                // Gradient mix across diagonal
                double tx = x / (double)Math.Max(1, w - 1);
                double mix = Math.Clamp(0.55 * ty + 0.45 * tx, 0.0, 1.0);
                double rr = r1 * (1 - mix) + r2 * mix;
                double gg = g1 * (1 - mix) + g2 * mix;
                double bb = b1 * (1 - mix) + b2 * mix;

                byte alpha = (byte)Math.Clamp(a * 220.0, 0, 255);
                // Premultiplied BGRA
                ptr[idx + 0] = (byte)(bb * alpha / 255.0);
                ptr[idx + 1] = (byte)(gg * alpha / 255.0);
                ptr[idx + 2] = (byte)(rr * alpha / 255.0);
                ptr[idx + 3] = alpha;
            }
        }
    }

    private static NativeMethods.RECT GetTargetMonitorRect(int monitorIndex)
    {
        var rects = new List<NativeMethods.RECT>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfoW(hMon, ref info)) rects.Add(info.rcMonitor);
            return true;
        }, IntPtr.Zero);

        if (rects.Count == 0) return new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        return rects[Math.Clamp(monitorIndex, 0, rects.Count - 1)];
    }

    private static void EnsureClass()
    {
        if (_classRegistered) return;
        var wc = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
            hInstance = NativeMethods.GetModuleHandleW(null),
            lpszClassName = WindowClassName
        };
        NativeMethods.RegisterClassExW(ref wc);
        _classRegistered = true;
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
}
