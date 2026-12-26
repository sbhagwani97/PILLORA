using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pillora.Core;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class PreferencesWindow : Window
{
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly PillWindow? _pillWindow;
    private bool _loading = true;
    private string _activePage = "appearance";

    public PreferencesWindow(SettingsService settings, SoundService sound, PillWindow? pillWindow)
    {
        InitializeComponent();
        _settings = settings;
        _sound = sound;
        _pillWindow = pillWindow;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var hwnd = WindowNative.GetWindowHandle(this);
        var appWin = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        appWin.Resize(new SizeInt32(820, 620));

        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(icoPath)) appWin.SetIcon(icoPath);

        PopulateMonitors();
        LoadFromSettings();
        ShowPage("appearance");
    }

    private void PopulateMonitors()
    {
        MonitorCombo.Items.Clear();
        int idx = 0;
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfoW(hMon, ref info))
            {
                bool primary = (info.dwFlags & 1) != 0;
                int w = info.rcMonitor.Right - info.rcMonitor.Left;
                int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                MonitorCombo.Items.Add(new ComboBoxItem { Content = primary ? $"Primary ({w}×{h})" : $"Display {idx + 1} ({w}×{h})", Tag = idx });
                idx++;
            }
            return true;
        }, IntPtr.Zero);
        if (MonitorCombo.Items.Count == 0) MonitorCombo.Items.Add(new ComboBoxItem { Content = "Primary", Tag = 0 });
    }

    private void ShowPage(string key)
    {
        _activePage = key;
        var pages = new (Button Nav, string Key, FrameworkElement Page)[]
        {
            (NavAppearance, "appearance", PageAppearance),
            (NavLights, "lights", PageLights),
            (NavSound, "sound", PageSound),
            (NavModules, "modules", PageModules),
            (NavGeneral, "general", PageGeneral),
        };
        foreach (var (nav, k, page) in pages)
        {
            bool on = k == key;
            page.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            nav.Background = new SolidColorBrush(on ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(0, 0, 0, 0));
            nav.Opacity = on ? 1.0 : 0.72;
        }
    }

    private void NavBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string key)
        {
            _sound.Play(PilloraSound.Tick);
            ShowPage(key);
        }
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = _settings.Current;

        HighlightStyleCards(s.Theme);
        HighlightAccentSwatches(s.Accent);
        SelectByTag(PositionCombo, s.Position.ToString());
        SelectByTag(WidthCombo, s.WidthMode.ToString());
        SelectByTag(LivingLightEdgeCombo, s.LivingLightEdge.ToString());
        MonitorCombo.SelectedIndex = Math.Clamp(s.MonitorIndex, 0, Math.Max(0, MonitorCombo.Items.Count - 1));

        TopGapSlider.Value = s.FloatingTopGapPx;
        TopGapLabel.Text = s.Position == DockPosition.TopDocked ? "Docked at y = 0" : $"{(int)s.FloatingTopGapPx} px below top edge";
        TopGapRow.Opacity = s.Position == DockPosition.TopDocked ? 0.45 : 1.0;
        TopGapSlider.IsEnabled = s.Position == DockPosition.Floating;

        ArtworkGlowToggle.IsOn = s.ShowMediaArtworkGlow;
        ReduceMotionToggle.IsOn = s.ReduceMotion;

        SoundMasterToggle.IsOn = s.SoundEnabled;
        SoundVolumeSlider.Value = Math.Round(s.SoundVolume * 100.0);
        SoundVolumeLabel.Text = $"{(int)Math.Round(s.SoundVolume * 100.0)}%";
        SoundMorphToggle.IsOn = s.SoundUiMorph;
        SoundFocusToggle.IsOn = s.SoundFocusChimes;
        SoundPrivacyToggle.IsOn = s.SoundPrivacy;
        SoundHudToggle.IsOn = s.SoundHudBlips;

        ClipboardEnabledToggle.IsOn = s.ClipboardEnabled;
        ClipboardOcrToggle.IsOn = s.ClipboardOcrEnabled;
        ClipboardHelloToggle.IsOn = s.ClipboardRequireHello;
        NotesHelloToggle.IsOn = s.NotesRequireHello;
        NotesVaultBox.Text = s.NotesVaultFolder;

        IcsCountText.Text = $"{s.CalendarIcsUrls.Count} calendar feed(s) configured";
        MirrorNotifToggle.IsOn = s.MirrorNotifications;

        LivingLightToggle.IsOn = s.LivingLightEnabled;
        SoundSyncToggle.IsOn = s.SoundSyncLightEnabled;
        SelectByTag(SoundSyncColorCombo, s.SoundSyncColor.ToString());
        SelectByTag(SoundSyncThicknessCombo, s.SoundSyncThickness.ToString());
        SyncIntensitySlider.Value = Math.Round(s.SoundSyncIntensity * 100.0);
        SyncIntensityLabel.Text = $"{(int)Math.Round(s.SoundSyncIntensity * 100.0)}%";
        SyncSensSlider.Value = Math.Round(s.SoundSyncSensitivity * 100.0);
        SyncSensLabel.Text = $"{s.SoundSyncSensitivity:F2}×";
        BleWatcherToggle.IsOn = s.BluetoothBleWatcherEnabled;
        UndoToggle.IsOn = s.UndoEnabled;
        DesktopsToggle.IsOn = s.DesktopsTabEnabled;
        ProtocolToggle.IsOn = s.RegisterUrlProtocol;

        HoverExpandToggle.IsOn = s.HoverToExpand;
        DualPlayerToggle.IsOn = s.ShowDualPlayer;
        HudPopupToggle.IsOn = s.ShowHudPopups;
        AutoHideFsToggle.IsOn = s.AutoHideFullscreen;
        AutoPrivacyShareToggle.IsOn = s.AutoPrivacyScreenShare;
        AutoPrivacyCamToggle.IsOn = s.AutoPrivacyWebcam;
        KeepAwakeToggle.IsOn = s.KeepAwakeDuringFocus;
        StartWithWinToggle.IsOn = StartupHelper.IsEnabled();
        UpdateStartupStatusLabel(StartWithWinToggle.IsOn);

        SettingsPathText.Text = _settings.SettingsFilePath;
        _loading = false;
    }

    private void HighlightStyleCards(PillPersona active)
    {
        var activeBrush = new SolidColorBrush(Color.FromArgb(255, 255, 107, 87));
        var idleBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
        StyleObsidianCard.BorderBrush = active == PillPersona.ObsidianDock ? activeBrush : idleBrush;
        StyleGlowCard.BorderBrush = active == PillPersona.PilloraPop ? activeBrush : idleBrush;
        StyleCrystalCard.BorderBrush = active == PillPersona.Crystal ? activeBrush : idleBrush;
    }

    private void HighlightAccentSwatches(AccentMode active)
    {
        AccentActiveLabel.Text = active.ToString();
        var white = new SolidColorBrush(Colors.White);
        var clear = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
        SwAdaptive.BorderBrush = active == AccentMode.Adaptive ? white : clear;
        SwCoral.BorderBrush = active == AccentMode.Coral ? white : new SolidColorBrush(Colors.Transparent);
        SwMint.BorderBrush = active == AccentMode.Mint ? white : new SolidColorBrush(Colors.Transparent);
        SwSky.BorderBrush = active == AccentMode.Sky ? white : new SolidColorBrush(Colors.Transparent);
        SwAmber.BorderBrush = active == AccentMode.Amber ? white : new SolidColorBrush(Colors.Transparent);
        SwViolet.BorderBrush = active == AccentMode.Violet ? white : new SolidColorBrush(Colors.Transparent);
    }

    private static void SelectByTag(ComboBox cb, string tag)
    {
        for (int i = 0; i < cb.Items.Count; i++)
            if (cb.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tag) { cb.SelectedIndex = i; return; }
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
    }

    private void StyleCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && Enum.TryParse<PillPersona>(b.Tag?.ToString(), out var v))
        {
            _settings.Update(s => s.Theme = v);
            HighlightStyleCards(v);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && Enum.TryParse<AccentMode>(b.Tag?.ToString(), out var v))
        {
            _settings.Update(s => s.Accent = v);
            HighlightAccentSwatches(v);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void PositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PositionCombo.SelectedItem is not ComboBoxItem i || !Enum.TryParse<DockPosition>(i.Tag?.ToString(), out var v)) return;
        _settings.Update(s => s.Position = v);
        bool floating = v == DockPosition.Floating;
        TopGapSlider.IsEnabled = floating;
        TopGapRow.Opacity = floating ? 1.0 : 0.45;
        TopGapLabel.Text = floating ? $"{(int)TopGapSlider.Value} px below top edge" : "Docked at y = 0";
        _sound.Play(PilloraSound.Tick);
    }

    private void WidthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (!_loading && WidthCombo.SelectedItem is ComboBoxItem i && Enum.TryParse<PillWidthMode>(i.Tag?.ToString(), out var v)) { _settings.Update(s => s.WidthMode = v); _sound.Play(PilloraSound.Tick); } }
    private void LivingLightEdgeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (!_loading && LivingLightEdgeCombo.SelectedItem is ComboBoxItem i && Enum.TryParse<LivingLightEdge>(i.Tag?.ToString(), out var v)) { _settings.Update(s => s.LivingLightEdge = v); _sound.Play(PilloraSound.Tick); } }
    private void SoundSyncColorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (!_loading && SoundSyncColorCombo.SelectedItem is ComboBoxItem i && Enum.TryParse<SoundSyncColorMode>(i.Tag?.ToString(), out var v)) { _settings.Update(s => s.SoundSyncColor = v); _sound.Play(PilloraSound.Tick); } }
    private void SoundSyncThicknessCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (!_loading && SoundSyncThicknessCombo.SelectedItem is ComboBoxItem i && Enum.TryParse<SoundSyncThickness>(i.Tag?.ToString(), out var v)) { _settings.Update(s => s.SoundSyncThickness = v); _sound.Play(PilloraSound.Tick); } }
    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    { if (!_loading && MonitorCombo.SelectedIndex >= 0) _settings.Update(s => s.MonitorIndex = MonitorCombo.SelectedIndex); }
    private void TopGapSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    { if (_loading) return; int px = (int)Math.Round(e.NewValue); TopGapLabel.Text = $"{px} px below top edge"; _settings.Update(s => s.FloatingTopGapPx = px); }
    private void SoundMasterToggle_Toggled(object sender, RoutedEventArgs e)
    { if (_loading) return; _settings.Update(s => s.SoundEnabled = SoundMasterToggle.IsOn); if (SoundMasterToggle.IsOn) _sound.Preview(PilloraSound.Expand); }
    private void SoundVolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    { if (_loading) return; int pct = (int)Math.Round(e.NewValue); SoundVolumeLabel.Text = $"{pct}%"; _settings.Update(s => s.SoundVolume = pct / 100.0); }
    private void SyncIntensitySlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    { if (_loading) return; int pct = (int)Math.Round(e.NewValue); SyncIntensityLabel.Text = $"{pct}%"; _settings.Update(s => s.SoundSyncIntensity = pct / 100.0); }
    private void SyncSensSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    { if (_loading) return; double sens = Math.Round(e.NewValue / 100.0, 2); SyncSensLabel.Text = $"{sens:F2}×"; _settings.Update(s => s.SoundSyncSensitivity = sens); }

    private void AnyToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Update(s =>
        {
            s.ShowMediaArtworkGlow = ArtworkGlowToggle.IsOn;
            s.ReduceMotion = ReduceMotionToggle.IsOn;
            s.SoundUiMorph = SoundMorphToggle.IsOn;
            s.SoundFocusChimes = SoundFocusToggle.IsOn;
            s.SoundPrivacy = SoundPrivacyToggle.IsOn;
            s.SoundHudBlips = SoundHudToggle.IsOn;
            s.ClipboardEnabled = ClipboardEnabledToggle.IsOn;
            s.ClipboardOcrEnabled = ClipboardOcrToggle.IsOn;
            s.ClipboardRequireHello = ClipboardHelloToggle.IsOn;
            s.NotesRequireHello = NotesHelloToggle.IsOn;
            s.MirrorNotifications = MirrorNotifToggle.IsOn;
            s.LivingLightEnabled = LivingLightToggle.IsOn;
            s.SoundSyncLightEnabled = SoundSyncToggle.IsOn;
            s.BluetoothBleWatcherEnabled = BleWatcherToggle.IsOn;
            s.UndoEnabled = UndoToggle.IsOn;
            s.DesktopsTabEnabled = DesktopsToggle.IsOn;
            s.RegisterUrlProtocol = ProtocolToggle.IsOn;
            s.HoverToExpand = HoverExpandToggle.IsOn;
            s.ShowDualPlayer = DualPlayerToggle.IsOn;
            s.ShowHudPopups = HudPopupToggle.IsOn;
            s.AutoHideFullscreen = AutoHideFsToggle.IsOn;
            s.AutoPrivacyScreenShare = AutoPrivacyShareToggle.IsOn;
            s.AutoPrivacyWebcam = AutoPrivacyCamToggle.IsOn;
            s.KeepAwakeDuringFocus = KeepAwakeToggle.IsOn;
            s.StartWithWindows = StartWithWinToggle.IsOn;
        });
        _sound.Play(PilloraSound.Tick);
    }

    private void SaveVault_Click(object sender, RoutedEventArgs e)
    {
        _settings.Update(s => s.NotesVaultFolder = (NotesVaultBox.Text ?? "").Trim());
        _sound.Play(PilloraSound.Tick);
    }

    private async void AddIcs_Click(object sender, RoutedEventArgs e)
    {
        var url = (IcsUrlBox.Text ?? "").Trim();
        if (string.IsNullOrEmpty(url)) return;
        _settings.Update(s => { if (!s.CalendarIcsUrls.Contains(url)) s.CalendarIcsUrls.Add(url); });
        IcsUrlBox.Text = "";
        IcsCountText.Text = $"{_settings.Current.CalendarIcsUrls.Count} calendar feed(s) configured";
        _sound.Play(PilloraSound.Tick);
        if (_pillWindow is not null) await _pillWindow.Today.RefreshAllAsync();
    }

    private async void SyncToday_Click(object sender, RoutedEventArgs e)
    {
        _sound.Play(PilloraSound.Tick);
        if (_pillWindow is not null) await _pillWindow.Today.RefreshAllAsync();
    }

    private void ClearIcs_Click(object sender, RoutedEventArgs e)
    {
        _settings.Update(s => s.CalendarIcsUrls.Clear());
        IcsCountText.Text = "0 calendar feeds configured";
        _sound.Play(PilloraSound.Collapse);
    }

    private void StartWithWinToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool on = StartWithWinToggle.IsOn;
        _settings.Update(s => s.StartWithWindows = on);
        UpdateStartupStatusLabel(StartupHelper.IsEnabled());
        _sound.Play(PilloraSound.Tick);
    }

    private void UpdateStartupStatusLabel(bool enabled)
    {
        StartupStatusText.Text = enabled
            ? "Enabled in Windows Startup (launches on sign-in)"
            : "Starts PILLORA automatically when you sign in to Windows";
    }

    private void OpenStartupApps_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); } catch { }
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.GetDirectoryName(_settings.SettingsFilePath);
            if (!string.IsNullOrEmpty(dir)) Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch { }
    }

    private void PreviewExpand_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Expand);
    private void PreviewCollapse_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Collapse);
    private void PreviewTick_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Tick);
    private void PreviewFocusStart_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.FocusStart);
    private void PreviewFocusDone_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.FocusDone);
    private void PreviewPrivacy_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.PrivacyOn);
    private void PreviewLight_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.LivingLight);
    private void TestLivingLight_Click(object sender, RoutedEventArgs e) => _pillWindow?.FlashLivingLight();
    private void OpenTour_Click(object sender, RoutedEventArgs e) => (Application.Current as App)?.OpenTour();

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetToDefaults();
        LoadFromSettings();
        _sound.Preview(PilloraSound.Expand);
    }
}
