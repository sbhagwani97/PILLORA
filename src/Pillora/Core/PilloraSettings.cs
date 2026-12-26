using System.Text.Json.Serialization;

namespace Pillora.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PillPersona
{
    PilloraPop,
    ObsidianDock,
    Crystal
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccentMode
{
    Adaptive,
    Coral,
    Mint,
    Sky,
    Amber,
    Violet
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DockPosition
{
    Floating,
    TopDocked
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PillWidthMode
{
    Standard,
    Compact
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LivingLightEdge
{
    Both,
    Left,
    Right
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoundSyncColorMode
{
    AlbumArt,
    Aurora,
    Sunset,
    Neon
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SoundSyncThickness
{
    Slim,
    Medium,
    Bold
}

public sealed class PilloraSettings
{
    // Appearance & Theme (Sculpted flush top-edge Notch by default!)
    public PillPersona Theme { get; set; } = PillPersona.ObsidianDock;
    public AccentMode Accent { get; set; } = AccentMode.Adaptive;
    public DockPosition Position { get; set; } = DockPosition.TopDocked;
    public PillWidthMode WidthMode { get; set; } = PillWidthMode.Standard;
    public double FloatingTopGapPx { get; set; } = 0.0;
    public bool ReduceMotion { get; set; } = false;
    public bool LivingLightEnabled { get; set; } = true;
    public LivingLightEdge LivingLightEdge { get; set; } = LivingLightEdge.Both;
    public bool SoundSyncLightEnabled { get; set; } = false;
    public SoundSyncColorMode SoundSyncColor { get; set; } = SoundSyncColorMode.AlbumArt;
    public SoundSyncThickness SoundSyncThickness { get; set; } = SoundSyncThickness.Medium;
    public double SoundSyncIntensity { get; set; } = 0.72; // 0.1..1.0
    public double SoundSyncSensitivity { get; set; } = 1.45; // 0.5..2.5
    public int MonitorIndex { get; set; } = 0; // 0 = primary

    // Sound Effects
    public bool SoundEnabled { get; set; } = true;
    public double SoundVolume { get; set; } = 0.55; // 0.0 to 1.0
    public bool SoundUiMorph { get; set; } = true;
    public bool SoundFocusChimes { get; set; } = true;
    public bool SoundPrivacy { get; set; } = true;
    public bool SoundHudBlips { get; set; } = false;

    // Behavior & Privacy
    public bool HoverToExpand { get; set; } = true;
    public bool AutoHideFullscreen { get; set; } = true;
    public bool AutoPrivacyScreenShare { get; set; } = true;
    public bool AutoPrivacyWebcam { get; set; } = false;
    public bool KeepAwakeDuringFocus { get; set; } = true;
    public bool ShowMediaArtworkGlow { get; set; } = true;
    public bool ShowDualPlayer { get; set; } = true;
    public bool ShowHudPopups { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    // Focus Defaults
    public int DefaultFocusMinutes { get; set; } = 25;
    public string PinnedFocusTask { get; set; } = "Deep work";

    // Phase 2: Clipboard, Notes, Devices, Today
    public bool ClipboardEnabled { get; set; } = true;
    public int ClipboardRetentionDays { get; set; } = 7; // 1 or 7
    public bool ClipboardOcrEnabled { get; set; } = true;
    public bool ClipboardRequireHello { get; set; } = false;
    public bool NotesRequireHello { get; set; } = false;
    public string NotesVaultFolder { get; set; } = ""; // empty = %APPDATA%\Pillora\Notes
    public bool BluetoothBleWatcherEnabled { get; set; } = true;
    public List<string> CalendarIcsUrls { get; set; } = new();
    public bool MirrorNotifications { get; set; } = true;

    // Phase 3: Drop, Undo, Virtual Desktops, Tour, Protocol
    public bool DropEnableLocalSend { get; set; } = true;
    public bool UndoEnabled { get; set; } = true;
    public int UndoRetentionDays { get; set; } = 1; // 1 or 7
    public bool DesktopsTabEnabled { get; set; } = true;
    public bool RegisterUrlProtocol { get; set; } = true;
    public bool HasCompletedTour { get; set; } = false;

    public PilloraSettings Clone()
    {
        var c = (PilloraSettings)MemberwiseClone();
        c.CalendarIcsUrls = new List<string>(CalendarIcsUrls);
        return c;
    }
}
