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

public sealed class PilloraSettings
{
    // Appearance & Theme
    public PillPersona Theme { get; set; } = PillPersona.PilloraPop;
    public AccentMode Accent { get; set; } = AccentMode.Adaptive;
    public DockPosition Position { get; set; } = DockPosition.Floating;
    public PillWidthMode WidthMode { get; set; } = PillWidthMode.Standard;
    public double FloatingTopGapPx { get; set; } = 8.0;
    public bool ReduceMotion { get; set; } = false;
    public bool LivingLightEnabled { get; set; } = true;
    public LivingLightEdge LivingLightEdge { get; set; } = LivingLightEdge.Both;
    public int MonitorIndex { get; set; } = 0; // 0 = primary

    // Sound Effects
    public bool SoundEnabled { get; set; } = true;
    public double SoundVolume { get; set; } = 0.55; // 0.0 to 1.0
    public bool SoundUiMorph { get; set; } = true;
    public bool SoundFocusChimes { get; set; } = true;
    public bool SoundPrivacy { get; set; } = true;
    public bool SoundHudBlips { get; set; } = false;

    // Behavior & Privacy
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

    public PilloraSettings Clone() => (PilloraSettings)MemberwiseClone();
}
