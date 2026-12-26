using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pillora.Core;
using Windows.Graphics;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class PreferencesWindow : Window
{
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly PillWindow? _pillWindow;
    private bool _loading = true;

    public PreferencesWindow(SettingsService settings, SoundService sound, PillWindow? pillWindow)
    {
        InitializeComponent();
        _settings = settings;
        _sound = sound;
        _pillWindow = pillWindow;

        var hwnd = WindowNative.GetWindowHandle(this);
        var winId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWin = AppWindow.GetFromWindowId(winId);
        appWin.Resize(new SizeInt32(720, 760));

        var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(icoPath)) appWin.SetIcon(icoPath);

        PopulateMonitors();
        LoadFromSettings();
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
                MonitorCombo.Items.Add(new ComboBoxItem
                {
                    Content = primary ? $"Primary ({w}×{h})" : $"Display {idx + 1} ({w}×{h})",
                    Tag = idx
                });
                idx++;
            }
            return true;
        }, IntPtr.Zero);

        if (MonitorCombo.Items.Count == 0)
        {
            MonitorCombo.Items.Add(new ComboBoxItem { Content = "Primary", Tag = 0 });
        }
    }

    private void LoadFromSettings()
    {
        _loading = true;
        var s = _settings.Current;

        SelectByTag(ThemeCombo, s.Theme.ToString());
        SelectByTag(AccentCombo, s.Accent.ToString());
        SelectByTag(PositionCombo, s.Position.ToString());
        SelectByTag(WidthCombo, s.WidthMode.ToString());
        SelectByTag(LivingLightEdgeCombo, s.LivingLightEdge.ToString());
        MonitorCombo.SelectedIndex = Math.Clamp(s.MonitorIndex, 0, Math.Max(0, MonitorCombo.Items.Count - 1));

        TopGapSlider.Value = s.FloatingTopGapPx;
        TopGapLabel.Text = $"{(int)s.FloatingTopGapPx} px below top edge";

        ArtworkGlowToggle.IsOn = s.ShowMediaArtworkGlow;
        ReduceMotionToggle.IsOn = s.ReduceMotion;

        SoundMasterToggle.IsOn = s.SoundEnabled;
        SoundVolumeSlider.Value = Math.Round(s.SoundVolume * 100.0);
        SoundVolumeLabel.Text = $"{(int)Math.Round(s.SoundVolume * 100.0)}%";
        SoundMorphToggle.IsOn = s.SoundUiMorph;
        SoundFocusToggle.IsOn = s.SoundFocusChimes;
        SoundPrivacyToggle.IsOn = s.SoundPrivacy;
        SoundHudToggle.IsOn = s.SoundHudBlips;

        LivingLightToggle.IsOn = s.LivingLightEnabled;

        DualPlayerToggle.IsOn = s.ShowDualPlayer;
        HudPopupToggle.IsOn = s.ShowHudPopups;
        AutoHideFsToggle.IsOn = s.AutoHideFullscreen;
        AutoPrivacyShareToggle.IsOn = s.AutoPrivacyScreenShare;
        AutoPrivacyCamToggle.IsOn = s.AutoPrivacyWebcam;
        KeepAwakeToggle.IsOn = s.KeepAwakeDuringFocus;
        StartWithWinToggle.IsOn = s.StartWithWindows;

        SettingsPathText.Text = _settings.SettingsFilePath;
        _loading = false;
    }

    private static void SelectByTag(ComboBox cb, string tag)
    {
        for (int i = 0; i < cb.Items.Count; i++)
        {
            if (cb.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tag)
            {
                cb.SelectedIndex = i;
                return;
            }
        }
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<PillPersona>(item.Tag?.ToString(), out var persona))
        {
            _settings.Update(s => s.Theme = persona);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void AccentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AccentCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<AccentMode>(item.Tag?.ToString(), out var accent))
        {
            _settings.Update(s => s.Accent = accent);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void PositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PositionCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<DockPosition>(item.Tag?.ToString(), out var pos))
        {
            _settings.Update(s => s.Position = pos);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void WidthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || WidthCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<PillWidthMode>(item.Tag?.ToString(), out var wm))
        {
            _settings.Update(s => s.WidthMode = wm);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void LivingLightEdgeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LivingLightEdgeCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<LivingLightEdge>(item.Tag?.ToString(), out var edge))
        {
            _settings.Update(s => s.LivingLightEdge = edge);
            _sound.Play(PilloraSound.Tick);
        }
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorCombo.SelectedIndex < 0) return;
        _settings.Update(s => s.MonitorIndex = MonitorCombo.SelectedIndex);
    }

    private void TopGapSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        int px = (int)Math.Round(e.NewValue);
        TopGapLabel.Text = $"{px} px below top edge";
        _settings.Update(s => s.FloatingTopGapPx = px);
    }

    private void SoundMasterToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool on = SoundMasterToggle.IsOn;
        _settings.Update(s => s.SoundEnabled = on);
        if (on) _sound.Preview(PilloraSound.Expand);
    }

    private void SoundVolumeSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        int pct = (int)Math.Round(e.NewValue);
        SoundVolumeLabel.Text = $"{pct}%";
        _settings.Update(s => s.SoundVolume = pct / 100.0);
    }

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
            s.LivingLightEnabled = LivingLightToggle.IsOn;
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

    private void PreviewExpand_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Expand);
    private void PreviewCollapse_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Collapse);
    private void PreviewTick_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.Tick);
    private void PreviewFocusStart_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.FocusStart);
    private void PreviewFocusDone_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.FocusDone);
    private void PreviewPrivacy_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.PrivacyOn);
    private void PreviewLight_Click(object sender, RoutedEventArgs e) => _sound.Preview(PilloraSound.LivingLight);
    private void TestLivingLight_Click(object sender, RoutedEventArgs e) => _pillWindow?.FlashLivingLight();

    private void ResetDefaults_Click(object sender, RoutedEventArgs e)
    {
        _settings.ResetToDefaults();
        LoadFromSettings();
        _sound.Preview(PilloraSound.Expand);
    }
}
