using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pillora.Core;
using Pillora.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class PillWindow : Window
{
    private const int HostWidthDip = 780;
    private const int HostHeightDip = 400;

    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly FocusService _focus;
    private readonly PrivacyService _privacy;
    private readonly LivingLightService _livingLight;
    private readonly SoundSyncLightService _soundSyncLight;
    private readonly ShelfService _shelf;
    private readonly ClipboardService _clipboard;
    private readonly NotesService _notes;
    private readonly DevicesService _devices;
    private readonly TodayService _today;
    private readonly DropService _drop;
    private readonly UndoService _undo;

    public ClipboardService Clipboard => _clipboard;
    public NotesService Notes => _notes;
    public TodayService Today => _today;

    private IntPtr _hwnd;
    private AppWindow? _appWindow;
    private HotkeyService? _hotkeys;
    private TrayIconService? _tray;
    private NativeMethods.SubclassProc? _subclassDelegate;

    private DispatcherQueueTimer _hitTestTimer;
    private DispatcherQueueTimer _waveTimer;
    private DispatcherQueueTimer _hudHideTimer;
    private DispatcherQueueTimer _fullscreenTimer;
    private DispatcherQueueTimer _capsPollTimer;
    private DispatcherQueueTimer _hoverExpandTimer;
    private DispatcherQueueTimer _hoverCollapseTimer;

    private Compositor? _compositor;
    private Visual? _pillVisual;

    private bool _isExpanded;
    private bool _isHudVisible;
    private bool _isDragSplit;
    private bool _isClickThrough = true;
    private bool _isHiddenForFullscreen;
    private bool _lastCapsState;
    private bool _lastAcOnline;
    private bool _suppressVolumeEvent = true;
    private bool _suppressBrightnessEvent = true;
    private string _activeTab = "media";
    private string? _secondarySessionId;
    private bool _isDraggingScrubber;
    private double _wavePhase;
    private IntPtr _currentMonitor;
    private bool _isShuttingDown;

    public event Action? OpenPreferencesRequested;
    public event Action? OpenClipboardRequested;
    public event Action? OpenNoteRequested;
    public event Action? OpenTourRequested;
    public event Action? QuitRequested;

    public PillWindow(SettingsService settings, SoundService sound)
    {
        InitializeComponent();

        _settings = settings;
        _sound = sound;
        _media = new MediaService(DispatcherQueue);
        _audio = new AudioService();
        _focus = new FocusService(DispatcherQueue, _settings, _sound);
        _privacy = new PrivacyService(DispatcherQueue, _settings, _sound);
        _livingLight = new LivingLightService(DispatcherQueue, _settings, _sound);
        _soundSyncLight = new SoundSyncLightService(DispatcherQueue, _settings, _audio, ResolveAccentColor);
        _shelf = new ShelfService();
        _clipboard = new ClipboardService(DispatcherQueue, _settings, _privacy);
        _notes = new NotesService(_settings);
        _devices = new DevicesService(DispatcherQueue, _settings);
        _today = new TodayService(DispatcherQueue, _settings);
        _drop = new DropService();
        _undo = new UndoService(DispatcherQueue, _settings, _privacy);

        _lastCapsState = (NativeMethods.GetKeyState((int)NativeMethods.VK_CAPITAL) & 1) != 0;
        if (NativeMethods.GetSystemPowerStatus(out var pwr)) _lastAcOnline = pwr.ACLineStatus == 1;

        ConfigureNativeWindow();
        WireServices();

        _hitTestTimer = DispatcherQueue.CreateTimer();
        _hitTestTimer.Interval = TimeSpan.FromMilliseconds(90);
        _hitTestTimer.Tick += HitTestTimer_Tick;
        _hitTestTimer.Start();

        _waveTimer = DispatcherQueue.CreateTimer();
        _waveTimer.Interval = TimeSpan.FromMilliseconds(75);
        _waveTimer.Tick += WaveTimer_Tick;

        _hudHideTimer = DispatcherQueue.CreateTimer();
        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(1900);
        _hudHideTimer.IsRepeating = false;
        _hudHideTimer.Tick += (_, _) => HideHud();

        _fullscreenTimer = DispatcherQueue.CreateTimer();
        _fullscreenTimer.Interval = TimeSpan.FromSeconds(2);
        _fullscreenTimer.Tick += (_, _) => CheckFullscreenAutoHide();
        _fullscreenTimer.Start();

        _capsPollTimer = DispatcherQueue.CreateTimer();
        _capsPollTimer.Interval = TimeSpan.FromMilliseconds(250);
        _capsPollTimer.Tick += (_, _) => CheckCapsLockToggle();
        _capsPollTimer.Start();

        _hoverExpandTimer = DispatcherQueue.CreateTimer();
        _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(140);
        _hoverExpandTimer.IsRepeating = false;
        _hoverExpandTimer.Tick += (_, _) =>
        {
            if (!_isExpanded && !_isDragSplit && _settings.Current.HoverToExpand && IsCursorInsidePill(8))
            {
                Expand();
            }
        };

        _hoverCollapseTimer = DispatcherQueue.CreateTimer();
        _hoverCollapseTimer.Interval = TimeSpan.FromMilliseconds(280);
        _hoverCollapseTimer.IsRepeating = false;
        _hoverCollapseTimer.Tick += (_, _) =>
        {
            if (_isExpanded && !_isDraggingScrubber && !IsCursorInsidePill(16))
            {
                Collapse();
            }
        };

        ApplyThemeAndLayout();
        UpdateCompactView();
        _suppressVolumeEvent = false;
        _suppressBrightnessEvent = false;
        MediaScrubber.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = true), true);
        QuickVolumeSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = true), true);
        QuickVolumeSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = false), true);
        BrightnessSlider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = true), true);
        BrightnessSlider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = false), true);

        _ = _media.InitializeAsync();
        _devices.Start();
        _undo.Start();
        _ = _today.RefreshAllAsync();
        _soundSyncLight.SyncState();
    }

    private void ConfigureNativeWindow()
    {
        _hwnd = WindowNative.GetWindowHandle(this);
        _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_hwnd));

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        _appWindow.IsShownInSwitchers = false;

        // Pure borderless popup window: strip caption/thickframe/sysmenu so zero hidden top frame remains!
        long style = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE).ToInt64();
        style &= ~(0x00C00000L /*WS_CAPTION*/ | 0x00040000L /*WS_THICKFRAME*/ | 0x00080000L /*WS_SYSMENU*/ | 0x00020000L /*WS_MINIMIZEBOX*/ | 0x00010000L /*WS_MAXIMIZEBOX*/);
        style |= unchecked((long)(uint)NativeMethods.WS_POPUP) | NativeMethods.WS_VISIBLE;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE, new IntPtr(style));

        // Remove DWM border, rounded frame & drop shadow so only our sculpted notch shows
        var margins = new NativeMethods.MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        NativeMethods.DwmExtendFrameIntoClientArea(_hwnd, ref margins);
        uint noRound = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(uint));
        uint noColor = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noColor, sizeof(uint));

        long ex = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));

        _subclassDelegate = WindowSubclassProc;
        NativeMethods.SetWindowSubclass(_hwnd, _subclassDelegate, 1, 0);

        _hotkeys = new HotkeyService(_hwnd);
        _hotkeys.TogglePillPressed += ToggleExpanded;
        _hotkeys.TogglePrivacyPressed += TogglePrivacy;
        _hotkeys.ToggleFocusPressed += () => _focus.ToggleStartPause();
        _hotkeys.OpenPrefsPressed += () => OpenPreferencesRequested?.Invoke();
        _hotkeys.OpenClipboardPressed += () => OpenClipboardRequested?.Invoke();
        _hotkeys.OpenNotePressed += () => OpenNoteRequested?.Invoke();
        _hotkeys.OpenUndoPressed += () => OpenTab("undo");

        _tray = new TrayIconService(_hwnd);
        _tray.TogglePillRequested += ToggleExpanded;
        _tray.ToggleFocusRequested += () => _focus.ToggleStartPause();
        _tray.TogglePrivacyRequested += TogglePrivacy;
        _tray.TriggerLivingLightRequested += FlashLivingLight;
        _tray.ToggleSoundSyncRequested += ToggleSoundSyncLight;
        _tray.OpenClipboardRequested += () => OpenClipboardRequested?.Invoke();
        _tray.OpenNoteRequested += () => OpenNoteRequested?.Invoke();
        _tray.OpenUndoRequested += () => OpenTab("undo");
        _tray.OpenTourRequested += () => OpenTourRequested?.Invoke();
        _tray.OpenPreferencesRequested += () => OpenPreferencesRequested?.Invoke();
        _tray.QuitRequested += () => QuitRequested?.Invoke();

        _clipboard.Attach(_hwnd);
        _privacy.RegisterWindow(_hwnd);

        _pillVisual = ElementCompositionPreview.GetElementVisual(PillContainer);
        _compositor = _pillVisual.Compositor;

        bool firstActivated = true;
        Activated += (_, _) =>
        {
            if (!firstActivated) return;
            firstActivated = false;
            ReapplyFramelessStyle();
            AnchorToMonitor();
        };

        AnchorToMonitor();
    }

    private void ReapplyFramelessStyle()
    {
        long style = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE).ToInt64();
        style &= ~(0x00C00000L | 0x00040000L | 0x00080000L | 0x00020000L | 0x00010000L);
        style |= unchecked((long)(uint)NativeMethods.WS_POPUP) | NativeMethods.WS_VISIBLE;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE, new IntPtr(style));
    }

    private IntPtr WindowSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData)
    {
        // Eliminate every pixel of non-client top/side frame so XAML (0,0) == screen (x, 0)!
        if (uMsg == NativeMethods.WM_NCCALCSIZE && wParam != IntPtr.Zero) return IntPtr.Zero;
        if (uMsg == NativeMethods.WM_HOTKEY) { _hotkeys?.HandleHotkey(wParam); return IntPtr.Zero; }
        if (uMsg == NativeMethods.WM_CLIPBOARDUPDATE) { _clipboard.HandleClipboardUpdate(); return IntPtr.Zero; }
        if (uMsg == TrayIconService.CallbackMessage) { _tray?.HandleTrayMessage(lParam); return IntPtr.Zero; }
        if (uMsg == NativeMethods.WM_DISPLAYCHANGE || uMsg == NativeMethods.WM_DPICHANGED) DispatcherQueue.TryEnqueue(AnchorToMonitor);
        else if (uMsg == NativeMethods.WM_POWERBROADCAST)
        {
            int evt = wParam.ToInt32();
            if (evt == NativeMethods.PBT_APMPOWERSTATUSCHANGE) DispatcherQueue.TryEnqueue(HandlePowerChange);
            else if (evt == NativeMethods.PBT_APMRESUMEAUTOMATIC) DispatcherQueue.TryEnqueue(() => { AnchorToMonitor(); FlashLivingLight(); });
        }
        return NativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void WireServices()
    {
        _settings.SettingsChanged += s =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                ProtocolService.SetRegistered(s.RegisterUrlProtocol);
                _devices.SyncWatcherSetting();
                _soundSyncLight.SyncState();
                if (_tray is not null) _tray.IsSoundSyncActive = s.SoundSyncLightEnabled;
                ApplyThemeAndLayout();
                AnchorToMonitor();
                UpdateCompactView();
                RefreshExpandedView();
                _privacy.EvaluateAuto();
            });
        };

        _media.MediaChanged += () => { UpdateCompactView(); if (_isExpanded && _activeTab == "media") RefreshMediaTab(); SyncWaveTimer(); ApplyThemeAndLayout(); };

        _audio.Initialize();
        _audio.VolumeChanged += (pct, muted, external) =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isExpanded && _activeTab == "media")
                {
                    _suppressVolumeEvent = true;
                    QuickVolumeSlider.Value = pct;
                    MuteIcon.Glyph = muted ? "\uE74F" : "\uE767";
                    _suppressVolumeEvent = false;
                }
                if (external && _settings.Current.ShowHudPopups && !_isExpanded)
                {
                    ShowHud(muted ? "\uE74F" : "\uE767", muted ? "Muted" : $"{pct}%", pct, Color.FromArgb(255, 56, 189, 248));
                    _sound.Play(PilloraSound.HudBump);
                }
            });
        };

        _focus.FocusChanged += () => { if (_tray is not null) _tray.IsFocusRunning = _focus.IsRunning; UpdateCompactView(); if (_isExpanded && _activeTab == "focus") RefreshFocusTab(); };
        _focus.FocusCompleted += () => { ShowHud("\uE916", "Focus complete", null, ResolveAccentColor()); _livingLight.Pulse(232, 106, 84, 86, 178, 228, playSound: false); };

        _privacy.ShieldChanged += (active, reason) =>
        {
            if (_tray is not null) _tray.IsPrivacyActive = active;
            UpdateCompactView();
            ApplyThemeAndLayout();
            ShowHud(active ? "\uE72E" : "\uE785", active ? (string.IsNullOrEmpty(reason) ? "Shields up" : reason) : "Shield off", null,
                active ? Color.FromArgb(255, 255, 107, 87) : Color.FromArgb(255, 52, 211, 153));
        };

        _shelf.ShelfChanged += () => DispatcherQueue.TryEnqueue(() => { if (_isExpanded && _activeTab == "shelf") RefreshShelfTab(); });
        _drop.DropChanged += () => DispatcherQueue.TryEnqueue(() => { if (_isExpanded && _activeTab == "drop") _ = RefreshDropTabAsync(); });
        _devices.DevicesChanged += () => { if (_isExpanded && _activeTab == "devices") RefreshDevicesTab(); };
        _devices.AirPodsDetected += ap =>
        {
            _livingLight.Pulse(52, 211, 153, 56, 189, 248, playSound: false);
            _sound.Play(PilloraSound.DropReady);
            ShowHud("\uE7F6", $"{ap.ModelName} L {(ap.LeftPercent>=0?ap.LeftPercent+"%":"?")} R {(ap.RightPercent>=0?ap.RightPercent+"%":"?")}", null, ResolveAccentColor());
        };
        _today.TodayChanged += () => { UpdateCompactView(); if (_isExpanded && _activeTab == "today") RefreshTodayTab(); };
        _undo.UndoChanged += () => { if (_isExpanded && _activeTab == "undo") RefreshUndoTab(); };
    }

    public void OpenTab(string tab)
    {
        _activeTab = tab;
        if (!_isExpanded) Expand();
        else RefreshExpandedView();
    }

    public void TogglePrivacy() => _privacy.ToggleManual();

    public void ToggleSoundSyncLight()
    {
        bool next = !_settings.Current.SoundSyncLightEnabled;
        _settings.Update(s => s.SoundSyncLightEnabled = next);
        if (_tray is not null) _tray.IsSoundSyncActive = next;
        _sound.Play(next ? PilloraSound.Expand : PilloraSound.Collapse);
        ShowHud("\uE8D6", next ? "Sound-Sync On" : "Sound-Sync Off", null,
            next ? Color.FromArgb(255, 52, 211, 153) : Color.FromArgb(255, 148, 163, 184));
    }

    public void StageDropFile(string path)
    {
        _drop.StageFile(path);
        _sound.Play(PilloraSound.DropReady);
        OpenTab("drop");
    }

    public void FlashLivingLight()
    {
        var a = ResolveAccentColor();
        _livingLight.Pulse(a.R, a.G, a.B, 56, 189, 248);
    }

    private void AnchorToMonitor()
    {
        var monitors = new List<(IntPtr Handle, NativeMethods.RECT Rect)>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfoW(hMon, ref info)) monitors.Add((hMon, info.rcMonitor));
            return true;
        }, IntPtr.Zero);
        if (monitors.Count == 0) return;

        var target = monitors[Math.Clamp(_settings.Current.MonitorIndex, 0, monitors.Count - 1)];
        _currentMonitor = target.Handle;

        double scale = Math.Max(1.0, NativeMethods.GetDpiForWindow(_hwnd) / 96.0);
        int wPx = (int)Math.Round(HostWidthDip * scale);
        int hPx = (int)Math.Round(HostHeightDip * scale);
        int xPx = target.Rect.Left + ((target.Rect.Right - target.Rect.Left) - wPx) / 2;
        NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, xPx, target.Rect.Top, wPx, hPx,
            NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);

        // Self-verify client origin hits exact monitor top (if WinUI child/presenter adds any offset, compensate!)
        var origin = new NativeMethods.POINT { X = 0, Y = 0 };
        if (NativeMethods.ClientToScreen(_hwnd, ref origin) && origin.Y != target.Rect.Top)
        {
            int deltaY = target.Rect.Top - origin.Y;
            NativeMethods.SetWindowPos(_hwnd, NativeMethods.HWND_TOPMOST, xPx, target.Rect.Top + deltaY, wPx, hPx,
                NativeMethods.SWP_FRAMECHANGED | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);
        }
    }

    private void ApplyThemeAndLayout()
    {
        var s = _settings.Current;
        var accent = ResolveAccentColor();
        bool isDocked = s.Position == DockPosition.TopDocked;
        double topGap = isDocked ? 0 : s.FloatingTopGapPx;
        PillContainer.Margin = new Thickness(0, topGap, 0, 0);
        ExpandedView.Width = s.WidthMode == PillWidthMode.Compact ? 548 : 600;
        TabSpacesBtn.Visibility = s.DesktopsTabEnabled ? Visibility.Visible : Visibility.Collapsed;

        // Concave shoulder flares appear whenever docked flush to the top bezel
        var flareVis = isDocked ? Visibility.Visible : Visibility.Collapsed;
        LeftFlare.Visibility = flareVis;
        RightFlare.Visibility = flareVis;

        // Hallmark Restrained Palette (Tinted graphite H=250 + single signal accent)
        var surfaceDark = Color.FromArgb(255, 14, 16, 20);       // #0E1014
        var hairlineBrush = new SolidColorBrush(Color.FromArgb(255, 42, 47, 59)); // #2A2F3B
        double bottomRadius = _isExpanded ? 18 : (_isDragSplit ? 14 : 11);
        var notchCorners = isDocked
            ? new CornerRadius(0, 0, bottomRadius, bottomRadius)
            : new CornerRadius(_isExpanded ? 14 : 999);

        SolidColorBrush surfaceBrush;
        if (s.Theme == PillPersona.ObsidianDock)
        {
            // Pure silent hardware notch: zero ambient halo at rest, crisp hairline only on shield/expansion
            surfaceBrush = new SolidColorBrush(surfaceDark);
            PillBorder.Background = surfaceBrush;
            PillBorder.BorderBrush = _privacy.IsShieldActive
                ? new SolidColorBrush(Color.FromArgb(200, 232, 106, 84))
                : hairlineBrush;
            PillBorder.BorderThickness = isDocked
                ? (_privacy.IsShieldActive ? new Thickness(1, 0, 1, 1) : new Thickness(0))
                : new Thickness(1);
            PillBorder.CornerRadius = notchCorners;
            PillGlowBorder.Opacity = 0.0;
        }
        else if (s.Theme == PillPersona.Crystal)
        {
            // High-opacity frosted graphite so underlying web text never bleeds through!
            surfaceBrush = new SolidColorBrush(Color.FromArgb(244, 21, 24, 31));
            PillBorder.Background = surfaceBrush;
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(90, 242, 243, 245));
            PillBorder.BorderThickness = isDocked ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            PillBorder.CornerRadius = notchCorners;
            PillGlowBorder.Opacity = 0.0;
        }
        else // Glow Notch (PilloraPop)
        {
            surfaceBrush = new SolidColorBrush(surfaceDark);
            PillBorder.Background = surfaceBrush;
            PillBorder.BorderBrush = _privacy.IsShieldActive
                ? new SolidColorBrush(Color.FromArgb(200, 232, 106, 84))
                : new SolidColorBrush(Color.FromArgb(95, accent.R, accent.G, accent.B));
            PillBorder.BorderThickness = isDocked ? new Thickness(1, 0, 1, 1) : new Thickness(1);
            PillBorder.CornerRadius = notchCorners;
            PillGlowBorder.Opacity = (_isExpanded && s.ShowMediaArtworkGlow) ? 0.16 : 0.0;
            PillGlowBorder.Background = new SolidColorBrush(Color.FromArgb(48, accent.R, accent.G, accent.B));
        }

        // Sync concave shoulder flare fills to exact notch body surface
        LeftFlare.Fill = surfaceBrush;
        RightFlare.Fill = surfaceBrush;

        // Clean 4px-grid padding
        PillBorder.Padding = _isExpanded
            ? new Thickness(18, 10, 18, 14)
            : (isDocked ? new Thickness(14, 4, 14, 5) : new Thickness(14, 6, 14, 6));
        PillGlowBorder.CornerRadius = notchCorners;

        // Single accent fill with high-contrast dark ink (#0E1014, >6:1 contrast!)
        var accentBrush = new SolidColorBrush(accent);
        PlayPauseBtn.Background = accentBrush;
        PlayPauseBtn.Foreground = new SolidColorBrush(surfaceDark);
        FocusStartBtn.Background = accentBrush;
        FocusStartBtn.Foreground = new SolidColorBrush(surfaceDark);
        QuickShieldBtn.Foreground = _privacy.IsShieldActive
            ? accentBrush
            : new SolidColorBrush(Color.FromArgb(255, 155, 162, 176));

        CompactDot.Background = accentBrush;
        SyncSliderAccent(MediaScrubber, accent);
        SyncSliderAccent(QuickVolumeSlider, accent);
        SyncSliderAccent(BrightnessSlider, accent);
        CtrlSoundBtn.Content = s.SoundEnabled ? $"Sound {(int)(s.SoundVolume * 100)}%" : "Sound off";
        CtrlSyncLightBtn.Content = s.SoundSyncLightEnabled ? "Sync on" : "Sync off";
        CtrlSyncLightBtn.Background = new SolidColorBrush(s.SoundSyncLightEnabled
            ? Color.FromArgb(255, 33, 37, 47)
            : Color.FromArgb(255, 23, 26, 33));
        CtrlSyncLightBtn.Foreground = s.SoundSyncLightEnabled
            ? accentBrush
            : new SolidColorBrush(Color.FromArgb(255, 242, 243, 245));
    }

    private static void SyncSliderAccent(Slider slider, Color accent)
    {
        var b = new SolidColorBrush(accent);
        slider.Resources["SliderTrackValueFill"] = b;
        slider.Resources["SliderTrackValueFillPointerOver"] = b;
        slider.Resources["SliderTrackValueFillPressed"] = b;
    }

    private Color ResolveAccentColor() => _settings.Current.Accent switch
    {
        AccentMode.Coral => Color.FromArgb(255, 232, 106, 84),  // Warm vermilion #E86A54
        AccentMode.Mint => Color.FromArgb(255, 62, 198, 150),
        AccentMode.Sky => Color.FromArgb(255, 86, 178, 228),
        AccentMode.Amber => Color.FromArgb(255, 235, 180, 68),
        AccentMode.Violet => Color.FromArgb(255, 164, 138, 235),
        _ => (_media.ActiveSession?.IsPlaying == true && _settings.Current.ShowMediaArtworkGlow)
            ? _media.ActiveSession.AccentColor
            : Color.FromArgb(255, 232, 106, 84)
    };

    private void ToggleExpanded() { if (_isExpanded) Collapse(); else Expand(); }

    private void Expand()
    {
        _isExpanded = true; _isHudVisible = false; _isDragSplit = false;
        _hudHideTimer.Stop();
        CompactView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Collapsed;
        DragSplitView.Visibility = Visibility.Collapsed;
        ExpandedView.Visibility = Visibility.Visible;
        ApplyThemeAndLayout();
        RefreshExpandedView();
        SetClickThrough(false);
        PlaySpringPop(true);
        _sound.Play(PilloraSound.Expand);
        SyncWaveTimer();
    }

    private void Collapse()
    {
        _isExpanded = false; _isDragSplit = false;
        _hoverExpandTimer.Stop();
        _hoverCollapseTimer.Stop();
        ExpandedView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Collapsed;
        DragSplitView.Visibility = Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible;
        ApplyThemeAndLayout();
        UpdateCompactView();
        PlaySpringPop(false);
        _sound.Play(PilloraSound.Collapse);
        SyncWaveTimer();
    }

    // Hallmark "brisk instrument" motion: fast, settled, zero rubbery bounce
    private void PlaySpringPop(bool grow)
    {
        if (_compositor is null || _pillVisual is null || _settings.Current.ReduceMotion) return;
        try
        {
            double w = Math.Max(1, PillContainer.ActualWidth > 0 ? PillContainer.ActualWidth : 180);
            _pillVisual.CenterPoint = new Vector3((float)(w / 2.0), 0f, 0f);
            var spring = _compositor.CreateSpringVector3Animation();
            spring.InitialValue = grow ? new Vector3(0.95f, 0.90f, 1f) : new Vector3(1.02f, 1.03f, 1f);
            spring.FinalValue = Vector3.One;
            spring.DampingRatio = grow ? 0.92f : 0.99f;
            spring.Period = TimeSpan.FromMilliseconds(grow ? 58 : 48);
            _pillVisual.StartAnimation("Scale", spring);
        }
        catch { }
    }

    private void UpdateCompactView()
    {
        var active = _media.ActiveSession;
        bool playing = active?.IsPlaying == true;
        bool focus = _focus.IsRunning;
        var soon = _today.NextSoonMeeting;
        var accent = ResolveAccentColor();

        if (_privacy.IsShieldActive)
        {
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Visible;
            CompactDot.Background = new SolidColorBrush(accent);
            CompactLeftText.Text = "Hidden";
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }
        else if (playing && active is not null)
        {
            CompactArtBorder.Visibility = active.Artwork is not null ? Visibility.Visible : Visibility.Collapsed;
            CompactArtImage.Source = active.Artwork;
            CompactDot.Visibility = Visibility.Collapsed;
            CompactLeftText.Text = active.Title;
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactWave.Visibility = Visibility.Visible;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }
        else if (soon is not null)
        {
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Visible;
            CompactDot.Background = new SolidColorBrush(accent);
            CompactLeftText.Text = soon.IsLiveNow ? soon.Title : $"{soon.Title} in {soon.MinutesAway}m";
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }
        else if (focus)
        {
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Collapsed;
            CompactLeftText.Text = "Focus";
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }
        else
        {
            // Pure silent hardware notch at rest: zero decorative dots
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Collapsed;
            CompactLeftText.Text = "";
            IdleCenterBar.Visibility = Visibility.Visible;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }

        CompactTimerText.Visibility = focus ? Visibility.Visible : Visibility.Collapsed;
        CompactTimerText.Text = _focus.FormattedRemaining;
    }

    private void ShowHud(string glyph, string textOrValue, double? percent, Color accentColor)
    {
        if (_isExpanded || _isDragSplit) return;
        _isHudVisible = true;
        CompactView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Visible;
        HudGlyph.Text = glyph;
        HudGlyph.Foreground = new SolidColorBrush(accentColor);
        if (percent.HasValue)
        {
            HudBarPanel.Visibility = Visibility.Visible; HudMessageText.Visibility = Visibility.Collapsed;
            HudProgress.Value = Math.Clamp(percent.Value, 0, 100);
            HudProgress.Foreground = new SolidColorBrush(accentColor);
            HudValueText.Text = textOrValue; HudValueText.Visibility = Visibility.Visible;
        }
        else
        {
            HudBarPanel.Visibility = Visibility.Collapsed; HudMessageText.Visibility = Visibility.Visible;
            HudMessageText.Text = textOrValue; HudValueText.Visibility = Visibility.Collapsed;
        }
        PlaySpringPop(true);
        _hudHideTimer.Stop(); _hudHideTimer.Start();
    }

    private void HideHud()
    {
        if (!_isHudVisible) return;
        _isHudVisible = false;
        if (_isExpanded || _isDragSplit) return;
        HudView.Visibility = Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible;
        UpdateCompactView();
        PlaySpringPop(false);
    }

    // ===== Tab Switcher & Refreshers =====
    private void RefreshExpandedView()
    {
        var map = new (Button Btn, string Key, FrameworkElement Panel)[]
        {
            (TabMediaBtn, "media", MediaTabPanel),
            (TabTodayBtn, "today", TodayTabPanel),
            (TabShelfBtn, "shelf", ShelfTabPanel),
            (TabDropBtn, "drop", DropTabPanel),
            (TabFocusBtn, "focus", FocusTabPanel),
            (TabDevicesBtn, "devices", DevicesTabPanel),
            (TabUndoBtn, "undo", UndoTabPanel),
            (TabSpacesBtn, "spaces", SpacesTabPanel),
            (TabControlsBtn, "controls", ControlsTabPanel),
        };
        var accent = ResolveAccentColor();
        foreach (var (btn, key, panel) in map)
        {
            bool on = key == _activeTab;
            panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            btn.Background = new SolidColorBrush(Colors.Transparent);
            btn.BorderBrush = new SolidColorBrush(on ? accent : Colors.Transparent);
            btn.Foreground = new SolidColorBrush(on
                ? Color.FromArgb(255, 242, 243, 245)
                : Color.FromArgb(255, 155, 162, 176));
            btn.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }

        switch (_activeTab)
        {
            case "media": RefreshMediaTab(); break;
            case "today": RefreshTodayTab(); break;
            case "shelf": RefreshShelfTab(); break;
            case "drop": _ = RefreshDropTabAsync(); break;
            case "focus": RefreshFocusTab(); break;
            case "devices": RefreshDevicesTab(); break;
            case "undo": RefreshUndoTab(); break;
            case "spaces": RefreshSpacesTab(); break;
            case "controls": RefreshControlsTab(); break;
        }
    }

    private void RefreshMediaTab()
    {
        var active = _media.ActiveSession;
        if (active is null)
        {
            MediaTitleText.Text = "No media playing";
            MediaArtistText.Text = "Start Spotify, Chrome, or VLC.";
            MediaSourceBadge.Visibility = Visibility.Collapsed;
            MediaArtImage.Source = null; MediaPlaceholderIcon.Visibility = Visibility.Visible;
            MediaPosText.Text = "0:00"; MediaDurText.Text = "0:00";
            if (!_isDraggingScrubber) MediaScrubber.Value = 0;
            PlayPauseIcon.Glyph = "\uE768"; DualPlayerBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            MediaTitleText.Text = active.Title;
            MediaArtistText.Text = string.IsNullOrEmpty(active.Artist) ? active.AppName : active.Artist;
            MediaSourceText.Text = active.AppName; MediaSourceBadge.Visibility = Visibility.Visible;
            MediaArtImage.Source = active.Artwork;
            MediaPlaceholderIcon.Visibility = active.Artwork is null ? Visibility.Visible : Visibility.Collapsed;
            PlayPauseIcon.Glyph = active.IsPlaying ? "\uE769" : "\uE768";
            if (!_isDraggingScrubber && active.Duration.TotalSeconds > 1)
            {
                MediaPosText.Text = FormatTime(active.Position);
                MediaDurText.Text = FormatTime(active.Duration);
                MediaScrubber.Value = Math.Clamp(active.Position.TotalSeconds / active.Duration.TotalSeconds * 100.0, 0, 100);
            }
            var other = _settings.Current.ShowDualPlayer ? _media.Sessions.FirstOrDefault(x => x.SessionId != active.SessionId) : null;
            if (other is not null)
            {
                _secondarySessionId = other.SessionId;
                DualPlayerText.Text = $"{other.Title} ({other.AppName})";
                DualPlayBtn.Content = other.IsPlaying ? "Pause" : "Play";
                DualPlayerBorder.Visibility = Visibility.Visible;
            }
            else DualPlayerBorder.Visibility = Visibility.Collapsed;
        }
        _suppressVolumeEvent = true;
        QuickVolumeSlider.Value = _audio.VolumePercent;
        MuteIcon.Glyph = _audio.IsMuted ? "\uE74F" : "\uE767";
        AudioDeviceLabel.Text = _audio.DefaultDeviceName;
        _suppressVolumeEvent = false;
    }

    private void RefreshTodayTab()
    {
        TodayItemsPanel.Children.Clear();
        if (_today.UpcomingEvents.Count == 0 && _today.RecentAlerts.Count == 0)
        {
            TodayItemsPanel.Children.Add(new TextBlock
            {
                Text = "Add a Google/Outlook .ics calendar feed in Preferences to see upcoming meetings & 1-click Join links. Notifications: " + _today.NotificationsStatus,
                FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)), TextWrapping = TextWrapping.Wrap
            });
            return;
        }

        foreach (var ev in _today.UpcomingEvents.Take(4))
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = ev.Title, FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = ev.IsLiveNow ? "Live now" : $"{ev.StartLocal:ddd HH:mm} ({ev.MinutesAway}m)", FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)) });
            row.Children.Add(info);
            if (!string.IsNullOrEmpty(ev.JoinUrl))
            {
                var joinBtn = new Button { Content = string.IsNullOrEmpty(ev.Platform) ? "Join" : ev.Platform, CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 3, 11, 3), FontSize = 11.5, Background = new SolidColorBrush(ResolveAccentColor()), Foreground = new SolidColorBrush(Color.FromArgb(255, 14, 16, 20)), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, BorderThickness = new Thickness(0) };
                var url = ev.JoinUrl; joinBtn.Click += (_, _) => TodayService.OpenJoinUrl(url);
                Grid.SetColumn(joinBtn, 1); row.Children.Add(joinBtn);
            }
            TodayItemsPanel.Children.Add(new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 7, 10, 7), Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)), Child = row });
        }

        foreach (var al in _today.RecentAlerts.Take(3))
        {
            TodayItemsPanel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 5, 10, 5),
                Background = new SolidColorBrush(Color.FromArgb(18, 56, 189, 248)),
                Child = new TextBlock { Text = $"{al.AppName}: {al.Title} {al.Body}".Trim(), FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis }
            });
        }
    }

    private void RefreshShelfTab()
    {
        ShelfItemsPanel.Children.Clear();
        ShelfHeaderText.Text = _shelf.Items.Count == 0 ? "Shelf" : $"Shelf ({_shelf.Items.Count})";
        if (_shelf.Items.Count == 0)
        {
            ShelfItemsPanel.Children.Add(new TextBlock { Text = "Drag files or folders onto the notch to keep a safe local copy.", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 155, 162, 176)), TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var item in _shelf.Items.Take(8))
        {
            var g = new Grid { ColumnSpacing = 6, CanDrag = true };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.DragStarting += async (_, args) =>
            {
                var def = args.GetDeferral();
                try
                {
                    var p = File.Exists(item.StoredPath) ? item.StoredPath : item.OriginalPath;
                    if (File.Exists(p)) args.Data.SetStorageItems([await StorageFile.GetFileFromPathAsync(p)]);
                }
                catch { }
                finally { def.Complete(); }
            };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Name, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.White), TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = item.FormattedSize, FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromArgb(165, 255, 255, 255)) });
            g.Children.Add(text);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var openB = new Button { Content = "Open", CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Background = new SolidColorBrush(Color.FromArgb(255, 33, 37, 47)), Foreground = new SolidColorBrush(Color.FromArgb(255, 242, 243, 245)), BorderThickness = new Thickness(0) };
            openB.Click += (_, _) => ShelfService.OpenItem(item);
            var dropB = new Button { Content = "Drop", CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Background = new SolidColorBrush(ResolveAccentColor()), Foreground = new SolidColorBrush(Color.FromArgb(255, 14, 16, 20)), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, BorderThickness = new Thickness(0) };
            dropB.Click += (_, _) => StageDropFile(File.Exists(item.StoredPath) ? item.StoredPath : item.OriginalPath);
            var rmB = new Button { Content = "Remove", CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 3, 7, 3), FontSize = 11, Background = new SolidColorBrush(Colors.Transparent), Foreground = new SolidColorBrush(Color.FromArgb(255, 155, 162, 176)), BorderThickness = new Thickness(0) };
            rmB.Click += (_, _) => _shelf.Remove(item.Id);
            btns.Children.Add(openB); btns.Children.Add(dropB); btns.Children.Add(rmB);
            Grid.SetColumn(btns, 1); g.Children.Add(btns);
            ShelfItemsPanel.Children.Add(new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)), Child = g });
        }
    }

    private async Task RefreshDropTabAsync()
    {
        DropStatusText.Text = _drop.StatusMessage;
        DropPeersText.Text = _drop.DiscoveredPeers.Count > 0
            ? "LocalSend peers: " + string.Join(", ", _drop.DiscoveredPeers.Select(p => $"{p.Alias} ({p.Ip})"))
            : "";

        if (_drop.ActiveQrPngBytes is not null)
        {
            var img = new BitmapImage();
            using var ms = new InMemoryRandomAccessStream();
            using var dw = new DataWriter(ms);
            dw.WriteBytes(_drop.ActiveQrPngBytes);
            await dw.StoreAsync();
            ms.Seek(0);
            await img.SetSourceAsync(ms);
            DropQrImage.Source = img;
            DropQrPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            DropQrImage.Source = null;
            DropQrPlaceholder.Visibility = Visibility.Visible;
        }
    }

    private void RefreshFocusTab()
    {
        FocusTimeText.Text = _focus.FormattedRemaining;
        FocusProgressBar.Value = _focus.Progress * 100.0;
        FocusStartBtn.Content = _focus.IsRunning ? "Pause" : "Start";
        FocusSubtitleText.Text = _focus.IsCompleted ? "Session complete."
            : _focus.IsRunning ? (_settings.Current.KeepAwakeDuringFocus ? $"{_settings.Current.PinnedFocusTask}, screen kept awake" : _settings.Current.PinnedFocusTask)
            : "Ready";
    }

    private void RefreshDevicesTab()
    {
        if (_devices.AirPods is not null)
        {
            AirPodsCard.Visibility = Visibility.Visible;
            AirPodsNameText.Text = _devices.AirPods.ModelName;
            ApLeftText.Text = _devices.AirPods.LeftPercent >= 0 ? $"{_devices.AirPods.LeftPercent}%" : "--";
            ApRightText.Text = _devices.AirPods.RightPercent >= 0 ? $"{_devices.AirPods.RightPercent}%" : "--";
            ApCaseText.Text = _devices.AirPods.CasePercent >= 0 ? $"{_devices.AirPods.CasePercent}%" : "--";
        }
        else AirPodsCard.Visibility = Visibility.Collapsed;

        DevicesListPanel.Children.Clear();
        if (_devices.Devices.Count == 0 && _devices.AirPods is null)
        {
            DevicesListPanel.Children.Add(new TextBlock { Text = "Open AirPods nearby or connect a Bluetooth headset to read battery levels.", FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 155, 162, 176)), TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var d in _devices.Devices.Take(6))
        {
            var g = new Grid();
            g.Children.Add(new TextBlock { Text = d.Name, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 242, 243, 245)), TextTrimming = TextTrimming.CharacterEllipsis });
            g.Children.Add(new TextBlock { Text = d.BatteryPercent >= 0 ? $"{d.BatteryPercent}%" : (d.IsConnected ? "Connected" : ""), FontSize = 12, FontFamily = new FontFamily("Cascadia Mono, Consolas"), Foreground = new SolidColorBrush(Color.FromArgb(255, 155, 162, 176)), HorizontalAlignment = HorizontalAlignment.Right });
            DevicesListPanel.Children.Add(new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)), Child = g });
        }
    }

    private void RefreshUndoTab()
    {
        UndoItemsPanel.Children.Clear();
        if (_undo.Items.Count == 0)
        {
            UndoItemsPanel.Children.Add(new TextBlock { Text = "No recently closed apps or moved/trashed personal files yet.", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(175, 255, 255, 255)) });
            return;
        }
        foreach (var item in _undo.Items.Take(6))
        {
            var g = new Grid { ColumnSpacing = 8 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = item.Kind == UndoItemKind.ClosedApp ? $"Quit: {item.Title}" : (item.Kind == UndoItemKind.Trashed ? $"Trashed: {item.Title}" : item.Title);
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var act = new Button { Content = item.Kind == UndoItemKind.ClosedApp ? "Reopen" : "Put back", CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 3), FontSize = 11.5, Background = new SolidColorBrush(ResolveAccentColor()), Foreground = new SolidColorBrush(Color.FromArgb(255, 14, 16, 20)), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, BorderThickness = new Thickness(0) };
            act.Click += (_, _) => { _undo.Restore(item, out var msg); _sound.Play(PilloraSound.Tick); ShowHud("\uE7A7", msg, null, Color.FromArgb(255, 242, 243, 245)); RefreshUndoTab(); };
            Grid.SetColumn(act, 1); g.Children.Add(act);
            UndoItemsPanel.Children.Add(new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 6, 10, 6), Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)), Child = g });
        }
    }

    private void RefreshSpacesTab()
    {
        SpacesWindowsPanel.Children.Clear();
        foreach (var w in DesktopsService.GetOpenWindows(_hwnd).Take(8))
        {
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), BorderThickness = new Thickness(w.OnCurrentDesktop ? 2 : 0, 0, 0, 0),
                BorderBrush = new SolidColorBrush(ResolveAccentColor()),
                Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)),
                Foreground = new SolidColorBrush(w.OnCurrentDesktop ? Color.FromArgb(255, 242, 243, 245) : Color.FromArgb(255, 155, 162, 176)),
                Content = w.Title.Length > 52 ? w.Title[..52] + "…" : w.Title,
                FontSize = 12
            };
            var hwnd = w.Hwnd; btn.Click += (_, _) => { DesktopsService.FocusWindow(hwnd); _sound.Play(PilloraSound.Tick); };
            SpacesWindowsPanel.Children.Add(btn);
        }
    }

    private void RefreshControlsTab()
    {
        CtrlSoundBtn.Content = _settings.Current.SoundEnabled ? $"Sound: {(int)(_settings.Current.SoundVolume * 100)}%" : "Sound: Off";
        var b = BrightnessService.TryGetMonitorBrightness(_currentMonitor);
        if (b.HasValue)
        {
            BrightnessRow.Visibility = Visibility.Visible;
            _suppressBrightnessEvent = true; BrightnessSlider.Value = b.Value; BrightnessValueText.Text = $"{b.Value}%"; _suppressBrightnessEvent = false;
        }
        else BrightnessRow.Visibility = Visibility.Collapsed;

        OutputDevicesPanel.Children.Clear();
        foreach (var dev in _audio.GetOutputDevices().Take(4))
        {
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6),
                BorderThickness = new Thickness(dev.IsDefault ? 2 : 0, 0, 0, 0),
                BorderBrush = new SolidColorBrush(ResolveAccentColor()),
                Background = new SolidColorBrush(Color.FromArgb(255, 23, 26, 33)),
                Foreground = new SolidColorBrush(dev.IsDefault ? Color.FromArgb(255, 242, 243, 245) : Color.FromArgb(255, 155, 162, 176)),
                Content = dev.Name, FontSize = 12, Tag = dev.Id
            };
            btn.Click += (s, _) => { if (s is Button c && c.Tag is string id) { _audio.SetDefaultOutputDevice(id); _sound.Play(PilloraSound.Tick); RefreshControlsTab(); } };
            OutputDevicesPanel.Children.Add(btn);
        }
    }

    // ===== Native Drag & Drop =====
    private void PillContainer_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        if (!_isDragSplit && !_isExpanded)
        {
            _isDragSplit = true;
            CompactView.Visibility = Visibility.Collapsed;
            HudView.Visibility = Visibility.Collapsed;
            DragSplitView.Visibility = Visibility.Visible;
            ApplyThemeAndLayout();
            SetClickThrough(false);
            PlaySpringPop(true);
            _sound.Play(PilloraSound.DropReady);
        }
    }

    private void PillContainer_DragLeave(object sender, DragEventArgs e)
    {
        if (_isDragSplit) Collapse();
    }

    private void DropPocket_DragOver(object sender, DragEventArgs e) => e.AcceptedOperation = DataPackageOperation.Copy;

    private async void PillContainer_Drop(object sender, DragEventArgs e) => await HandleDropAsync(e, toDropTab: false);
    private async void ShelfPocket_Drop(object sender, DragEventArgs e) => await HandleDropAsync(e, toDropTab: false);
    private async void DropPocket_Drop(object sender, DragEventArgs e) => await HandleDropAsync(e, toDropTab: true);

    private async Task HandleDropAsync(DragEventArgs e, bool toDropTab)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var it in items)
                {
                    if (toDropTab) _drop.StageFile(it.Path);
                    else await _shelf.AddPathAsync(it.Path);
                }
                _sound.Play(PilloraSound.FocusStart);
                OpenTab(toDropTab ? "drop" : "shelf");
            }
        }
        catch { }
    }

    // ===== Lightweight Cursor Hit-Test =====
    private void HitTestTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_isShuttingDown || _isHiddenForFullscreen) return;
        if (!NativeMethods.GetCursorPos(out var pt)) return;
        var r = GetPillScreenRect();
        int pad = _isExpanded || _isDragSplit ? 14 : 10;
        bool inside = pt.X >= r.Left - pad && pt.X <= r.Right + pad && pt.Y >= r.Top - pad && pt.Y <= r.Bottom + pad;
        if (inside)
        {
            _hitTestTimer.Interval = TimeSpan.FromMilliseconds(18);
            SetClickThrough(false);
            _hoverCollapseTimer.Stop();
            if (!_isExpanded && !_isDragSplit && _settings.Current.HoverToExpand && !_hoverExpandTimer.IsRunning)
            {
                _hoverExpandTimer.Start();
            }
        }
        else
        {
            _hoverExpandTimer.Stop();
            if (_isExpanded && !_isDraggingScrubber && !IsCursorInsidePill(16) && !_hoverCollapseTimer.IsRunning)
            {
                _hoverCollapseTimer.Start();
            }
            _hitTestTimer.Interval = TimeSpan.FromMilliseconds(pt.Y <= r.Bottom + 90 ? 22 : 95);
            SetClickThrough(true);
        }
    }

    private bool IsCursorInsidePill(int pad)
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return false;
        var r = GetPillScreenRect();
        return pt.X >= r.Left - pad && pt.X <= r.Right + pad && pt.Y >= r.Top - pad && pt.Y <= r.Bottom + pad;
    }

    private NativeMethods.RECT GetPillScreenRect()
    {
        var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        if (_currentMonitor != IntPtr.Zero && NativeMethods.GetMonitorInfoW(_currentMonitor, ref info))
        {
            double scale = Math.Max(1.0, NativeMethods.GetDpiForWindow(_hwnd) / 96.0);
            int hostW = (int)Math.Round(HostWidthDip * scale);
            int hostLeft = info.rcMonitor.Left + ((info.rcMonitor.Right - info.rcMonitor.Left) - hostW) / 2;
            int pxW = (int)Math.Round((PillContainer.ActualWidth > 0 ? PillContainer.ActualWidth : 180) * scale);
            int pxH = (int)Math.Round((PillContainer.ActualHeight > 0 ? PillContainer.ActualHeight : 38) * scale);
            int pxTop = info.rcMonitor.Top + (int)Math.Round(PillContainer.Margin.Top * scale);
            int pxLeft = hostLeft + (hostW - pxW) / 2;
            return new NativeMethods.RECT { Left = pxLeft, Top = pxTop, Right = pxLeft + pxW, Bottom = pxTop + pxH };
        }
        return new NativeMethods.RECT();
    }

    private void SetClickThrough(bool clickThrough)
    {
        if (_isClickThrough == clickThrough) return;
        _isClickThrough = clickThrough;
        long ex = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if (clickThrough) ex |= NativeMethods.WS_EX_TRANSPARENT; else ex &= ~NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
    }

    private void CheckFullscreenAutoHide()
    {
        if (!_settings.Current.AutoHideFullscreen)
        {
            if (_isHiddenForFullscreen) { _isHiddenForFullscreen = false; NativeMethods.ShowWindow(_hwnd, 4); }
            return;
        }
        if (NativeMethods.SHQueryUserNotificationState(out var st) == 0)
        {
            bool hide = st is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            if (hide && !_isHiddenForFullscreen) { _isHiddenForFullscreen = true; if (_isExpanded) Collapse(); NativeMethods.ShowWindow(_hwnd, 0); }
            else if (!hide && _isHiddenForFullscreen) { _isHiddenForFullscreen = false; NativeMethods.ShowWindow(_hwnd, 4); }
        }
    }

    private void CheckCapsLockToggle()
    {
        if (!_settings.Current.ShowHudPopups) return;
        bool caps = (NativeMethods.GetKeyState((int)NativeMethods.VK_CAPITAL) & 1) != 0;
        if (caps != _lastCapsState)
        {
            _lastCapsState = caps;
            ShowHud("\uE757", caps ? "Caps Lock On" : "Caps Lock Off", null, caps ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 148, 163, 184));
            _sound.Play(PilloraSound.HudBump);
        }
    }

    private void HandlePowerChange()
    {
        if (!NativeMethods.GetSystemPowerStatus(out var pwr)) return;
        bool ac = pwr.ACLineStatus == 1;
        int pct = pwr.BatteryLifePercent <= 100 ? pwr.BatteryLifePercent : -1;
        if (ac != _lastAcOnline)
        {
            _lastAcOnline = ac;
            if (ac) { _livingLight.Pulse(52, 211, 153, 56, 189, 248); ShowHud("\uE83E", pct >= 0 ? $"{pct}%" : "Charging", pct >= 0 ? pct : null, Color.FromArgb(255, 52, 211, 153)); }
            else { _livingLight.Pulse(251, 191, 36, 255, 107, 87); ShowHud("\uE850", pct >= 0 ? $"{pct}%" : "On battery", pct >= 0 ? pct : null, Color.FromArgb(255, 251, 191, 36)); }
        }
    }

    private void SyncWaveTimer()
    {
        bool anim = !_settings.Current.ReduceMotion && _media.ActiveSession?.IsPlaying == true;
        if (anim && !_waveTimer.IsRunning) _waveTimer.Start();
        else if (!anim && _waveTimer.IsRunning) _waveTimer.Stop();
    }

    private void WaveTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        _wavePhase += 0.55;
        // Blend real CoreAudio L/R peaks when Sound-Sync is active for genuine beat reactivity!
        double boostL = 1.0, boostR = 1.0;
        if (_settings.Current.SoundSyncLightEnabled)
        {
            boostL = 0.4 + 0.9 * _soundSyncLight.CurrentLeftLevel;
            boostR = 0.4 + 0.9 * _soundSyncLight.CurrentRightLevel;
        }
        Cw1.Height = Math.Clamp(3 + 10 * Math.Abs(Math.Sin(_wavePhase * 1.1)) * boostL, 3, 14);
        Cw2.Height = Math.Clamp(3 + 11 * Math.Abs(Math.Sin(_wavePhase * 1.6 + 0.9)) * boostL, 3, 14);
        Cw3.Height = Math.Clamp(3 + 10 * Math.Abs(Math.Sin(_wavePhase * 1.3 + 2.1)) * boostR, 3, 14);
        Cw4.Height = Math.Clamp(3 + 11 * Math.Abs(Math.Sin(_wavePhase * 1.8 + 3.0)) * boostR, 3, 14);
        if (_isExpanded && _activeTab == "media")
        {
            Ew1.Height = Math.Clamp(5 + 16 * Math.Abs(Math.Sin(_wavePhase * 1.1)) * boostL, 5, 22);
            Ew2.Height = Math.Clamp(5 + 17 * Math.Abs(Math.Sin(_wavePhase * 1.5 + 0.8)) * boostL, 5, 22);
            Ew3.Height = Math.Clamp(5 + 16 * Math.Abs(Math.Sin(_wavePhase * 1.2 + 2.0)) * ((boostL + boostR) * 0.5), 5, 22);
            Ew4.Height = Math.Clamp(5 + 17 * Math.Abs(Math.Sin(_wavePhase * 1.7 + 3.1)) * boostR, 5, 22);
            Ew5.Height = Math.Clamp(5 + 15 * Math.Abs(Math.Sin(_wavePhase * 1.4 + 4.2)) * boostR, 5, 22);
        }
    }

    // ===== UI Event Handlers =====
    private void PillContainer_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _hoverCollapseTimer.Stop();
        if (!_isExpanded && _settings.Current.HoverToExpand && !_isDragSplit)
        {
            if (!_hoverExpandTimer.IsRunning) _hoverExpandTimer.Start();
            return;
        }
        if (!_isExpanded && _compositor is not null && _pillVisual is not null && !_settings.Current.ReduceMotion)
        {
            _pillVisual.CenterPoint = new Vector3((float)(Math.Max(1, PillContainer.ActualWidth) / 2.0), 0f, 0f);
            var sp = _compositor.CreateSpringVector3Animation(); sp.FinalValue = new Vector3(1.045f, 1.045f, 1f); sp.DampingRatio = 0.72f; sp.Period = TimeSpan.FromMilliseconds(55);
            _pillVisual.StartAnimation("Scale", sp);
        }
    }
    private void PillContainer_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hoverExpandTimer.Stop();
        if (_isExpanded && !_isDraggingScrubber)
        {
            _hoverCollapseTimer.Start();
            return;
        }
        if (!_isExpanded && _compositor is not null && _pillVisual is not null && !_settings.Current.ReduceMotion)
        {
            var sp = _compositor.CreateSpringVector3Animation(); sp.FinalValue = Vector3.One; sp.DampingRatio = 0.86f; sp.Period = TimeSpan.FromMilliseconds(55);
            _pillVisual.StartAnimation("Scale", sp);
        }
    }
    private void PillContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _hoverExpandTimer.Stop();
        _hoverCollapseTimer.Stop();
        if (!_isExpanded) Expand();
    }

    private void TabBtn_Click(object sender, RoutedEventArgs e)
    {
        _hoverCollapseTimer.Stop();
        if (sender is Button b && b.Tag is string key) { _activeTab = key; _sound.Play(PilloraSound.Tick); RefreshExpandedView(); }
    }
    private void QuickShieldBtn_Click(object sender, RoutedEventArgs e) => TogglePrivacy();
    private void QuickPrefsBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); OpenPreferencesRequested?.Invoke(); }
    private void QuickCollapseBtn_Click(object sender, RoutedEventArgs e) => Collapse();
    private void OpenClipboardBtn_Click(object sender, RoutedEventArgs e) => OpenClipboardRequested?.Invoke();
    private void OpenNoteBtn_Click(object sender, RoutedEventArgs e) => OpenNoteRequested?.Invoke();
    private void OpenTourBtn_Click(object sender, RoutedEventArgs e) => OpenTourRequested?.Invoke();

    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.TogglePlayPauseAsync(); }
    private async void PrevTrackBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.SkipPreviousAsync(); }
    private async void NextTrackBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.SkipNextAsync(); }
    private async void DualPlayBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.TogglePlayPauseAsync(_secondarySessionId); }

    private async void MediaScrubber_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingScrubber = false;
        var a = _media.ActiveSession;
        if (a is not null && a.Duration.TotalSeconds > 1) await _media.SeekAsync(TimeSpan.FromSeconds(a.Duration.TotalSeconds * (MediaScrubber.Value / 100.0)), a.SessionId);
    }
    private void QuickVolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) { if (!_suppressVolumeEvent && _audio is not null) _audio.SetVolume((int)Math.Round(e.NewValue)); }
    private void MuteBtn_Click(object sender, RoutedEventArgs e) { _audio.ToggleMute(); MuteIcon.Glyph = _audio.IsMuted ? "\uE74F" : "\uE767"; _sound.Play(PilloraSound.Tick); }
    private void BrightnessSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) { if (!_suppressBrightnessEvent && BrightnessValueText is not null) { int v = (int)Math.Round(e.NewValue); BrightnessValueText.Text = $"{v}%"; BrightnessService.TrySetMonitorBrightness(_currentMonitor, v); } }

    private async void RefreshToday_Click(object sender, RoutedEventArgs e) { await _today.RefreshAllAsync(); _sound.Play(PilloraSound.Tick); }
    private async void PickShelfFile_Click(object sender, RoutedEventArgs e) { var f = await PickFileAsync(); if (f is not null) await _shelf.AddPathAsync(f); }
    private void ClearShelf_Click(object sender, RoutedEventArgs e) { _shelf.Clear(); _sound.Play(PilloraSound.Collapse); }
    private async void PickDropFile_Click(object sender, RoutedEventArgs e) { var f = await PickFileAsync(); if (f is not null) StageDropFile(f); }
    private void NearbyShare_Click(object sender, RoutedEventArgs e) => DropService.OpenWindowsNearbyShare(_hwnd);
    private void ScanLocalSend_Click(object sender, RoutedEventArgs e) { _drop.ScanLocalSendOnce(); _sound.Play(PilloraSound.Tick); }
    private void ClearDrop_Click(object sender, RoutedEventArgs e) { _drop.Clear(); _sound.Play(PilloraSound.Collapse); }
    private async void RefreshDevices_Click(object sender, RoutedEventArgs e) { await _devices.RefreshBluetoothDevicesAsync(); _sound.Play(PilloraSound.Tick); }
    private void RefreshUndo_Click(object sender, RoutedEventArgs e) { _undo.LoadRecycleBinRecent(); RefreshUndoTab(); _sound.Play(PilloraSound.Tick); }
    private void PrevDesktop_Click(object sender, RoutedEventArgs e) { DesktopsService.SwitchDesktop(false); _sound.Play(PilloraSound.Tick); }
    private void NextDesktop_Click(object sender, RoutedEventArgs e) { DesktopsService.SwitchDesktop(true); _sound.Play(PilloraSound.Tick); }

    private void FocusStartBtn_Click(object sender, RoutedEventArgs e) => _focus.ToggleStartPause();
    private void FocusPlus5Btn_Click(object sender, RoutedEventArgs e) => _focus.AddFiveMinutes();
    private void FocusResetBtn_Click(object sender, RoutedEventArgs e) => _focus.Reset();
    private void Preset15_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(15);
    private void Preset25_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(25);
    private void Preset50_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(50);

    private void CtrlLightBtn_Click(object sender, RoutedEventArgs e) => FlashLivingLight();
    private void CtrlSyncLightBtn_Click(object sender, RoutedEventArgs e) => ToggleSoundSyncLight();
    private void CtrlSoundToggleBtn_Click(object sender, RoutedEventArgs e) { _settings.Update(s => s.SoundEnabled = !s.SoundEnabled); if (_settings.Current.SoundEnabled) _sound.Preview(PilloraSound.Tick); }

    private async Task<string?> PickFileAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeFilter.Add("*");
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch { return null; }
    }

    private static string FormatTime(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public void ShutdownCleanly()
    {
        _isShuttingDown = true;
        _hitTestTimer.Stop(); _waveTimer.Stop(); _hudHideTimer.Stop(); _fullscreenTimer.Stop(); _capsPollTimer.Stop(); _hoverExpandTimer.Stop(); _hoverCollapseTimer.Stop();
        _hotkeys?.Dispose(); _tray?.Dispose(); _media.Dispose(); _audio.Dispose(); _focus.Dispose();
        _privacy.Dispose(); _clipboard.Dispose(); _devices.Dispose(); _today.Dispose(); _drop.Dispose(); _undo.Dispose(); _soundSyncLight.Dispose();
        Close();
    }
}
