using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Pillora.Core;
using Windows.UI;

namespace Pillora.Services;

/// <summary>
/// Real-time stereo Sound-Sync Edge Lighting!
/// Reads CoreAudio IAudioMeterInformation L/R peaks (zero mic permissions, zero loopback capture)
/// and drives two slim click-through layered edge strips on the Left &amp; Right monitor bezels
/// (22x lighter than redrawing a full-screen 1440p bitmap). Completely destroys HWNDs when off.
/// </summary>
public sealed class SoundSyncLightService : IDisposable
{
    private const string WindowClassName = "PilloraSoundSyncStripClass";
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
    private readonly AudioService _audio;
    private readonly Func<Color> _accentProvider;
    private readonly DispatcherQueueTimer _tickTimer;

    private IntPtr _leftHwnd, _rightHwnd;
    private IntPtr _screenDc, _leftDc, _rightDc;
    private IntPtr _leftDib, _rightDib, _leftOld, _rightOld;
    private IntPtr _leftBits, _rightBits;
    private int _stripW, _stripH;
    private NativeMethods.RECT _monRect;
    private SoundSyncColorMode _renderedColorMode;
    private Color _renderedAccent;
    private SoundSyncThickness _renderedThickness;
    private int _renderedMonitorIndex = -1;

    private double _envL, _envR;
    private bool _visibleStrips;
    private int _silentFrames;
    private bool _disposed;

    public float CurrentLeftLevel => (float)_envL;
    public float CurrentRightLevel => (float)_envR;

    public SoundSyncLightService(
        DispatcherQueue dispatcher,
        SettingsService settings,
        AudioService audio,
        Func<Color> accentProvider)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _audio = audio;
        _accentProvider = accentProvider;

        _tickTimer = dispatcher.CreateTimer();
        _tickTimer.Interval = TimeSpan.FromMilliseconds(28); // ~35 FPS butter
        _tickTimer.Tick += OnTick;
    }

    public void SyncState()
    {
        var s = _settings.Current;
        bool active = s.SoundSyncLightEnabled && !s.ReduceMotion && !_disposed;
        if (!active)
        {
            _tickTimer.Stop();
            DestroyStrips();
            _envL = _envR = 0;
            return;
        }

        EnsureStrips();
        if (!_tickTimer.IsRunning) _tickTimer.Start();
    }

    private void OnTick(DispatcherQueueTimer sender, object args)
    {
        if (_disposed || !_settings.Current.SoundSyncLightEnabled || _settings.Current.ReduceMotion)
        {
            SyncState();
            return;
        }

        var s = _settings.Current;
        EnsureStrips();
        if (_leftHwnd == IntPtr.Zero || _rightHwnd == IntPtr.Zero) return;

        // Re-tint gradient strips only when accent color changes noticeably
        var accent = _accentProvider();
        if (s.SoundSyncColor != _renderedColorMode || ColorDist(accent, _renderedAccent) > 18)
        {
            PaintStripBitmaps(accent, s.SoundSyncColor);
            _renderedColorMode = s.SoundSyncColor;
            _renderedAccent = accent;
        }

        _audio.TryGetStereoPeaks(out float rawL, out float rawR);

        // Apply user sensitivity & gentle noise gate
        double sens = s.SoundSyncSensitivity;
        double targetL = rawL < 0.012f ? 0.0 : Math.Min(1.0, Math.Pow(rawL * sens, 0.78));
        double targetR = rawR < 0.012f ? 0.0 : Math.Min(1.0, Math.Pow(rawR * sens, 0.78));

        // Fast punchy attack, silky organic decay
        _envL = targetL > _envL ? _envL + (targetL - _envL) * 0.52 : _envL * 0.80;
        _envR = targetR > _envR ? _envR + (targetR - _envR) * 0.52 : _envR * 0.80;

        bool isQuiet = _envL < 0.01 && _envR < 0.01;
        if (isQuiet)
        {
            _silentFrames++;
            if (_silentFrames > 14)
            {
                if (_visibleStrips)
                {
                    NativeMethods.ShowWindow(_leftHwnd, 0);
                    NativeMethods.ShowWindow(_rightHwnd, 0);
                    _visibleStrips = false;
                }
                // Drop to idle low-rate check (~8 Hz) when nothing is playing!
                _tickTimer.Interval = TimeSpan.FromMilliseconds(120);
                return;
            }
        }
        else
        {
            _silentFrames = 0;
            _tickTimer.Interval = TimeSpan.FromMilliseconds(28);
            if (!_visibleStrips)
            {
                NativeMethods.ShowWindow(_leftHwnd, 4 /*SW_SHOWNOACTIVATE*/);
                NativeMethods.ShowWindow(_rightHwnd, 4 /*SW_SHOWNOACTIVATE*/);
                _visibleStrips = true;
            }
        }

        byte alphaL = (byte)Math.Clamp(_envL * s.SoundSyncIntensity * 235.0, 0, 245);
        byte alphaR = (byte)Math.Clamp(_envR * s.SoundSyncIntensity * 235.0, 0, 245);

        PushLayered(_leftHwnd, _leftDc, _monRect.Left, _monRect.Top, alphaL);
        PushLayered(_rightHwnd, _rightDc, _monRect.Right - _stripW, _monRect.Top, alphaR);
    }

    private void PushLayered(IntPtr hwnd, IntPtr memDc, int x, int y, byte alpha)
    {
        var dst = new NativeMethods.POINT { X = x, Y = y };
        var sz = new NativeMethods.SIZE { cx = _stripW, cy = _stripH };
        var src = new NativeMethods.POINT { X = 0, Y = 0 };
        var blend = new NativeMethods.BLENDFUNCTION
        {
            BlendOp = AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = alpha,
            AlphaFormat = AC_SRC_ALPHA
        };
        NativeMethods.UpdateLayeredWindow(hwnd, _screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, ULW_ALPHA);
    }

    private void EnsureStrips()
    {
        var s = _settings.Current;
        if (_leftHwnd != IntPtr.Zero &&
            _renderedMonitorIndex == s.MonitorIndex &&
            _renderedThickness == s.SoundSyncThickness)
        {
            return;
        }

        DestroyStrips();
        EnsureClass();

        _monRect = GetTargetMonitorRect(s.MonitorIndex);
        _stripH = Math.Max(100, _monRect.Bottom - _monRect.Top);
        _stripW = s.SoundSyncThickness switch
        {
            SoundSyncThickness.Slim => 34,
            SoundSyncThickness.Bold => 88,
            _ => 58
        };

        _renderedMonitorIndex = s.MonitorIndex;
        _renderedThickness = s.SoundSyncThickness;

        uint ex = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        var hInst = NativeMethods.GetModuleHandleW(null);
        _leftHwnd = NativeMethods.CreateWindowExW(ex, WindowClassName, "PilloraSyncL", WS_POPUP,
            _monRect.Left, _monRect.Top, _stripW, _stripH, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
        _rightHwnd = NativeMethods.CreateWindowExW(ex, WindowClassName, "PilloraSyncR", WS_POPUP,
            _monRect.Right - _stripW, _monRect.Top, _stripW, _stripH, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

        _screenDc = NativeMethods.GetDC(IntPtr.Zero);
        (_leftDc, _leftDib, _leftOld, _leftBits) = CreateStripSurface(_screenDc, _stripW, _stripH);
        (_rightDc, _rightDib, _rightOld, _rightBits) = CreateStripSurface(_screenDc, _stripW, _stripH);

        _renderedAccent = _accentProvider();
        _renderedColorMode = s.SoundSyncColor;
        PaintStripBitmaps(_renderedAccent, _renderedColorMode);
        _visibleStrips = false;
    }

    private void PaintStripBitmaps(Color albumAccent, SoundSyncColorMode mode)
    {
        var (c1, c2) = mode switch
        {
            SoundSyncColorMode.Aurora => (Color.FromArgb(255, 52, 211, 153), Color.FromArgb(255, 56, 189, 248)),
            SoundSyncColorMode.Sunset => (Color.FromArgb(255, 255, 107, 87), Color.FromArgb(255, 251, 191, 36)),
            SoundSyncColorMode.Neon => (Color.FromArgb(255, 167, 139, 250), Color.FromArgb(255, 251, 113, 133)),
            _ => (albumAccent, Color.FromArgb(255,
                (byte)Math.Clamp(albumAccent.R * 0.55 + 56 * 0.45, 0, 255),
                (byte)Math.Clamp(albumAccent.G * 0.55 + 189 * 0.45, 0, 255),
                (byte)Math.Clamp(albumAccent.B * 0.55 + 248 * 0.45, 0, 255)))
        };

        FillEdgeStrip(_leftBits, _stripW, _stripH, isLeft: true, c1, c2);
        FillEdgeStrip(_rightBits, _stripW, _stripH, isLeft: false, c2, c1);
    }

    private static unsafe void FillEdgeStrip(IntPtr bits, int w, int h, bool isLeft, Color topCol, Color botCol)
    {
        if (bits == IntPtr.Zero) return;
        byte* ptr = (byte*)bits.ToPointer();

        for (int y = 0; y < h; y++)
        {
            double ty = y / (double)Math.Max(1, h - 1);
            // Soft taper near extreme top/bottom corners for refined monitor framing
            double cornerFade = Math.Sin(Math.Clamp(ty, 0.0, 1.0) * Math.PI);
            double vMask = 0.28 + 0.72 * Math.Pow(cornerFade, 0.45);

            double rr = topCol.R * (1 - ty) + botCol.R * ty;
            double gg = topCol.G * (1 - ty) + botCol.G * ty;
            double bb = topCol.B * (1 - ty) + botCol.B * ty;

            for (int x = 0; x < w; x++)
            {
                double distNorm = isLeft ? x / (double)Math.Max(1, w - 1) : (w - 1 - x) / (double)Math.Max(1, w - 1);
                double falloff = Math.Pow(1.0 - distNorm, 2.8);
                byte alpha = (byte)Math.Clamp(falloff * vMask * 235.0, 0, 255);

                int idx = (y * w + x) * 4;
                ptr[idx + 0] = (byte)(bb * alpha / 255.0);
                ptr[idx + 1] = (byte)(gg * alpha / 255.0);
                ptr[idx + 2] = (byte)(rr * alpha / 255.0);
                ptr[idx + 3] = alpha;
            }
        }
    }

    private static (IntPtr Dc, IntPtr Dib, IntPtr Old, IntPtr Bits) CreateStripSurface(IntPtr screenDc, int w, int h)
    {
        IntPtr dc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new NativeMethods.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0
        };
        IntPtr dib = NativeMethods.CreateDIBSection(dc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
        IntPtr old = NativeMethods.SelectObject(dc, dib);
        return (dc, dib, old, bits);
    }

    private void DestroyStrips()
    {
        void FreeStrip(ref IntPtr hwnd, ref IntPtr dc, ref IntPtr dib, ref IntPtr old)
        {
            if (dc != IntPtr.Zero)
            {
                if (old != IntPtr.Zero) NativeMethods.SelectObject(dc, old);
                if (dib != IntPtr.Zero) NativeMethods.DeleteObject(dib);
                NativeMethods.DeleteDC(dc);
                dc = dib = old = IntPtr.Zero;
            }
            if (hwnd != IntPtr.Zero) { NativeMethods.DestroyWindow(hwnd); hwnd = IntPtr.Zero; }
        }
        FreeStrip(ref _leftHwnd, ref _leftDc, ref _leftDib, ref _leftOld);
        FreeStrip(ref _rightHwnd, ref _rightDc, ref _rightDib, ref _rightOld);
        if (_screenDc != IntPtr.Zero) { NativeMethods.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
        _leftBits = _rightBits = IntPtr.Zero;
        _visibleStrips = false;
    }

    private static int ColorDist(Color a, Color b)
        => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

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

    public void Dispose()
    {
        _disposed = true;
        _tickTimer.Stop();
        DestroyStrips();
    }
}
