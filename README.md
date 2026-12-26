<div align="center">

<img src="./docs/assets/hero-banner.jpg" alt="PILLORA — Everything, one little pill." width="100%" />

# PILLORA

**Everything, one little pill.**

A native Windows Dynamic Island built with **WinUI 3**, **.NET 9**, and **DirectComposition** — inspired by [Veylit](https://www.tryveylit.com/) (`code-savan/veylit`) and reimagined for Windows 10 & 11.

![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=flat-square&logo=windows)
![Stack](https://img.shields.io/badge/WinUI%203-.NET%209-512BD4?style=flat-square)
![Status](https://img.shields.io/badge/Idle%20CPU-~0.1%25-34D399?style=flat-square)
![Features](https://img.shields.io/badge/Capabilities-15%20Built-FF6B57?style=flat-square)

</div>

---

Music, meetings, clipboard history with OCR, floating Markdown notes, undo for mistakes, AirPods battery rings, focus sessions, a magnetic file shelf, ambient edge lighting, and zero-install cross-device file drops — all living inside one tactile, spring-animated pill at the top of your screen.

## Three Notch Styles

<p align="center">
  <img src="./docs/assets/pill-personas.jpg" alt="Glow Notch, Obsidian Notch, and Crystal Notch styles" width="100%" />
</p>

| Style | Look |
|---|---|
| **Obsidian Notch** *(Default)* | Pure matte black, flush at `y = 0` with concave top shoulder flares — zero gap, sculpted hardware cutout |
| **Glow Notch** | Deep ink-glass notch with adaptive album-art rim glow (switchable to Floating Pill mode anytime) |
| **Crystal Notch** | Translucent frosted capsule that adapts cleanly to light and dark wallpapers |

## Living Light & Zero-Install Drop

<p align="center">
  <img src="./docs/assets/living-light.jpg" alt="Living Light edge glow and wireless Pillora Drop" width="100%" />
</p>

- **Living Light** renders an on-demand, click-through edge-glow overlay on charging, wake, AirPods connect, or Focus completion — destroyed right after `1.28s` (**0% idle cost**).
- **Sound-Sync Edge Lighting** *(opt-in)* reads real-time **stereo L/R** audio peaks via CoreAudio `IAudioMeterInformation` (zero mic permissions!) to pulse slim click-through side strips synced to your music/games (`Album Art`, `Aurora`, `Sunset`, `Neon`) and drives real beat-reactive waveform bars inside the notch.
- **Pillora Drop** streams staged files over local Wi-Fi with a `128-bit` token and **scannable QR code** (`QRCoder`), discovers **LocalSend v2** peers (`224.0.0.167:53317`), and integrates with native **Windows Nearby Sharing**.

## Capabilities (15 / 15)

| Inside the Pill | Companion Windows & System |
|---|---|
| **Now Playing + Dual Player** — WinRT GSMTC (Spotify, Chrome, Edge, VLC), album art glow, waveform, scrubber & output switcher | **Clipboard History + OCR** (`Ctrl+Alt+V`) — event-driven `WM_CLIPBOARDUPDATE`, skips password managers, on-device `Windows.Media.Ocr`, Windows Hello lock |
| **Today** — `.ics` calendar feeds (Google / Outlook / iCloud), 30m countdown, Meet/Zoom/Teams/Webex Join & mirrored toasts | **Floating Notes** (`Ctrl+Alt+N`) — always-on-top Markdown scratchpad synced to a local or Obsidian folder, pasted images & Windows Hello lock |
| **Magnetic Shelf** — drag files onto the pill to hold a safe copy & drag back out to any app | **Preferences** (`Ctrl+Alt+,`) — live theme, accent, size, monitor, **sound effects (on/off, 0–100% volume, preview cues)** & privacy controls |
| **Pillora Drop** — drag-to-split pocket, Wi-Fi QR link, LocalSend v2 discovery & Nearby Share | **Synthesized SFX Pack** — 10 warm tactile 44.1 kHz `.wav` cues played at ~2ms latency via WinMM `PlaySoundW` with in-memory volume scaling |
| **Focus Timer** (`Ctrl+Alt+F`) — `15 / 25 / 50m` presets, `+5m`, keep-awake & gentle chimes | **Auto-Privacy Shield** (`Ctrl+Alt+P`) — `WDA_EXCLUDEFROMCAPTURE` hides PILLORA from Zoom, Teams, Discord, OBS & Snipping Tool |
| **Devices & AirPods Rings** — `DEVPKEY_Bluetooth_Battery` + passive BLE `0x004C` L/R/Case decoder | **Living Light** — on-demand click-through edge shader pulse on power, wake, Focus & earbuds |
| **Undo / Recents** (`Ctrl+Alt+Z`) — reopen closed apps & safely Put Back moved/trashed files | **Welcome Tour** — 6-slide interactive onboarding accessible from `?`, tray menu, or `pillora://tour` |
| **Spaces** *(opt-in)* — `IVirtualDesktopManager` window list & desktop switching | **System HUDs** — Volume, DDC/CI external monitor brightness (`dxva2.dll`), battery & Caps Lock |

> **Honest Lock Screen Note:** Windows isolates the Lock Screen on the Secure Desktop for anti-spoofing security, so custom overlays cannot draw there. Windows natively shows GSMTC media controls on the Lock Screen, and PILLORA welcomes you back with a Living Light pulse on wake.

## Global Shortcuts & Deep Links

| Shortcut | Action | Deep Link |
|---|---|---|
| `Ctrl + Alt + Space` | Expand / collapse pill | `pillora://expand` |
| `Ctrl + Alt + V` | Open Clipboard History (OCR) | `pillora://clipboard` |
| `Ctrl + Alt + N` | Open Floating Note | `pillora://note` |
| `Ctrl + Alt + Z` | Open Undo & Recents | `pillora://undo` |
| `Ctrl + Alt + F` | Start / pause Focus Timer | `pillora://focus` |
| `Ctrl + Alt + P` | Toggle Privacy Shield | `pillora://privacy` |
| `Ctrl + Alt + ,` | Open Preferences | `pillora://prefs` |

Also supports: `pillora://today`, `pillora://shelf`, `pillora://drop?path=...`, `pillora://devices`, `pillora://light`, `pillora://soundlight`, and `pillora://tour`.

## Build & Install Locally

```powershell
# Optional: regenerate synthesized sound effects & multi-res pill icon
python tools\generate_sfx.py
python tools\generate_icon.py

# Build & run (Debug)
dotnet build src\Pillora\Pillora.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64

# Or publish a standalone Release build with Desktop & Start Menu shortcuts
powershell -ExecutionPolicy Bypass -File tools\install-local.ps1
```

## Research & Architecture Notes

Foundational design research lives under [`research/`](./research/):

1. **[01 — Veylit Deep Dive](./research/01-veylit-deep-dive.md)** — source-verified teardown of `code-savan/veylit` (v2.5.0)
2. **[02 — Windows Architecture & Parity](./research/02-windows-architecture-and-parity.md)** — macOS → Windows 10/11 API mapping & honest OS boundaries
3. **[03 — Competitive Landscape & Brand](./research/03-competitive-landscape-and-brand.md)** — positioning, visual pillars & phased roadmap

---

<div align="center">
  <sub>Built natively for Windows 10 &amp; 11 · Zero accounts · Zero ads · Local-first</sub>
</div>
