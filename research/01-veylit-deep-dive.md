# 01 — Veylit Deep Dive (`tryveylit.com` & `code-savan/veylit`)

*Research date: December 26, 2026 — verified directly against [tryveylit.com](https://www.tryveylit.com/) and the public MIT repository [`code-savan/veylit`](https://github.com/code-savan/veylit) (v2.5.0, released Dec 25, 2026).*

---

## 1. Executive Summary

| Dimension | Fact |
|---|---|
| **Product** | **Veylit** — Free, open-source Dynamic Island for macOS |
| **Website** | `https://www.tryveylit.com/` |
| **Repository** | `https://github.com/code-savan/veylit` (106 stars, 23 forks as of Dec 26, 2026) |
| **Author** | Oseji Marvellous / Code Savan (`@iamcodesavan`) |
| **License** | MIT (with vendored `mediaremote-adapter` under BSD-3-Clause; SkyLight ABI reference from `Lakr233/SkyLightWindow` under MIT) |
| **Latest Version** | `v2.5.0` (Dec 25, 2026 — rapid shipping cadence: v2.2 Dec 2 → v2.3 Dec 11 → v2.4 Dec 22 → v2.5 Dec 25) |
| **Tech Stack** | Pure native Swift + SwiftUI + AppKit + Metal + Core Animation (49 `.swift` files, ~820 KB total source, compiled directly with `swiftc` — no Xcode project) |
| **Binary Footprint** | ~6 MB universal DMG (Apple Silicon + Intel, macOS 14 Sonoma+) |
| **Idle Performance** | **0.1–0.6% CPU** idle while media is playing (down from 7–11% in v1.3) |
| **Business Model** | $0 free forever, no account, no ads; optional community donations (Selar tip jar targeting $300 for 3 years of Apple Developer notarization at $99/yr) |
| **Core Narrative** | *"The notch, brought to life."* / *"Apple built an island. Nobody moved in."* |

---

## 2. Complete Feature Inventory (v2.5.0)

Veylit is not just a music widget—it is an **ambient desktop command center** organized around three core display states (**Compact → Peek → Expanded**) plus three standalone floating companions (**Clipboard Board**, **Floating Note**, **Living Light**).

### A. Inside the Island (Tabs & Compact Wings)

1. **Now Playing + Dual Player (`MediaModel`, `SecondPlayer`, `AudioOutputs`, `Audio`)**
   - Album artwork with **source app icon badge** (Spotify, Apple Music, Chrome, Safari, VLC, etc.).
   - Artwork-color extraction powering a tinted ambient glow and **live animated waveform**.
   - Hover-thickening capsule scrubber (`4pt → 7pt` height) and volume slider with 1:1 pointer tracking.
   - Control Center–style audio output device picker.
   - Two-finger horizontal swipe with rubber-band feedback (`nudge`) to skip tracks.
   - **Multi-player support (v2.5):** When Spotify and a browser are both active, each gets its own row.
   - Smart heuristic (`artworkIsIcon`): detects when browsers pass their own app logo instead of real media art.

2. **Today (`CalendarModel`, `LiveCenter`, `IPhoneActivities`)**
   - Reads all macOS calendars (including Google Calendar via Internet Accounts).
   - Shows countdown in compact wing once a meeting is within **30 minutes** (`minutesAway`).
   - Parses meeting URLs for one-click **Join** buttons (Zoom, Google Meet, Microsoft Teams, Webex).
   - Consolidates alarms, latest alerts, and mirrored **iPhone Live Activities** (rides, deliveries, sports scores) read via Accessibility.
   - Supports external triggers via URL scheme: `veylit://notify?title=...&body=...` and `veylit://activity?id=...&app=...&title=...&detail=...&progress=0.5`.

3. **Drop — Zero-Install Cross-Platform File Sending (`DropEngine`, `DropNearShare`, `DropQuickShare`, `DropBluetooth`, `DropServer`)**
   - **Signature differentiator** vs. Alcove, NotchNook, and boring.notch.
   - Drag files over the pill and it splits into two drop targets: **Shelf** (left) and **Drop** (right).
   - Also triggered via Finder right-click Services (`Send with Veylit Drop`) and `veylit://drop?path=...`.
   - **To Windows 10/11 PCs:** Clean-room Swift implementation of Microsoft's **MS-CDP** (Connected Devices Platform) + `NearSharePlatform` (Bond-encoded `ValueSet`s). Discovers PCs via UDP port `5050` broadcast + BLE beacon (Company ID `0x0006`, which embeds the PC's BT address). Connects over TCP `5040` or Bluetooth RFCOMM (`c7f94713-...`) with automatic RFCOMM → TCP upgrade. ECDH P-256 + AES-128-CBC + HMAC-SHA256 encrypted. Windows shows its native *"Accept / Decline"* toast—nothing installed on the PC.
   - **To Android Phones (v2.5):** Clean-room Swift implementation of Google **Quick Share**. Discovers via Bonjour `_FC9F5ED42C8A._tcp`, negotiates **UKEY2** (P-256) + AES-256-CBC + HMAC-SHA256, pushes 512 KB chunks (up to 4 in flight). Supports both QR code scan (`https://quickshare.google/qrcode#key=...`, skips confirmation prompt because scan = consent) and visible *Quick Share → Receive* discovery (matching 4-digit PIN). Folders sent as real folders (or auto-zipped if >500 files / empty items / symlinks).
   - **Fallbacks:** Expiring local HTTP download link + QR code (128-bit random token, Range requests, serves at 2.9 GB/s loopback) and paired Bluetooth OBEX Object Push (~0.1–0.3 MB/s, explicitly labeled *"Bluetooth · slow"*).
   - **Streaming architecture:** Uses `pread` straight from disk—sending a 5 GB file adds only **~1 MB RAM** (~203–213 MB/s loopback). Discovery radio stays silent except when Drop tab is open, files are being dragged, or 45s after staging.

4. **Shelf (`Activities`, `DroppedFiles`)**
   - Drag-and-drop temporary holding tray on the island; drag files back out into any app or window.
   - Keeps its own copy of ephemeral files (like screenshots) so they don't vanish before you drop them elsewhere.
   - Preview (Quick Look), Open, Show in Finder, AirDrop, hover-to-remove. Originals are never moved.

5. **Focus (`Activities`)**
   - Preset 15 / 25 / 50-minute or custom focus timers.
   - Shows progress ring + countdown in compact wing and menu bar icon.
   - Pause, `+5 min`, optional keep-awake toggle, and optional pinned task.

6. **Devices (`Devices`, `BluetoothEngine`)**
   - Connect peek with **Left / Right / Case battery rings** for AirPods / AirPods Pro / AirPods Max.
   - Click battery indicator in the island header to open the Devices card showing all connected/nearby audio & peripheral devices (Beats, headphones, speakers, keyboards, mice, trackpads, gamepads) with one-click connect/disconnect.

7. **Undo / Recents (`Recents`, `RecentViews`)**
   - Global shortcut `⌃⌥Z` (or Undo tab) tracks recently **quit apps** and **moved, renamed, or trashed personal files** for 24 hours (or 7 days).
   - Smart filtering (`MoveFinder.isPersonal`): ignores hidden dot-files, `node_modules`, temp/partial downloads (`.crdownload`, `.part`, `.tmp`), and internals of app bundles.
   - Safe `PutBack`: never overwrites an existing file if the original path is now occupied. Never records while Privacy mode is active.

8. **Desktops / Spaces (`Spaces`, `SpaceMap`, `SpacePictures`, `WindowDrag`)** *(Opt-in; off by default)*
   - Displays virtual desktops as a miniature aspect-correct grid with window outlines and optional desktop thumbnails.
   - Click a desktop tile to switch; drag any app window up to the island and hold over a desktop tile to carry it there.

9. **System HUDs (`Engines`)**
   - Volume, screen brightness (only from brightness keys, ignoring auto-brightness), and charging/battery changes appear smoothly in the compact island wings for `1.6s`.

10. **Shortcuts & Help Card (`Help`, `Tips`, `Tour`)**
    - Clicking `?` opens a one-card cheat sheet of all shortcuts and gestures.
    - First-run interactive welcome tour (`Tour`, `TourStage`, `TourFrame`) — notably, the marketing website's feature videos are rendered straight out of the app's own tour scenes via `veylit://tourframes` + `ffmpeg`!

### B. Companion Floating Experiences (Outside the Island)

11. **Clipboard History (`Clipboard`, `ClipboardBoard`, `ClipPreviews`)**
    - Deliberately a **separate floating glass tray** rising from the bottom of the screen (`⌃⌥V`), draggable anywhere, click-outside to dismiss.
    - Stores 24 hours or 7 days of **Text, Links, Hex Colors, Images, and Files**, tagged with source app icon.
    - **On-device OCR** (`Vision` framework) extracts text inside copied images so search finds screenshots by text!
    - **Rich hover previews:** Videos play inline; copied links preview their first screen using a throwaway cookie-less session (pauses on links that look sensitive like login/reset/invite tokens, and can be disabled in Settings).
    - Search, type filters, pin (`⌘P`), quick-paste (`⌘1–9`), Enter to paste directly back into the previously active app.
    - Skips password managers and concealed pasteboard types; pauses during Privacy mode; **Touch ID lock** (v2.5).

12. **Floating Notes (`Notes`, `NoteWindow`)**
    - Global shortcut `⌃⌥N` spawns a lightweight floating note above all apps (including full-screen).
    - Supports headings, bold/italic/underline, pasted images, side panel for saved notes, optional bidirectional sync with Apple Notes (safely refuses to overwrite complex notes with tables/lists it can't represent losslessly), and **Touch ID lock** (v2.5).

13. **Living Light (`LivingLight`)**
    - GPU Metal shader effect along screen edges when plugging/unplugging power (even detects which physical side MagSafe/USB-C is on!), waking/unlocking (`WakeStyle` with "silk" and rotating reveal animations), connecting headphones, or low battery.
    - **Zero resting overhead:** overlay window, layers, and display link are created on demand and torn down after `<1.5s`. Click-through, never steals focus, respects Reduce Motion.

14. **Automatic Privacy (`PrivacyGuard`)**
    - Automatically masks titles, notes, alerts, and pauses clipboard/undo history when screen sharing (`SLSIsScreenWatcherPresent` + Zoom/Teams/Webex helper detection), display mirroring/presenting, or (optionally) webcam activation is detected.
    - Manual shortcut (`⌃⌥P`) always overrides auto-detection.

15. **Lock Screen Widget (`LockCards`)**
    - Stained-glass now-playing player (or active focus timer/alarm) rendered under the lock-screen clock, tinted by album art. Uses private macOS `SkyLight` window layer (disabled by default / gracefully fails if macOS changes ABI).

---

## 3. Visual & Interaction Design System (`src/Design.swift` & `src/Models.swift`)

Veylit feels extraordinarily premium because it encodes strict rules from Apple's *"Designing Fluid Interfaces"*:

### Three Island Styles
| Style | Visual Behavior | Relevance to Windows (PILLORA) |
|---|---|---|
| **Notch** | Pure black, flush to top edge, `7pt` concave top flares matching hardware notch, continuous squircle bottom corners | Optional "Top-Docked" mode for users who want a flush edge dock |
| **Liquid Glass** | Pure black at rest; opens into smoky obsidian glass with diagonal top-left sheen and thin top rim light (`0.8pt` gradient stroke) | Great for high-contrast dark mode / Windows 11 Acrylic+Mica feel |
| **Floating** | `0pt` flare, hovers `3pt` below top edge when compact, full rounded pill capsule, glass throughout | **Primary hero identity for PILLORA** (Windows displays rarely have hardware notches) |

### Exact Motion Physics
- **Grow (expand / peek):** Spring `response: 0.36, dampingFraction: 0.80` *(subtle, tactile momentum overshoot)*
- **Shrink (collapse / dismiss):** Spring `response: 0.30, dampingFraction: 0.94` *(critically calm settle, no bounce)*
- **Morph (compact size change / tab switch):** Spring `response: 0.32, dampingFraction: 0.86`
- **Snappy (buttons, toggles, hover, sliders):** Spring `response: 0.22, dampingFraction: 0.86`
- **Smooth (progress rings, privacy transitions):** Spring `response: 0.28, dampingFraction: 1.00`
- **Reduce Motion fallback:** `.easeInOut(duration: 0.18)`
- **Content transition (`materialize`):** Blur (`5px → 0`), opacity (`0 → 1`), top-anchored scale (`0.96 → 1.0`)
- **Micro-interaction rules:** Press feedback triggers on **mouse-down** (`scale: 0.92` for icon buttons, `0.96` for chip buttons), hover is a soft highlight (`white @ 8% → 13% → 20%`) and never jumps layout.

### Sizing & Priority Model
- **Fixed host canvas:** `760 × 380` logical points (window itself NEVER resizes).
- **Compact wings:** Width dynamically expands symmetrically (`baseWidth + wing × 2`) by strict priority:
  `privacy > alarm > hud > drop > activity > timer > media > meeting > task > shelf > idle`
- **Context-smart expansion (`relevantTab`):** Opening the island automatically jumps to whatever matters right now (ringing alarm/live activity → meeting starting within 10 min → active timer → playing media).
- **Compact size preference (v2.5):** Expanded width toggles between `500pt` standard and `432pt` compact.

---

## 4. Engineering Secrets Behind `~0% CPU`

Veylit's v1.3 → v2.0 rewrite dropped idle CPU during media playback from **7–11% down to 0.1–0.6%**. Every single lesson translates directly to Windows:

1. **Never resize the OS window during animations:** Keep a fixed transparent top-center overlay canvas and animate the pill inside it. Resizing native windows per frame causes DWM/compositor stalls and visual jitter.
2. **Event-driven hit-testing & pointer tracking:** Outside the active pill rect, mouse events pass straight through to underlying apps. No permanent 10–60 Hz cursor polling loops when the pointer is nowhere near the top edge.
3. **Compositor-driven looping animations:** The live audio waveform runs on the GPU render server (`CALayer` keyframe animation) rather than ticking app UI state at 60 FPS.
4. **Fine-grained reactive state slices:** Separate observable stores per domain (media, calendar, system, drop, devices, clipboard) so a 1-second timer tick never re-renders media or shelf UI.
5. **On-demand overlay lifecycles:** Living Light, Clipboard Board, and Floating Notes allocate GPU/window resources only while visible, tearing them down completely when dismissed.
6. **Zero-copy disk streaming for file drops:** Stream chunks directly from disk (`pread` / overlapped file I/O) instead of buffering files in RAM.
7. **Yield keyboard focus cleanly:** Non-activating overlay window that never steals focus on hover/click-controls, and immediately restores keyboard focus to the frontmost app upon closing.

---

## 5. Distribution, Privacy & Marketing Lessons

- **Zero-friction trust:** No sign-up, no account, no ads, open source, local-first storage.
- **Transparent minimal telemetry:** Only 3 outbound network calls (daily GitHub release check, opt-out TelemetryDeck anonymous daily ping with double-hashed random ID, and opt-out cookieless link previews), explicitly documented on the homepage FAQ and README.
- **Self-updating without heavy frameworks:** Checks GitHub Releases API once daily, verifies an **Ed25519 signature** (`.sig`) against a hardcoded public key before swapping binaries on restart.
- **Organic distribution loop:**
  - Crisp, single-file static marketing site (`site/index.html`, zero build step) with auto-playing silent micro-demos recorded directly from the app's own tour mode, plus an 84-second narrative product film (*"Apple built an island. Nobody moved in."*).
  - LLM-discoverable site (`/llms.txt`, `/llms-full.txt`, JSON-LD `SoftwareApplication` + `FAQPage` schema).
  - Package manager 1-liner (`brew install --cask ...`) prominently placed next to direct download.
  - Launch directory badges (Product Hunt, Uneed, PeerPush, StartupBase, FoundrList, etc.).
- **Honest limitations build credibility:** Veylit openly documents private API fragility, untested real-world Drop edge cases, and unsigned/self-signed warnings rather than hiding them.
