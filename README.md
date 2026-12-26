<div align="center">

<img src="./docs/assets/hero-banner.jpg" alt="PILLORA notch at the top of a Windows screen" width="100%" />

# PILLORA

**Everything, one little notch.**

A native Windows Dynamic Island built with **WinUI 3**, **.NET 9**, and **DirectComposition**. Inspired by [Veylit](https://www.tryveylit.com/) (`code-savan/veylit`), redesigned for Windows 10 and 11.

![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?style=flat-square&logo=windows)
![Stack](https://img.shields.io/badge/WinUI%203-.NET%209-512BD4?style=flat-square)
![Idle CPU](https://img.shields.io/badge/Idle%20CPU-~0.1%25-34D399?style=flat-square)
![Features](https://img.shields.io/badge/Features-15%20Built-FF6B57?style=flat-square)

</div>

---

I wanted a Windows notch that actually earns its spot at the top of the screen instead of just showing song titles. PILLORA stays quiet at around 0.1% CPU while idle, lets clicks pass straight through around it, and expands smoothly when you hover over it.

Inside, you get media controls, calendar countdowns, a file shelf, Wi-Fi QR drops, clipboard history with OCR, floating Markdown notes, AirPods battery levels, focus timers, undo for closed apps and trashed files, and real-time stereo edge lighting synced to whatever is playing.

## Three Styles

<p align="center">
  <img src="./docs/assets/pill-personas.jpg" alt="Glow Notch, Obsidian Notch, and Crystal Notch styles" width="100%" />
</p>

| Style | Look |
|---|---|
| **Obsidian Notch** *(Default)* | Pure matte black, flush at the very top edge (`y = 0`) with concave shoulders curving into the bezel |
| **Glow Notch** | Dark ink-glass notch with subtle accent glow pulled from album art (can also switch to floating mode) |
| **Crystal Notch** | Frosted translucent glass that works on both light and dark wallpapers |

## Living Light, Sound-Sync, and Drop

<p align="center">
  <img src="./docs/assets/living-light.jpg" alt="Living Light edge glow and wireless Pillora Drop" width="100%" />
</p>

- **Living Light** pulses a soft glow around your screen edges when you plug in power, wake your PC, open AirPods, or finish a focus timer. The overlay is created on demand and torn down after ~1.3 seconds, so it uses nothing while idle.
- **Sound-Sync Edge Lighting** *(opt-in)* reads live left and right audio levels straight from Windows CoreAudio (`IAudioMeterInformation`, no mic permissions needed). Two thin click-through side strips breathe with your music or games in `Album Art`, `Aurora`, `Sunset`, or `Neon` colors, and the notch waveform reacts to the actual beat.
- **Pillora Drop** shares files with phones or other PCs with no extra app required. It spins up a temporary local Wi-Fi link with a 128-bit random token and a scannable QR code (`QRCoder`), finds **LocalSend v2** devices on your network (`224.0.0.167:53317`), and hooks into built-in **Windows Nearby Sharing**.

## What's Included (15 Features)

| Inside the Notch | Companion Windows and System |
|---|---|
| **Now Playing + Dual Player:** WinRT GSMTC for Spotify, Chrome, Edge, VLC, and more. Shows album art, waveform, scrubber, output switcher, and a second row when two apps play audio. | **Clipboard History + OCR (`Ctrl+Alt+V`):** Listens via `WM_CLIPBOARDUPDATE` with zero polling, skips password manager formats, searches text inside copied screenshots using `Windows.Media.Ocr`, and supports Windows Hello lock. |
| **Today:** Paste any Google, Outlook, or iCloud `.ics` feed to get a countdown in the notch, one-click Join buttons (Meet, Zoom, Teams, Webex), and mirrored Windows toasts. | **Floating Notes (`Ctrl+Alt+N`):** Always-on-top Markdown scratchpad backed by a local folder (works well with Obsidian vaults), with pasted screenshot support and optional Windows Hello lock. |
| **Shelf:** Drag files onto the notch to tuck them away safely without moving the originals. Screenshots stay preserved even after the temp file disappears, and you can drag them right back out. | **Preferences (`Ctrl+Alt+,`):** Live theme, accent, width, hover-to-expand, monitor picker, **sound effects (on/off, 0 to 100% volume, preview buttons)**, Living Light, Sound-Sync, and privacy toggles. |
| **Pillora Drop:** Dragging a file opens a split Shelf / Drop pocket. Generate a Wi-Fi QR link, scan LocalSend peers, or open Windows Nearby Share. | **Built-in Sound Pack:** 10 short 44.1 kHz `.wav` cues generated with Python, played via WinMM `PlaySoundW` with in-memory volume scaling and ~2ms latency. |
| **Focus Timer (`Ctrl+Alt+F`):** 15, 25, or 50-minute presets, `+5m`, keep-awake support, live countdown in the notch, and gentle chimes. | **Privacy Shield (`Ctrl+Alt+P`):** Uses `WDA_EXCLUDEFROMCAPTURE` so PILLORA completely vanishes from Zoom, Teams, Discord, OBS, and Snipping Tool captures. |
| **Devices and AirPods:** Reads Bluetooth battery levels (`DEVPKEY_Bluetooth_Battery`) plus passive BLE `0x004C` ads for AirPods and Beats left, right, and case percentages. | **Living Light and Sound-Sync:** One-shot glow alerts for charging/wake/focus, plus optional real-time stereo L/R audio edge lighting. |
| **Undo / Recents (`Ctrl+Alt+Z`):** Reopen recently closed desktop apps and safely put back renamed, moved, or recycled personal files without overwriting anything. | **Welcome Tour:** Six-card walkthrough available anytime from `?`, the tray menu, Preferences, or `pillora://tour`. |
| **Spaces *(opt-in)*:** Lists open windows across virtual desktops (`IVirtualDesktopManager`) and switches left/right between desktops. | **System HUDs:** Popups for volume, external monitor brightness via DDC/CI (`dxva2.dll`), charging/battery, and Caps Lock. |

> **A quick note on the Lock Screen:** Windows runs the Lock Screen on an isolated Secure Desktop for security, so third-party apps cannot draw custom overlays there. Windows already shows native media controls on the lock screen, and PILLORA triggers a Living Light welcome glow when you wake back up.

## Shortcuts and Deep Links

| Shortcut | Action | Deep Link |
|---|---|---|
| `Ctrl + Alt + Space` | Expand or collapse notch | `pillora://expand` |
| `Ctrl + Alt + V` | Open Clipboard History (OCR) | `pillora://clipboard` |
| `Ctrl + Alt + N` | Open Floating Note | `pillora://note` |
| `Ctrl + Alt + Z` | Open Undo and Recents | `pillora://undo` |
| `Ctrl + Alt + F` | Start or pause Focus Timer | `pillora://focus` |
| `Ctrl + Alt + P` | Toggle Privacy Shield | `pillora://privacy` |
| `Ctrl + Alt + ,` | Open Preferences | `pillora://prefs` |

Other supported links: `pillora://today`, `pillora://shelf`, `pillora://drop?path=...`, `pillora://devices`, `pillora://light`, `pillora://soundlight`, and `pillora://tour`.

## Build and Run Locally

```powershell
# Optional: regenerate sound effects and app icon
python tools\generate_sfx.py
python tools\generate_icon.py

# Build (Debug)
dotnet build src\Pillora\Pillora.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64

# Publish a standalone Release build and create Desktop + Start Menu shortcuts
powershell -ExecutionPolicy Bypass -File tools\install-local.ps1
```

## Notes and Research

If you want to dig into how the features map between macOS (Veylit) and Windows, everything is in [`research/`](./research/):

1. **[01 - Veylit Deep Dive](./research/01-veylit-deep-dive.md):** breakdown of `code-savan/veylit` (v2.5.0)
2. **[02 - Windows Architecture and Parity](./research/02-windows-architecture-and-parity.md):** Windows 10/11 API mapping and real OS limits
3. **[03 - Competitive Landscape and Brand](./research/03-competitive-landscape-and-brand.md):** market notes, design goals, and original roadmap

---

<div align="center">
  <sub>Native for Windows 10 &amp; 11. No accounts, no ads, local-first.</sub>
</div>
