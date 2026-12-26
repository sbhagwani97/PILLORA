using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Pillora.Core;

namespace Pillora.Services;

/// <summary>
/// Manages Privacy Shield:
/// - Applies WDA_EXCLUDEFROMCAPTURE so Pillora vanishes from Zoom/Teams/Discord/OBS/Snipping Tool.
/// - Optionally auto-engages when webcam is active or screen-sharing apps are running.
/// - Manual toggle always overrides auto-detection.
/// </summary>
public sealed class PrivacyService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private readonly DispatcherQueueTimer _pollTimer;
    private readonly List<IntPtr> _protectedWindows = new();

    private bool _manualOverride;
    private bool _manualValue;
    public bool IsShieldActive { get; private set; }
    public string Reason { get; private set; } = "";

    public event Action<bool, string>? ShieldChanged;

    private static readonly string[] ScreenShareHints = ["obs64", "obs32", "zoom", "teams", "ms-teams"];

    public PrivacyService(DispatcherQueue dispatcher, SettingsService settings, SoundService sound)
    {
        _settings = settings;
        _sound = sound;
        _pollTimer = dispatcher.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromSeconds(4);
        _pollTimer.Tick += (_, _) => EvaluateAuto();
        _pollTimer.Start();
    }

    public void RegisterWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && !_protectedWindows.Contains(hwnd))
        {
            _protectedWindows.Add(hwnd);
            ApplyAffinity(hwnd, IsShieldActive);
        }
    }

    public void UnregisterWindow(IntPtr hwnd) => _protectedWindows.Remove(hwnd);

    public void ToggleManual()
    {
        bool next = !IsShieldActive;
        _manualOverride = true;
        _manualValue = next;
        SetShield(next, next ? "Manual shield" : "");
    }

    public void ClearManualOverride()
    {
        _manualOverride = false;
        EvaluateAuto();
    }

    public void EvaluateAuto()
    {
        if (_manualOverride)
        {
            // Keep user's explicit override
            return;
        }

        var s = _settings.Current;
        string detected = "";

        if (s.AutoPrivacyWebcam && IsWebcamInUse())
        {
            detected = "Webcam active";
        }
        else if (s.AutoPrivacyScreenShare && IsScreenShareAppRunning(out var app))
        {
            detected = $"{app} running";
        }

        bool shouldShield = !string.IsNullOrEmpty(detected);
        if (shouldShield != IsShieldActive || detected != Reason)
        {
            SetShield(shouldShield, detected, playSound: shouldShield != IsShieldActive);
        }
    }

    private void SetShield(bool active, string reason, bool playSound = true)
    {
        IsShieldActive = active;
        Reason = reason;
        foreach (var hwnd in _protectedWindows)
        {
            ApplyAffinity(hwnd, active);
        }
        if (playSound)
        {
            _sound.Play(active ? PilloraSound.PrivacyOn : PilloraSound.PrivacyOff);
        }
        ShieldChanged?.Invoke(active, reason);
    }

    private static void ApplyAffinity(IntPtr hwnd, bool excludeFromCapture)
    {
        try
        {
            NativeMethods.SetWindowDisplayAffinity(
                hwnd,
                excludeFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
        }
        catch { }
    }

    private static bool IsWebcamInUse()
    {
        try
        {
            const string camPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam";
            using var root = Registry.CurrentUser.OpenSubKey(camPath);
            if (root is null) return false;
            return CheckWebcamSubKeys(root);
        }
        catch { return false; }
    }

    private static bool CheckWebcamSubKeys(RegistryKey key)
    {
        foreach (var name in key.GetSubKeyNames())
        {
            using var sub = key.OpenSubKey(name);
            if (sub is null) continue;
            if (name == "NonPackaged")
            {
                if (CheckWebcamSubKeys(sub)) return true;
                continue;
            }
            var stopVal = sub.GetValue("LastUsedTimeStop");
            if (stopVal is long l && l == 0)
            {
                var startVal = sub.GetValue("LastUsedTimeStart");
                if (startVal is long st && st > 0) return true;
            }
        }
        return false;
    }

    private static bool IsScreenShareAppRunning(out string appName)
    {
        appName = "";
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                var name = p.ProcessName.ToLowerInvariant();
                if (ScreenShareHints.Any(h => name == h))
                {
                    // Only flag OBS when actually open; Zoom/Teams are very common background apps
                    if (name.StartsWith("obs"))
                    {
                        appName = "OBS Studio";
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    public void Dispose() => _pollTimer.Stop();
}
