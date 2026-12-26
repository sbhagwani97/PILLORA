# PILLORA

> **Everything, one little pill.**

**PILLORA** is a native Windows Dynamic Island / floating desktop pill inspired by [Veylit](https://www.tryveylit.com/) (`code-savan/veylit`), reimagined with a **playful consumer-tech identity** and built natively for Windows 10 & 11.

Music, meetings, clipboard history, floating notes, undo for mistakes, peripheral battery rings, focus sessions, a file shelf, ambient edge lighting, and zero-install cross-device file drops — all living inside one playful, spring-animated pill at the top of your screen at ~0% idle CPU.

---

## Research & Strategy Index

All foundational research is organized under [`research/`](./research/):

1. **[01 — Veylit Deep Dive](./research/01-veylit-deep-dive.md)**
   Complete source-verified breakdown of `tryveylit.com` and `code-savan/veylit` (v2.5.0): every feature, exact spring-physics design system, how it achieves ~0.1–0.6% idle CPU, Drop wire protocols (MS-CDP & Google Quick Share), privacy model, distribution, and honest technical caveats.
2. **[02 — Windows Architecture & Feature Parity Blueprint](./research/02-windows-architecture-and-parity.md)**
   1-to-1 macOS → Windows 10/11 API translation for all 15 features, tech-stack comparison (WinUI 3 / C# vs. Rust + DirectComposition vs. Tauri v2 vs. WPF), Windows-native advantages over macOS, honest OS constraints (e.g., Winlogon Secure Desktop lock screen), and Windows packaging/signing/auto-update strategy.
3. **[03 — Competitive Landscape, Brand Identity & Roadmap](./research/03-competitive-landscape-and-brand.md)**
   Competitive analysis across macOS notch apps and Windows Dynamic Island apps, **PILLORA**'s playful consumer-tech design pillars, and a pragmatic phased roadmap from MVP to full Veylit parity and beyond.

## Session Continuity

- **[SESSION_HANDOFF.md](./SESSION_HANDOFF.md)** — Context handoff from the initial research session to continue seamlessly inside the `PILLORA` Antigravity project.

---

## Project Status

- **Phase:** **Phase 1 MVP Built & Running** (Native WinUI 3 / C# / .NET 9 / Windows App SDK 1.8)
- **Verified locally on Windows 11 26H2:** `0 Warning(s), 0 Error(s)`, **~0.03% idle CPU**, zero crash log.

## What's Built So Far

- **Core Floating Pill (`src/Pillora/UI/PillWindow.xaml`)** — Fixed `780 × 360` DIP transparent borderless overlay (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST`), dynamic click-through outside the pill rect, full-screen auto-hide (`SHQueryUserNotificationState`), DPI/multi-monitor re-anchoring, GPU Composition spring animations, and pure Win32 System Tray icon.
- **Now Playing + Dual Player (`MediaService.cs`)** — Official WinRT GSMTC integration for Spotify, Chrome, Edge, VLC, etc., with album art, dominant-color rim glow, animated waveform, scrubber, transport controls, and secondary player row.
- **System Audio & HUDs (`AudioService.cs`, `BrightnessService.cs`)** — CoreAudio event-driven volume callback, `IPolicyConfig` output switcher, DDC/CI external monitor brightness (`dxva2.dll`), battery/charging, and Caps Lock HUD popups.
- **Focus Timer (`FocusService.cs`)** — 15 / 25 / 50-minute presets, `+5m`, reset, live compact wing countdown, `SetThreadExecutionState` keep-awake, and playful chimes.
- **Privacy Shield (`PrivacyService.cs`)** — `WDA_EXCLUDEFROMCAPTURE` hides PILLORA from Zoom, Teams, Discord, OBS, and Snipping Tool (auto-detects OBS/webcam or toggle manually with `Ctrl+Alt+P`).
- **Living Light (`LivingLightService.cs`)** — On-demand click-through layered edge-glow pulse (charging, wake, Focus completion, manual flash) destroyed immediately after `1.28s` (`0%` idle).
- **Preferences Window (`src/Pillora/UI/PreferencesWindow.xaml`)** — Fluent 2 Mica settings window with live updates saved to `%APPDATA%\Pillora\settings.json`:
  - **Theme & Appearance:** `Pillora Pop` / `Obsidian Dock` / `Crystal`, accent mode (`Adaptive` / `Coral` / `Mint` / `Sky` / `Amber` / `Violet`), Floating vs. Top-Docked, Standard vs. Compact width, top gap, monitor picker, ambient glow, reduce motion.
  - **Sound Effects:** Master On/Off, live `0–100%` volume slider, per-category toggles (`UI Morph`, `Focus Chimes`, `Privacy Shield`, `HUD Blips`), and one-click preview buttons for every cue.
  - **Living Light, Behavior & Privacy, Start with Windows, Global Shortcuts.**
- **Synthesized Sound Pack (`tools/generate_sfx.py` → `src/Pillora/Assets/Sounds/*.wav`)** — 10 warm tactile 44.1 kHz WAV cues (pure Python stdlib generator) played at ~2ms latency via WinMM `PlaySoundW` with in-memory PCM volume scaling.
- **Brand Icon (`tools/generate_icon.py` → `src/Pillora/Assets/pillora.ico`)** — Multi-size capsule icon (`16×16`–`256×256`).

## Global Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + Space` | Expand / collapse pill |
| `Ctrl + Alt + F` | Start / pause Focus Timer |
| `Ctrl + Alt + P` | Toggle Privacy Shield (hide from screen share) |
| `Ctrl + Alt + ,` | Open Preferences |

## Build & Run (CLI)

```powershell
# Regenerate sound effects & icon (optional)
python tools\generate_sfx.py
python tools\generate_icon.py

# Build
dotnet build src\Pillora\Pillora.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64

# Run
.\src\Pillora\bin\x64\Debug\net9.0-windows10.0.19041.0\win-x64\Pillora.exe
```

*(Note: If the .NET 9 SDK was installed per-user, set `$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"` and `$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"`.)*
