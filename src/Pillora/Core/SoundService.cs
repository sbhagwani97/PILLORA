using System.Buffers.Binary;

namespace Pillora.Core;

public enum PilloraSound
{
    Tick,
    Expand,
    Collapse,
    HudBump,
    FocusStart,
    FocusDone,
    PrivacyOn,
    PrivacyOff,
    DropReady,
    LivingLight
}

/// <summary>
/// Ultra-low-latency in-memory WAV cue player with live 0–100% volume scaling.
/// Uses WinMM PlaySoundW(SND_MEMORY | SND_ASYNC | SND_NODEFAULT) — zero COM threads, ~2ms latency.
/// </summary>
public sealed class SoundService
{
    private readonly SettingsService _settings;
    private readonly Dictionary<PilloraSound, byte[]> _rawWavs = new();
    private readonly Dictionary<PilloraSound, byte[]> _scaledCache = new();
    private double _cachedVolume = -1.0;

    private static readonly (PilloraSound Key, string File)[] Map =
    [
        (PilloraSound.Tick, "pill_tick.wav"),
        (PilloraSound.Expand, "pill_expand.wav"),
        (PilloraSound.Collapse, "pill_collapse.wav"),
        (PilloraSound.HudBump, "hud_bump.wav"),
        (PilloraSound.FocusStart, "focus_start.wav"),
        (PilloraSound.FocusDone, "focus_done.wav"),
        (PilloraSound.PrivacyOn, "privacy_on.wav"),
        (PilloraSound.PrivacyOff, "privacy_off.wav"),
        (PilloraSound.DropReady, "drop_ready.wav"),
        (PilloraSound.LivingLight, "living_light.wav"),
    ];

    public SoundService(SettingsService settings)
    {
        _settings = settings;
        var baseDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds");
        foreach (var (key, file) in Map)
        {
            var path = Path.Combine(baseDir, file);
            if (File.Exists(path))
            {
                try { _rawWavs[key] = File.ReadAllBytes(path); } catch { }
            }
        }
    }

    public void Play(PilloraSound sound, bool ignoreCategoryToggle = false)
    {
        var s = _settings.Current;
        if (!ignoreCategoryToggle && !s.SoundEnabled) return;
        if (s.SoundVolume <= 0.001) return;

        if (!ignoreCategoryToggle)
        {
            var allowed = sound switch
            {
                PilloraSound.Tick or PilloraSound.Expand or PilloraSound.Collapse or PilloraSound.DropReady => s.SoundUiMorph,
                PilloraSound.FocusStart or PilloraSound.FocusDone => s.SoundFocusChimes,
                PilloraSound.PrivacyOn or PilloraSound.PrivacyOff => s.SoundPrivacy,
                PilloraSound.HudBump => s.SoundHudBlips,
                PilloraSound.LivingLight => s.SoundUiMorph,
                _ => true
            };
            if (!allowed) return;
        }

        PlayInternal(sound, s.SoundVolume);
    }

    public void Preview(PilloraSound sound) => PlayInternal(sound, Math.Max(0.15, _settings.Current.SoundVolume));

    private void PlayInternal(PilloraSound sound, double volume)
    {
        if (!_rawWavs.TryGetValue(sound, out var raw)) return;

        if (Math.Abs(_cachedVolume - volume) > 0.005)
        {
            _scaledCache.Clear();
            _cachedVolume = volume;
        }

        if (!_scaledCache.TryGetValue(sound, out var buf))
        {
            buf = ScaleWav16BitPcm(raw, volume);
            _scaledCache[sound] = buf;
        }

        try
        {
            NativeMethods.PlaySoundW(
                buf,
                IntPtr.Zero,
                NativeMethods.SND_MEMORY | NativeMethods.SND_ASYNC | NativeMethods.SND_NODEFAULT);
        }
        catch
        {
            // Never crash on missing audio endpoint
        }
    }

    private static byte[] ScaleWav16BitPcm(byte[] raw, double volume)
    {
        if (raw.Length < 44) return raw;
        var copy = (byte[])raw.Clone();
        // Locate 'data' chunk
        int pos = 12;
        while (pos + 8 <= copy.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(copy, pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(copy.AsSpan(pos + 4, 4));
            if (id == "data")
            {
                int start = pos + 8;
                int end = Math.Min(copy.Length, start + size);
                for (int i = start; i + 1 < end; i += 2)
                {
                    short sample = BinaryPrimitives.ReadInt16LittleEndian(copy.AsSpan(i, 2));
                    int scaled = (int)Math.Clamp(Math.Round(sample * volume), short.MinValue, short.MaxValue);
                    BinaryPrimitives.WriteInt16LittleEndian(copy.AsSpan(i, 2), (short)scaled);
                }
                break;
            }
            pos += 8 + size + (size & 1);
        }
        return copy;
    }
}
