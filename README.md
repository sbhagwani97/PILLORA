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

- **Phase:** **All 3 Phases Built & Running (15/15 capabilities)** — Native WinUI 3 / C# / .NET 9 / Windows App SDK 1.8
- **Verified locally on Windows 11 26H2:** `0 Warning(s), 0 Error(s)`, **~0.1% idle CPU**, zero crash log, `pillora://` protocol registered.

## Complete Feature Suite

### Inside the Floating Pill (`PillWindow.xaml`)
- **Media (`MediaService.cs`)** — Official WinRT GSMTC multi-player (Spotify, Chrome, Edge, VLC), album art + dominant-color glow, live waveform, scrubber, transport controls, volume slider, and Dual Player row.
- **Today (`TodayService.cs`)** — `.ics` calendar feeds (Google / Outlook / iCloud / local files) with 30m compact-wing countdown, automatic Meet/Zoom/Teams/Webex 1-click Join links, and mirrored Windows toast alerts via `UserNotificationListener`.
- **Shelf (`ShelfService.cs`)** — Drag-and-drop holding tray (pill splits into **Shelf | Drop** pockets on drag-over), copies files locally (`%LOCALAPPDATA%\Pillora\Shelf\`) so screenshots never vanish, and supports **drag back out** to any app.
- **Drop (`DropService.cs`)** — Zero-install local Wi-Fi HTTP streaming server (`128-bit` token, disk streaming, 15m expiry) with **live scannable QR code** (`QRCoder`), **LocalSend v2** UDP multicast peer discovery (`224.0.0.167:53317`), and native **Windows Nearby Sharing** (`IDataTransferManagerInterop`).
- **Focus (`FocusService.cs`)** — `15 / 25 / 50m` presets, `+5m`, reset, live compact wing countdown, `SetThreadExecutionState` keep-awake, and warm chimes.
- **Devices (`DevicesService.cs`)** — Standard Bluetooth battery levels (`DEVPKEY_Bluetooth_Battery`) + passive **AirPods / Beats Left / Right / Case BLE proximity pairing decoder (`0x004C`)**.
- **Undo / Recents (`UndoService.cs`)** — Recently closed GUI apps, renamed/moved personal files (`FileSystemWatcher`), and Windows Recycle Bin `$I*`/`$R*` parser with safe non-overwriting **Put Back** (paused automatically during Privacy Shield).
- **Spaces (`DesktopsService.cs`, opt-in)** — `IVirtualDesktopManager` open window list across desktops + reliable `Prev` / `Next` desktop switching.
- **More / Controls (`AudioService.cs`, `BrightnessService.cs`)** — CoreAudio event-driven volume callback, `IPolicyConfig` output switcher, DDC/CI external monitor brightness (`dxva2.dll`), battery/charging, Caps Lock HUDs, quick launchers, and **Privacy Shield (`WDA_EXCLUDEFROMCAPTURE`)**.

### Companion Floating Windows & System Polish
- **Clipboard History Board (`ClipboardWindow.xaml`, `Ctrl+Alt+V`)** — Event-driven `AddClipboardFormatListener` (zero polling, skips password-manager concealed formats), Text / Links / Hex Colors / Files / Images, **on-device `Windows.Media.Ocr` image search**, pin/delete, **Windows Hello lock**, and paste-back via `SendInput(Ctrl+V)`.
- **Floating Markdown Notes (`NoteWindow.xaml`, `Ctrl+Alt+N`)** — Always-on-top mini note window synced to a local/Obsidian Markdown vault, screenshot paste, live char counter, and **Windows Hello lock**.
- **Living Light (`LivingLightService.cs`)** — On-demand click-through layered edge-glow pulse (charging, wake, AirPods connect, Focus done) destroyed after `1.28s` (`0%` idle).
- **Interactive Welcome Tour (`TourWindow.xaml`)** — 6-slide first-run tour accessible from the `?` pill button, tray menu, Preferences, or `pillora://tour`.
- **Preferences (`PreferencesWindow.xaml`, `Ctrl+Alt+,`)** — Fluent 2 Mica settings covering Theme (`Pillora Pop`, `Obsidian Dock`, `Crystal`), Accent (`Adaptive` / `Coral` / `Mint` / `Sky` / `Amber` / `Violet`), Floating vs. Top-Docked, top gap, width, monitor picker, **Sound Effects (Master On/Off, `0–100%` volume, per-category toggles, live preview buttons)**, Living Light edge side, `.ics` feeds, Notes/Obsidian vault folder, Windows Hello locks, AirPods BLE watcher, Undo, Spaces opt-in, `pillora://` protocol, Start with Windows, and Reduce Motion.
- **Sound Effects (`tools/generate_sfx.py`) & Icon (`tools/generate_icon.py`)** — 10 warm 44.1 kHz synthesized `.wav` cues played at ~2ms latency via WinMM `PlaySoundW` with in-memory PCM volume scaling + multi-size `pillora.ico`.
- **Lock Screen Note:** Windows isolates the Lock Screen on the Secure Desktop for anti-spoofing security, so custom floating overlays cannot draw there. Windows natively renders GSMTC media controls, and PILLORA flashes Living Light on wake.

## Global Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + Space` | Expand / collapse pill |
| `Ctrl + Alt + V` | Open Clipboard History Board (OCR) |
| `Ctrl + Alt + N` | Open Floating Markdown Note |
| `Ctrl + Alt + Z` | Open Undo & Recents tab |
| `Ctrl + Alt + F` | Start / pause Focus Timer |
| `Ctrl + Alt + P` | Toggle Privacy Shield (hide from screen share) |
| `Ctrl + Alt + ,` | Open Preferences |

## Deep-Link Protocol (`pillora://`)

`pillora://expand` · `pillora://focus` · `pillora://today` · `pillora://shelf` · `pillora://drop?path=...` · `pillora://undo` · `pillora://devices` · `pillora://clipboard` · `pillora://note` · `pillora://privacy` · `pillora://light` · `pillora://tour` · `pillora://prefs`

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

*(Note: With per-user .NET 9 SDK, set `$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"` and `$env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"`.)*
