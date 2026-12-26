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
using Microsoft.UI.Xaml.Shapes;
using Pillora.Core;
using Pillora.Services;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class PillWindow : Window
{
    private const int HostWidthDip = 780;
    private const int HostHeightDip = 360;

    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly FocusService _focus;
    private readonly PrivacyService _privacy;
    private readonly LivingLightService _livingLight;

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

    private Compositor? _compositor;
    private Visual? _pillVisual;

    private bool _isExpanded;
    private bool _isHudVisible;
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

        _lastCapsState = (NativeMethods.GetKeyState((int)NativeMethods.VK_CAPITAL) & 1) != 0;
        if (NativeMethods.GetSystemPowerStatus(out var pwr))
        {
            _lastAcOnline = pwr.ACLineStatus == 1;
        }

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
        _hudHideTimer.Interval = TimeSpan.FromMilliseconds(1800);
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

        ApplyThemeAndLayout();
        UpdateCompactView();
        _suppressVolumeEvent = false;
        _suppressBrightnessEvent = false;
        MediaScrubber.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _isDraggingScrubber = true), true);
        _ = _media.InitializeAsync();
    }

    private void ConfigureNativeWindow()
    {
        _hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        _appWindow.IsShownInSwitchers = false;

        // Remove DWM border, rounded frame & drop shadow so only our capsule shows
        var margins = new NativeMethods.MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        NativeMethods.DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        uint noRound = NativeMethods.DWMWCP_DONOTROUND;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref noRound, sizeof(uint));

        uint noColor = NativeMethods.DWMWA_COLOR_NONE;
        NativeMethods.DwmSetWindowAttribute(_hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref noColor, sizeof(uint));

        // Window styles: toolwindow (no Alt+Tab), noactivate (never steals focus), layered, topmost, initially click-through
        long ex = NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));

        // Subclass WndProc for Hotkeys, Tray callbacks, Display/DPI/Power events
        _subclassDelegate = WindowSubclassProc;
        NativeMethods.SetWindowSubclass(_hwnd, _subclassDelegate, 1, 0);

        _hotkeys = new HotkeyService(_hwnd);
        _hotkeys.TogglePillPressed += ToggleExpanded;
        _hotkeys.TogglePrivacyPressed += () => _privacy.ToggleManual();
        _hotkeys.ToggleFocusPressed += () => _focus.ToggleStartPause();
        _hotkeys.OpenPrefsPressed += () => OpenPreferencesRequested?.Invoke();

        _tray = new TrayIconService(_hwnd);
        _tray.TogglePillRequested += ToggleExpanded;
        _tray.ToggleFocusRequested += () => _focus.ToggleStartPause();
        _tray.TogglePrivacyRequested += () => _privacy.ToggleManual();
        _tray.TriggerLivingLightRequested += () => FlashLivingLight();
        _tray.OpenPreferencesRequested += () => OpenPreferencesRequested?.Invoke();
        _tray.QuitRequested += () => QuitRequested?.Invoke();

        _privacy.RegisterWindow(_hwnd);

        // GPU Composition handle for buttery spring morphs
        _pillVisual = ElementCompositionPreview.GetElementVisual(PillContainer);
        _compositor = _pillVisual.Compositor;

        AnchorToMonitor();
    }

    private IntPtr WindowSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (uMsg == NativeMethods.WM_HOTKEY)
        {
            _hotkeys?.HandleHotkey(wParam);
            return IntPtr.Zero;
        }
        if (uMsg == TrayIconService.CallbackMessage)
        {
            _tray?.HandleTrayMessage(lParam);
            return IntPtr.Zero;
        }
        if (uMsg == NativeMethods.WM_DISPLAYCHANGE || uMsg == NativeMethods.WM_DPICHANGED)
        {
            DispatcherQueue.TryEnqueue(AnchorToMonitor);
        }
        else if (uMsg == NativeMethods.WM_POWERBROADCAST)
        {
            int evt = wParam.ToInt32();
            if (evt == NativeMethods.PBT_APMPOWERSTATUSCHANGE)
            {
                DispatcherQueue.TryEnqueue(HandlePowerChange);
            }
            else if (evt == NativeMethods.PBT_APMRESUMEAUTOMATIC)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    AnchorToMonitor();
                    FlashLivingLight();
                });
            }
        }

        return NativeMethods.DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void WireServices()
    {
        _settings.SettingsChanged += _ =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                ApplyThemeAndLayout();
                AnchorToMonitor();
                UpdateCompactView();
                RefreshExpandedView();
                _privacy.EvaluateAuto();
            });
        };

        _media.MediaChanged += () =>
        {
            UpdateCompactView();
            if (_isExpanded && _activeTab == "media") RefreshMediaTab();
            SyncWaveTimer();
            ApplyThemeAndLayout(); // updates dynamic album-art glow!
        };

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

        _focus.FocusChanged += () =>
        {
            if (_tray is not null) _tray.IsFocusRunning = _focus.IsRunning;
            UpdateCompactView();
            if (_isExpanded && _activeTab == "focus") RefreshFocusTab();
        };

        _focus.FocusCompleted += () =>
        {
            ShowHud("\uE916", "Focus complete!", null, Color.FromArgb(255, 52, 211, 153));
            _livingLight.Pulse(52, 211, 153, 56, 189, 248, playSound: false);
        };

        _privacy.ShieldChanged += (active, reason) =>
        {
            if (_tray is not null) _tray.IsPrivacyActive = active;
            UpdateCompactView();
            ApplyThemeAndLayout();
            ShowHud(
                active ? "\uE72E" : "\uE785",
                active ? (string.IsNullOrEmpty(reason) ? "Shields up" : reason) : "Shield off",
                null,
                active ? Color.FromArgb(255, 255, 107, 87) : Color.FromArgb(255, 52, 211, 153));
        };
    }

    public void FlashLivingLight()
    {
        var accent = ResolveAccentColor();
        _livingLight.Pulse(accent.R, accent.G, accent.B, 56, 189, 248);
    }

    private void AnchorToMonitor()
    {
        var monitors = new List<(IntPtr Handle, NativeMethods.RECT Rect)>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfoW(hMon, ref info))
            {
                monitors.Add((hMon, info.rcMonitor));
            }
            return true;
        }, IntPtr.Zero);

        if (monitors.Count == 0) return;

        int idx = Math.Clamp(_settings.Current.MonitorIndex, 0, monitors.Count - 1);
        var target = monitors[idx];
        _currentMonitor = target.Handle;

        double scale = Math.Max(1.0, NativeMethods.GetDpiForWindow(_hwnd) / 96.0);
        int wPx = (int)Math.Round(HostWidthDip * scale);
        int hPx = (int)Math.Round(HostHeightDip * scale);
        int xPx = target.Rect.Left + ((target.Rect.Right - target.Rect.Left) - wPx) / 2;
        int yPx = target.Rect.Top;

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_TOPMOST,
            xPx, yPx, wPx, hPx,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);
    }

    private void ApplyThemeAndLayout()
    {
        var s = _settings.Current;
        var accent = ResolveAccentColor();

        double topMargin = s.Position == DockPosition.TopDocked ? 0 : s.FloatingTopGapPx;
        PillContainer.Margin = new Thickness(0, topMargin, 0, 0);

        // Width preference
        double expandedW = s.WidthMode == PillWidthMode.Compact ? 420 : 468;
        ExpandedView.Width = expandedW;

        // Persona visual tokens
        if (s.Theme == PillPersona.ObsidianDock)
        {
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(255, 5, 5, 7));
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            PillBorder.BorderThickness = new Thickness(1, s.Position == DockPosition.TopDocked ? 0 : 1, 1, 1);
            PillBorder.CornerRadius = s.Position == DockPosition.TopDocked
                ? new CornerRadius(0, 0, _isExpanded ? 24 : 18, _isExpanded ? 24 : 18)
                : new CornerRadius(_isExpanded ? 24 : 20);
            PillGlowBorder.Opacity = 0.0;
        }
        else if (s.Theme == PillPersona.Crystal)
        {
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(196, 26, 32, 46));
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255));
            PillBorder.BorderThickness = new Thickness(1);
            PillBorder.CornerRadius = new CornerRadius(_isExpanded ? 24 : 999);
            PillGlowBorder.Opacity = s.ShowMediaArtworkGlow ? 0.25 : 0.0;
            PillGlowBorder.Background = new SolidColorBrush(Color.FromArgb(80, accent.R, accent.G, accent.B));
        }
        else // Pillora Pop (default!)
        {
            PillBorder.Background = new SolidColorBrush(Color.FromArgb(236, 15, 18, 27));
            PillBorder.BorderBrush = _privacy.IsShieldActive
                ? new SolidColorBrush(Color.FromArgb(165, 239, 68, 68))
                : new SolidColorBrush(Color.FromArgb(72, accent.R, accent.G, accent.B));
            PillBorder.BorderThickness = new Thickness(1);
            PillBorder.CornerRadius = s.Position == DockPosition.TopDocked
                ? new CornerRadius(0, 0, _isExpanded ? 24 : 18, _isExpanded ? 24 : 18)
                : new CornerRadius(_isExpanded ? 24 : 999);
            PillGlowBorder.Opacity = s.ShowMediaArtworkGlow ? 0.38 : 0.12;
            PillGlowBorder.Background = new SolidColorBrush(Color.FromArgb(62, accent.R, accent.G, accent.B));
        }

        // Accent tint on key interactive elements
        PlayPauseBtn.Background = new SolidColorBrush(accent);
        CompactDot.Background = _privacy.IsShieldActive
            ? new SolidColorBrush(Color.FromArgb(255, 239, 68, 68))
            : new SolidColorBrush(accent);
        CtrlSoundBtn.Content = s.SoundEnabled ? $"Sound: {(int)(s.SoundVolume * 100)}%" : "Sound: Off";
    }

    private Color ResolveAccentColor()
    {
        var s = _settings.Current;
        return s.Accent switch
        {
            AccentMode.Coral => Color.FromArgb(255, 255, 107, 87),
            AccentMode.Mint => Color.FromArgb(255, 52, 211, 153),
            AccentMode.Sky => Color.FromArgb(255, 56, 189, 248),
            AccentMode.Amber => Color.FromArgb(255, 251, 191, 36),
            AccentMode.Violet => Color.FromArgb(255, 167, 139, 250),
            _ => (_media.ActiveSession?.IsPlaying == true && _settings.Current.ShowMediaArtworkGlow)
                ? _media.ActiveSession.AccentColor
                : Color.FromArgb(255, 255, 107, 87)
        };
    }

    private void ToggleExpanded()
    {
        if (_isExpanded) Collapse();
        else Expand();
    }

    private void Expand()
    {
        if (_isExpanded) return;
        _isExpanded = true;
        _isHudVisible = false;
        _hudHideTimer.Stop();

        CompactView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Collapsed;
        ExpandedView.Visibility = Visibility.Visible;
        ApplyThemeAndLayout();
        RefreshExpandedView();
        SetClickThrough(false);
        PlaySpringPop(grow: true);
        _sound.Play(PilloraSound.Expand);
        SyncWaveTimer();
    }

    private void Collapse()
    {
        if (!_isExpanded) return;
        _isExpanded = false;

        ExpandedView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible;
        ApplyThemeAndLayout();
        UpdateCompactView();
        PlaySpringPop(grow: false);
        _sound.Play(PilloraSound.Collapse);
        SyncWaveTimer();
    }

    private void PlaySpringPop(bool grow)
    {
        if (_compositor is null || _pillVisual is null || _settings.Current.ReduceMotion) return;

        try
        {
            double w = Math.Max(1, PillContainer.ActualWidth > 0 ? PillContainer.ActualWidth : 200);
            _pillVisual.CenterPoint = new Vector3((float)(w / 2.0), 0f, 0f);

            var spring = _compositor.CreateSpringVector3Animation();
            spring.InitialValue = grow ? new Vector3(0.88f, 0.78f, 1f) : new Vector3(1.06f, 1.08f, 1f);
            spring.FinalValue = Vector3.One;
            spring.DampingRatio = grow ? 0.68f : 0.90f; // subtle playful overshoot on grow, calm settle on shrink
            spring.Period = TimeSpan.FromMilliseconds(grow ? 78 : 65);
            _pillVisual.StartAnimation("Scale", spring);

            var fade = _compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, grow ? 0.76f : 0.9f);
            fade.InsertKeyFrame(1f, 1f);
            fade.Duration = TimeSpan.FromMilliseconds(160);
            _pillVisual.StartAnimation("Opacity", fade);
        }
        catch { }
    }

    private void UpdateCompactView()
    {
        var active = _media.ActiveSession;
        bool hasPlayingMedia = active is not null && active.IsPlaying;
        bool hasFocus = _focus.IsRunning;

        if (_privacy.IsShieldActive)
        {
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Visible;
            CompactLeftText.Text = "Shields up";
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactTimerText.Visibility = hasFocus ? Visibility.Visible : Visibility.Collapsed;
            CompactTimerText.Text = _focus.FormattedRemaining;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Visible;
            CompactRightDot.Background = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
            return;
        }

        if (hasPlayingMedia && active is not null)
        {
            CompactArtBorder.Visibility = active.Artwork is not null ? Visibility.Visible : Visibility.Collapsed;
            CompactArtImage.Source = active.Artwork;
            CompactDot.Visibility = active.Artwork is not null ? Visibility.Collapsed : Visibility.Visible;
            CompactLeftText.Text = active.Title;
            IdleCenterBar.Visibility = Visibility.Collapsed;
            CompactWave.Visibility = Visibility.Visible;
            CompactRightDot.Visibility = Visibility.Collapsed;
        }
        else
        {
            CompactArtBorder.Visibility = Visibility.Collapsed;
            CompactDot.Visibility = Visibility.Visible;
            CompactLeftText.Text = hasFocus ? "Focus" : "";
            IdleCenterBar.Visibility = hasFocus ? Visibility.Collapsed : Visibility.Visible;
            CompactWave.Visibility = Visibility.Collapsed;
            CompactRightDot.Visibility = Visibility.Visible;
            CompactRightDot.Background = new SolidColorBrush(Color.FromArgb(255, 52, 211, 153));
        }

        CompactTimerText.Visibility = hasFocus ? Visibility.Visible : Visibility.Collapsed;
        CompactTimerText.Text = _focus.FormattedRemaining;
    }

    private void ShowHud(string glyph, string textOrValue, double? percent, Color accentColor)
    {
        if (_isExpanded) return;

        _isHudVisible = true;
        CompactView.Visibility = Visibility.Collapsed;
        HudView.Visibility = Visibility.Visible;
        HudGlyph.Text = glyph;
        HudGlyph.Foreground = new SolidColorBrush(accentColor);

        if (percent.HasValue)
        {
            HudBarPanel.Visibility = Visibility.Visible;
            HudMessageText.Visibility = Visibility.Collapsed;
            HudProgress.Value = Math.Clamp(percent.Value, 0, 100);
            HudProgress.Foreground = new SolidColorBrush(accentColor);
            HudValueText.Text = textOrValue;
            HudValueText.Visibility = Visibility.Visible;
        }
        else
        {
            HudBarPanel.Visibility = Visibility.Collapsed;
            HudMessageText.Visibility = Visibility.Visible;
            HudMessageText.Text = textOrValue;
            HudValueText.Visibility = Visibility.Collapsed;
        }

        PlaySpringPop(grow: true);
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void HideHud()
    {
        if (!_isHudVisible) return;
        _isHudVisible = false;
        if (_isExpanded) return;

        HudView.Visibility = Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible;
        UpdateCompactView();
        PlaySpringPop(grow: false);
    }

    // ===== Expanded Tab Refreshers =====
    private void RefreshExpandedView()
    {
        UpdateTabButtonStyles();
        MediaTabPanel.Visibility = _activeTab == "media" ? Visibility.Visible : Visibility.Collapsed;
        FocusTabPanel.Visibility = _activeTab == "focus" ? Visibility.Visible : Visibility.Collapsed;
        ControlsTabPanel.Visibility = _activeTab == "controls" ? Visibility.Visible : Visibility.Collapsed;

        if (_activeTab == "media") RefreshMediaTab();
        else if (_activeTab == "focus") RefreshFocusTab();
        else RefreshControlsTab();
    }

    private void UpdateTabButtonStyles()
    {
        StyleTabBtn(TabMediaBtn, _activeTab == "media");
        StyleTabBtn(TabFocusBtn, _activeTab == "focus");
        StyleTabBtn(TabControlsBtn, _activeTab == "controls");
    }

    private static void StyleTabBtn(Button btn, bool active)
    {
        btn.Background = new SolidColorBrush(active ? Color.FromArgb(56, 255, 255, 255) : Color.FromArgb(0, 0, 0, 0));
        btn.Foreground = new SolidColorBrush(active ? Color.FromArgb(255, 246, 247, 251) : Color.FromArgb(180, 255, 255, 255));
        btn.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
    }

    private void RefreshMediaTab()
    {
        var active = _media.ActiveSession;
        if (active is null)
        {
            MediaTitleText.Text = "Nothing playing right now";
            MediaArtistText.Text = "Start Spotify, Chrome, or VLC to control it here";
            MediaSourceBadge.Visibility = Visibility.Collapsed;
            MediaArtImage.Source = null;
            MediaPlaceholderIcon.Visibility = Visibility.Visible;
            MediaPosText.Text = "0:00";
            MediaDurText.Text = "0:00";
            if (!_isDraggingScrubber) MediaScrubber.Value = 0;
            PlayPauseIcon.Glyph = "\uE768";
            DualPlayerBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            MediaTitleText.Text = active.Title;
            MediaArtistText.Text = string.IsNullOrEmpty(active.Artist) ? active.AppName : active.Artist;
            MediaSourceText.Text = active.AppName;
            MediaSourceBadge.Visibility = Visibility.Visible;
            MediaArtImage.Source = active.Artwork;
            MediaPlaceholderIcon.Visibility = active.Artwork is null ? Visibility.Visible : Visibility.Collapsed;
            PlayPauseIcon.Glyph = active.IsPlaying ? "\uE769" : "\uE768";

            if (!_isDraggingScrubber && active.Duration.TotalSeconds > 1)
            {
                MediaPosText.Text = FormatTime(active.Position);
                MediaDurText.Text = FormatTime(active.Duration);
                MediaScrubber.Value = Math.Clamp(active.Position.TotalSeconds / active.Duration.TotalSeconds * 100.0, 0, 100);
            }

            if (_settings.Current.ShowDualPlayer && _media.Sessions.Count > 1)
            {
                var other = _media.Sessions.FirstOrDefault(x => x.SessionId != active.SessionId);
                if (other is not null)
                {
                    _secondarySessionId = other.SessionId;
                    DualPlayerText.Text = $"{other.Title} · {other.AppName}";
                    DualPlayBtn.Content = other.IsPlaying ? "Pause" : "Play";
                    DualPlayerBorder.Visibility = Visibility.Visible;
                }
                else DualPlayerBorder.Visibility = Visibility.Collapsed;
            }
            else DualPlayerBorder.Visibility = Visibility.Collapsed;
        }

        _suppressVolumeEvent = true;
        QuickVolumeSlider.Value = _audio.VolumePercent;
        MuteIcon.Glyph = _audio.IsMuted ? "\uE74F" : "\uE767";
        AudioDeviceLabel.Text = _audio.DefaultDeviceName;
        _suppressVolumeEvent = false;
    }

    private void RefreshFocusTab()
    {
        FocusTimeText.Text = _focus.FormattedRemaining;
        FocusProgressBar.Value = _focus.Progress * 100.0;
        FocusStartBtn.Content = _focus.IsRunning ? "Pause" : "Start";
        FocusSubtitleText.Text = _focus.IsCompleted
            ? "Session finished — nice work!"
            : _focus.IsRunning
                ? (_settings.Current.KeepAwakeDuringFocus ? $"{_settings.Current.PinnedFocusTask} · Keep awake on" : _settings.Current.PinnedFocusTask)
                : $"{_settings.Current.PinnedFocusTask} · Ready when you are";
    }

    private void RefreshControlsTab()
    {
        CtrlShieldBtn.Background = new SolidColorBrush(_privacy.IsShieldActive
            ? Color.FromArgb(120, 239, 68, 68)
            : Color.FromArgb(34, 255, 255, 255));
        CtrlShieldBtn.Content = _privacy.IsShieldActive ? "Shield: On" : "Privacy Shield";
        CtrlSoundBtn.Content = _settings.Current.SoundEnabled ? $"Sound: {(int)(_settings.Current.SoundVolume * 100)}%" : "Sound: Off";

        // Check DDC/CI brightness
        var b = BrightnessService.TryGetMonitorBrightness(_currentMonitor);
        if (b.HasValue)
        {
            BrightnessRow.Visibility = Visibility.Visible;
            _suppressBrightnessEvent = true;
            BrightnessSlider.Value = b.Value;
            BrightnessValueText.Text = $"{b.Value}%";
            _suppressBrightnessEvent = false;
        }
        else
        {
            BrightnessRow.Visibility = Visibility.Collapsed;
        }

        // Populate audio outputs
        OutputDevicesPanel.Children.Clear();
        foreach (var dev in _audio.GetOutputDevices().Take(4))
        {
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 6, 10, 6),
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(dev.IsDefault ? Color.FromArgb(62, 56, 189, 248) : Color.FromArgb(20, 255, 255, 255)),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 246, 247, 251)),
                Content = dev.IsDefault ? $"●  {dev.Name}" : $"○  {dev.Name}",
                FontSize = 12,
                Tag = dev.Id
            };
            btn.Click += (s, _) =>
            {
                if (s is Button clicked && clicked.Tag is string id)
                {
                    _audio.SetDefaultOutputDevice(id);
                    _sound.Play(PilloraSound.Tick);
                    RefreshControlsTab();
                    if (_activeTab == "media") AudioDeviceLabel.Text = _audio.DefaultDeviceName;
                }
            };
            OutputDevicesPanel.Children.Add(btn);
        }
    }

    // ===== Lightweight Cursor Hit-Test for Dynamic Click-Through =====
    private void HitTestTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (_isShuttingDown || _isHiddenForFullscreen) return;
        if (!NativeMethods.GetCursorPos(out var pt)) return;

        var pillRect = GetPillScreenRect();
        int pad = _isExpanded ? 10 : 8;
        bool inside = pt.X >= pillRect.Left - pad && pt.X <= pillRect.Right + pad &&
                      pt.Y >= pillRect.Top - pad && pt.Y <= pillRect.Bottom + pad;

        if (inside)
        {
            _hitTestTimer.Interval = TimeSpan.FromMilliseconds(20);
            SetClickThrough(false);
        }
        else
        {
            // Keep fast polling only while cursor is near the top edge
            bool nearTop = pt.Y <= pillRect.Bottom + 90;
            _hitTestTimer.Interval = TimeSpan.FromMilliseconds(nearTop ? 24 : 95);
            SetClickThrough(true);
        }
    }

    private NativeMethods.RECT GetPillScreenRect()
    {
        var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        if (_currentMonitor != IntPtr.Zero && NativeMethods.GetMonitorInfoW(_currentMonitor, ref info))
        {
            double scale = Math.Max(1.0, NativeMethods.GetDpiForWindow(_hwnd) / 96.0);
            int hostW = (int)Math.Round(HostWidthDip * scale);
            int hostLeft = info.rcMonitor.Left + ((info.rcMonitor.Right - info.rcMonitor.Left) - hostW) / 2;

            double pw = PillContainer.ActualWidth > 0 ? PillContainer.ActualWidth : 180;
            double ph = PillContainer.ActualHeight > 0 ? PillContainer.ActualHeight : 38;
            int pxW = (int)Math.Round(pw * scale);
            int pxH = (int)Math.Round(ph * scale);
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
        if (clickThrough) ex |= NativeMethods.WS_EX_TRANSPARENT;
        else ex &= ~NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtrW(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
    }

    // ===== Full-Screen Auto-Hide =====
    private void CheckFullscreenAutoHide()
    {
        if (!_settings.Current.AutoHideFullscreen)
        {
            if (_isHiddenForFullscreen)
            {
                _isHiddenForFullscreen = false;
                NativeMethods.ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/);
            }
            return;
        }

        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
        {
            bool shouldHide = state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;

            if (shouldHide && !_isHiddenForFullscreen)
            {
                _isHiddenForFullscreen = true;
                if (_isExpanded) Collapse();
                NativeMethods.ShowWindow(_hwnd, 0 /*SW_HIDE*/);
            }
            else if (!shouldHide && _isHiddenForFullscreen)
            {
                _isHiddenForFullscreen = false;
                NativeMethods.ShowWindow(_hwnd, 4 /*SW_SHOWNOACTIVATE*/);
            }
        }
    }

    private void CheckCapsLockToggle()
    {
        if (!_settings.Current.ShowHudPopups) return;
        bool caps = (NativeMethods.GetKeyState((int)NativeMethods.VK_CAPITAL) & 1) != 0;
        if (caps != _lastCapsState)
        {
            _lastCapsState = caps;
            ShowHud("\uE757", caps ? "Caps Lock On" : "Caps Lock Off", null,
                caps ? Color.FromArgb(255, 251, 191, 36) : Color.FromArgb(255, 148, 163, 184));
            _sound.Play(PilloraSound.HudBump);
        }
    }

    private void HandlePowerChange()
    {
        if (!NativeMethods.GetSystemPowerStatus(out var pwr)) return;
        bool acOnline = pwr.ACLineStatus == 1;
        int pct = pwr.BatteryLifePercent <= 100 ? pwr.BatteryLifePercent : -1;

        if (acOnline != _lastAcOnline)
        {
            _lastAcOnline = acOnline;
            if (acOnline)
            {
                _livingLight.Pulse(52, 211, 153, 56, 189, 248);
                if (pct >= 0) ShowHud("\uE83E", $"{pct}%", pct, Color.FromArgb(255, 52, 211, 153));
                else ShowHud("\uE83E", "Charging", null, Color.FromArgb(255, 52, 211, 153));
            }
            else
            {
                _livingLight.Pulse(251, 191, 36, 255, 107, 87);
                if (pct >= 0) ShowHud("\uE850", $"{pct}%", pct, Color.FromArgb(255, 251, 191, 36));
                else ShowHud("\uE850", "On battery", null, Color.FromArgb(255, 251, 191, 36));
            }
        }
    }

    // ===== Waveform Animation Timer (runs ONLY while media plays!) =====
    private void SyncWaveTimer()
    {
        bool shouldAnimate = !_settings.Current.ReduceMotion && _media.ActiveSession?.IsPlaying == true;
        if (shouldAnimate && !_waveTimer.IsRunning) _waveTimer.Start();
        else if (!shouldAnimate && _waveTimer.IsRunning) _waveTimer.Stop();
    }

    private void WaveTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        _wavePhase += 0.55;
        Cw1.Height = 4 + 9 * Math.Abs(Math.Sin(_wavePhase * 1.1));
        Cw2.Height = 4 + 10 * Math.Abs(Math.Sin(_wavePhase * 1.6 + 0.9));
        Cw3.Height = 4 + 9 * Math.Abs(Math.Sin(_wavePhase * 1.3 + 2.1));
        Cw4.Height = 4 + 10 * Math.Abs(Math.Sin(_wavePhase * 1.8 + 3.0));

        if (_isExpanded && _activeTab == "media")
        {
            Ew1.Height = 6 + 15 * Math.Abs(Math.Sin(_wavePhase * 1.1));
            Ew2.Height = 6 + 16 * Math.Abs(Math.Sin(_wavePhase * 1.5 + 0.8));
            Ew3.Height = 6 + 15 * Math.Abs(Math.Sin(_wavePhase * 1.2 + 2.0));
            Ew4.Height = 6 + 16 * Math.Abs(Math.Sin(_wavePhase * 1.7 + 3.1));
            Ew5.Height = 6 + 14 * Math.Abs(Math.Sin(_wavePhase * 1.4 + 4.2));
        }
    }

    // ===== UI Events =====
    private void PillContainer_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!_isExpanded && _compositor is not null && _pillVisual is not null && !_settings.Current.ReduceMotion)
        {
            double w = Math.Max(1, PillContainer.ActualWidth);
            _pillVisual.CenterPoint = new Vector3((float)(w / 2.0), 0f, 0f);
            var spring = _compositor.CreateSpringVector3Animation();
            spring.FinalValue = new Vector3(1.045f, 1.045f, 1f);
            spring.DampingRatio = 0.72f;
            spring.Period = TimeSpan.FromMilliseconds(55);
            _pillVisual.StartAnimation("Scale", spring);
        }
    }

    private void PillContainer_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_isExpanded && _compositor is not null && _pillVisual is not null && !_settings.Current.ReduceMotion)
        {
            var spring = _compositor.CreateSpringVector3Animation();
            spring.FinalValue = Vector3.One;
            spring.DampingRatio = 0.86f;
            spring.Period = TimeSpan.FromMilliseconds(55);
            _pillVisual.StartAnimation("Scale", spring);
        }
    }

    private void PillContainer_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_isExpanded)
        {
            Expand();
        }
    }

    private void TabMediaBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "media"; _sound.Play(PilloraSound.Tick); RefreshExpandedView(); }
    private void TabFocusBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "focus"; _sound.Play(PilloraSound.Tick); RefreshExpandedView(); }
    private void TabControlsBtn_Click(object sender, RoutedEventArgs e) { _activeTab = "controls"; _sound.Play(PilloraSound.Tick); RefreshExpandedView(); }

    private void QuickShieldBtn_Click(object sender, RoutedEventArgs e) => _privacy.ToggleManual();
    private void QuickPrefsBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); OpenPreferencesRequested?.Invoke(); }
    private void QuickCollapseBtn_Click(object sender, RoutedEventArgs e) => Collapse();

    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.TogglePlayPauseAsync(); }
    private async void PrevTrackBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.SkipPreviousAsync(); }
    private async void NextTrackBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.SkipNextAsync(); }
    private async void DualPlayBtn_Click(object sender, RoutedEventArgs e) { _sound.Play(PilloraSound.Tick); await _media.TogglePlayPauseAsync(_secondarySessionId); }

    private async void MediaScrubber_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isDraggingScrubber = false;
        var active = _media.ActiveSession;
        if (active is not null && active.Duration.TotalSeconds > 1)
        {
            var target = TimeSpan.FromSeconds(active.Duration.TotalSeconds * (MediaScrubber.Value / 100.0));
            await _media.SeekAsync(target, active.SessionId);
        }
    }

    private void QuickVolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressVolumeEvent || _audio is null) return;
        _audio.SetVolume((int)Math.Round(e.NewValue));
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        _audio.ToggleMute();
        MuteIcon.Glyph = _audio.IsMuted ? "\uE74F" : "\uE767";
        _sound.Play(PilloraSound.Tick);
    }

    private void BrightnessSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_suppressBrightnessEvent || BrightnessValueText is null) return;
        int val = (int)Math.Round(e.NewValue);
        BrightnessValueText.Text = $"{val}%";
        BrightnessService.TrySetMonitorBrightness(_currentMonitor, val);
    }

    private void FocusStartBtn_Click(object sender, RoutedEventArgs e) => _focus.ToggleStartPause();
    private void FocusPlus5Btn_Click(object sender, RoutedEventArgs e) => _focus.AddFiveMinutes();
    private void FocusResetBtn_Click(object sender, RoutedEventArgs e) => _focus.Reset();
    private void Preset15_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(15);
    private void Preset25_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(25);
    private void Preset50_Click(object sender, RoutedEventArgs e) => _focus.SetPresetMinutes(50);

    private void CtrlLightBtn_Click(object sender, RoutedEventArgs e) => FlashLivingLight();
    private void CtrlSoundToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.Update(s => s.SoundEnabled = !s.SoundEnabled);
        if (_settings.Current.SoundEnabled) _sound.Preview(PilloraSound.Tick);
    }

    private static string FormatTime(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public void ShutdownCleanly()
    {
        _isShuttingDown = true;
        _hitTestTimer.Stop();
        _waveTimer.Stop();
        _hudHideTimer.Stop();
        _fullscreenTimer.Stop();
        _capsPollTimer.Stop();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        _media.Dispose();
        _audio.Dispose();
        _focus.Dispose();
        _privacy.Dispose();
        Close();
    }
}
