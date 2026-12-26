using System.Text.Json;

namespace Pillora.Core;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsDir;
    private readonly string _settingsPath;

    public PilloraSettings Current { get; private set; } = new();

    public event Action<PilloraSettings>? SettingsChanged;

    public SettingsService()
    {
        _settingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Pillora");
        _settingsPath = Path.Combine(_settingsDir, "settings.json");
        Load();
    }

    public string SettingsFilePath => _settingsPath;

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var parsed = JsonSerializer.Deserialize<PilloraSettings>(json, JsonOpts);
                if (parsed is not null)
                {
                    Current = parsed;
                    Clamp(Current);
                    Current.StartWithWindows = StartupHelper.IsEnabled();
                    return;
                }
            }
        }
        catch
        {
            // Fall back cleanly to defaults if JSON is malformed
        }

        Current = new PilloraSettings();
        Save(notify: false);
    }

    public void Update(Action<PilloraSettings> mutate)
    {
        mutate(Current);
        Clamp(Current);
        Save(notify: true);
    }

    public void ResetToDefaults()
    {
        Current = new PilloraSettings();
        Save(notify: true);
    }

    private void Save(bool notify)
    {
        try
        {
            Directory.CreateDirectory(_settingsDir);
            var json = JsonSerializer.Serialize(Current, JsonOpts);
            var tmp = _settingsPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _settingsPath, overwrite: true);
        }
        catch
        {
            // Ignore write errors on locked/read-only folders
        }

        try
        {
            StartupHelper.SetEnabled(Current.StartWithWindows);
        }
        catch
        {
            // Non-fatal
        }

        if (notify)
        {
            SettingsChanged?.Invoke(Current);
        }
    }

    private static void Clamp(PilloraSettings s)
    {
        s.SoundVolume = Math.Clamp(s.SoundVolume, 0.0, 1.0);
        s.FloatingTopGapPx = Math.Clamp(s.FloatingTopGapPx, 0.0, 28.0);
        s.DefaultFocusMinutes = Math.Clamp(s.DefaultFocusMinutes, 1, 180);
        s.MonitorIndex = Math.Max(0, s.MonitorIndex);
        s.SoundSyncIntensity = Math.Clamp(s.SoundSyncIntensity, 0.1, 1.0);
        s.SoundSyncSensitivity = Math.Clamp(s.SoundSyncSensitivity, 0.5, 2.5);
    }
}
