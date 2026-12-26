# 02 — Windows Architecture & Feature Parity Blueprint

This document maps every Veylit v2.5.0 capability to its cleanest native **Windows 10 (1903+) & Windows 11** equivalent, evaluates technology stacks, highlights areas where **Windows can actually outperform macOS**, and states OS constraints honestly.

---

## 1. Tech Stack Evaluation for PILLORA

The #1 lesson from Veylit is **performance and polish**: an always-running desktop pill MUST feel weightless (<1% idle CPU, low RAM, zero startup lag, silky 60–144 Hz spring animations, rock-solid click-through and full-screen handling).

| Stack | Idle RAM / CPU | Animation & Glass Quality | Windows API Access (WinRT / COM / Win32) | Dev Velocity | Verdict |
|---|---|---|---|---|---|
| **Option A: WinUI 3 + C# (.NET 8/9) + Win2D / DirectComposition** | ~35–65 MB RAM, ~0.1–0.5% CPU (Native AOT possible) | **Best native Windows 11 feel:** GPU `Microsoft.UI.Composition` spring animations (`SpringVector3NaturalMotionAnimation`), Acrylic/Mica, Win2D/HLSL shaders | **First-class:** Direct WinRT (`CsWinRT`), COM, Win32 (`CsWin32`) with zero FFI glue | Fast | **Strongest Recommendation for Native Polish & Speed to Parity** |
| **Option B: Pure Rust + Win32 / DirectComposition / Direct2D (or Slint/GPUI)** | **~5–15 MB RAM, ~0.05–0.2% CPU** | Ultra-crisp 120Hz+ custom shaders & springs, zero GC pauses | Great via `windows-rs`, though COM/WinRT UI plumbing is verbose | Slower UI iteration | **Best if targeting extreme `<10 MB` footprint (like Skylight)** |
| **Option C: Tauri v2 (Rust backend + React/Framer Motion/Tailwind frontend)** | ~70–130 MB RAM (WebView2 process overhead), ~0.5–1.5% CPU | Expressive playful CSS/Canvas/Framer Motion animations very fast to build | Strong Rust backend via `windows-rs`, IPC bridge to WebView | Fastest UI prototyping | **Good for rapid playful UI iteration, but WebView2 click-through, transparency & RAM overhead hurt "disappears at ~0%" promise** |
| **Option D: WPF (.NET 8/9)** | ~45–80 MB RAM, ~0.3–1% CPU | Dated XAML rendering pipeline; `AllowsTransparency` disables some hardware optimizations & struggles with modern Acrylic/Mica | First-class .NET/WinRT/Win32 | Fast | **Not recommended for a flagship playful consumer app in 2026** |
| **Option E: Electron** | 180–350+ MB RAM | Great web UI, poor system utility reputation | Requires native N-API C++/Rust addons for almost every feature | Fast | **Avoid — contradicts the lightweight utility core of Veylit** |

### Recommended Architecture: **WinUI 3 / C# (.NET 9) Core + Modular Native Services** (with Rust optional only for Drop wire crates if desired)
- **Why WinUI 3 wins for PILLORA:**
  1. Direct, zero-overhead access to every WinRT/COM/Win32 subsystem needed (`GSMTC`, `UserConsentVerifier`, `Windows.Media.Ocr`, `CoreAudio`, `DirectComposition`, `Bluetooth LE`, `IDataTransferManagerInterop`).
  2. Native **Composition Spring Physics** (`Compositor.CreateSpringScalarAnimation()` / `CreateSpringVector2Animation()`) runs on the **DWM GPU thread**—just like macOS Core Animation—so morphing the pill and animating waveforms consumes virtually **0% CPU**!
  3. Built-in Windows 11 visual language (**DesktopAcrylicBackdrop** + custom smoky glass/playful tints + crisp HiDPI per-monitor scaling).
  4. Native AOT / single-file publish + **Velopack** + **WinGet** makes distribution effortless.

*(Alternative if you prefer web-first playful motion design and can accept ~80–110 MB WebView2 RAM: **Tauri v2 + Rust**, using a native Rust Win32 overlay controller for click-through regions and a thin native DirectComposition window solely for Living Light.)*

---

## 2. Core Windowing & Overlay Architecture on Windows

Translating Veylit's `src/Island.swift` to Win32 / DWM:

- **Fixed-size transparent host HWND** (e.g., `780 × 400` DIPs, DPI-aware `PerMonitorV2`) anchored to top-center of the chosen monitor's work area—**never resized during morphs**.
- **Window Styles:**
  - `WS_POPUP` (borderless, no caption/shadow)
  - `WS_EX_TOPMOST` (always above normal windows; periodic or event-driven z-order assert over taskbar/overlays)
  - `WS_EX_TOOLWINDOW` (hidden from Alt+Tab and Taskbar)
  - `WS_EX_NOACTIVATE` (hovering or clicking media controls never steals keyboard focus from the user's active game, IDE, or browser!)
  - `WS_EX_NOREDIRECTIONBITMAP` + **DirectComposition** visual tree for per-pixel alpha transparency without legacy `UpdateLayeredWindow` CPU bottlenecks.
- **Click-Through Outside the Pill:**
  - Handle `WM_NCHITTEST` (or `InputNonClientPointerSource` / `SetWindowRgn` / dynamic `WS_EX_TRANSPARENT` toggle driven by low-level `WH_MOUSE_LL` or `WM_INPUT` raw mouse tracking ONLY near the top strip) so clicks anywhere in the transparent margin around the pill pass straight through to windows underneath.
  - Better yet: in **WinUI 3 + DirectComposition**, a custom hit-test region via `InputNonClientPointerSource.SetRegionRects(NonClientRegionKind.Passthrough, ...)` lets Windows itself pass through clicks outside the exact pill bounding rect with **zero cursor polling!**
- **Full-Screen Awareness:**
  - Detect full-screen games/videos via `SHQueryUserNotificationState()` (`QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_BUSY`) and `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` — auto-hide in exclusive/borderless full-screen games unless the user enables *"Always Visible"* or presses the global hotkey (`Ctrl+Alt+Space`).
- **Multi-Monitor & DPI Handling:**
  - Listen to `WM_DISPLAYCHANGE`, `WM_DPICHANGED`, and `WM_POWERBROADCAST` (`PBT_APMRESUMEAUTOMATIC`) to re-anchor the pill immediately without drift.

---

## 3. Feature-by-Feature macOS → Windows API Parity Map

| # | Feature | Veylit (macOS) | PILLORA (Windows 10/11 Native Equivalent) | Parity / Advantage |
|---|---|---|---|---|
| **1** | **Now Playing + Multi-Player** | Private `mediaremote-adapter` (fragile across macOS updates) | **Public WinRT GSMTC:** `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()` — gives ALL active sessions (`GetSessions()`), album art (`Thumbnail`), title/artist/app AUMID, timeline position/scrubbing (`TryChangePlaybackPositionAsync`), play/pause/skip! | **Windows WINS!** Public, official API; multi-player (Spotify + Chrome simultaneously) works natively out of the box without private frameworks! |
| **2** | **Audio Output Picker & Volume** | CoreAudio `AudioObjectPropertyAddress` | **Core Audio COM APIs:** `IMMDeviceEnumerator` + `IAudioEndpointVolume` (volume/mute + event callbacks) + `IPolicyConfig` (1-click default audio device switching) + optional `IAudioMeterInformation` for real audio-reactive waveform spikes! | **Full parity + real audio reactivity** |
| **3** | **Today (Calendar + Meetings + Alerts)** | EventKit (`EKEventStore`) + Notification Center | **Google Calendar OAuth + Microsoft Graph (Outlook/M365) + Local `.ics` subscriptions** (cached locally in SQLite). Regex parser extracts Zoom / Meet / Teams / Webex join links. **Windows Notifications:** `UserNotificationListener` (`Windows.UI.Notifications.Management`) mirrors live Windows toasts & alerts into the pill! | **Full parity** (requires OAuth connect flow for Google/Outlook calendars since Windows has no unified local `EKEventStore`) |
| **4** | **Drop (Cross-Device File Transfer)** | Custom Swift MS-CDP (to Windows) + Custom Swift Quick Share (to Android) + Local HTTP QR + OBEX | **1) To Android:** Native Quick Share protocol (BLE advertisement **WITH service data** via `BluetoothLEAdvertisementPublisher` + mDNS + UKEY2 + LAN/Wi-Fi Direct — can wake nearby Android phones directly AND supports QR scan!).<br>**2) To Windows PCs:** Native MS-CDP / Nearby Sharing (`IDataTransferManagerInterop` OR clean-room MS-CDP sender).<br>**3) To Mac & iPhone:** Instant expiring Local HTTP/HTTPS QR Download Link + optional **LocalSend v2 protocol** (open-source, works with LocalSend on Mac/iOS/Linux!).<br>**4) Explorer Context Menu:** Windows 11 `IExplorerCommand` + `pillora://drop?path=...`. | **Windows WINS for Android!** Windows allows BLE service-data beacons that macOS blocks, meaning Android phones can be discovered natively without always needing a QR scan. (Note: native Apple AirDrop remains closed/AWDL-only.) |
| **5** | **Shelf (File Holding Tray)** | `NSDraggingDestination` / `NSItemProvider` + Quick Look | Native OLE Drag & Drop (`IDropTarget` / `DoDragDrop` with `CF_HDROP`), local staging copy for temp/screenshot files, Spacebar preview via Win32 Preview Handlers / QuickLook integration, drag out to any app or Drop zone. | **Full parity** |
| **6** | **Clipboard History** | `NSPasteboard` polling + Vision OCR + WebKit preview + Touch ID | **Event-driven** `AddClipboardFormatListener(hwnd)` (`WM_CLIPBOARDUPDATE`) — zero polling! Skips password managers honoring `ExcludeClipboardContentFromMonitorProcessing` & `CanIncludeInClipboardHistory`. **On-device OCR:** `Windows.Media.Ocr.OcrEngine` (built into Windows!). Hover preview for images/videos/colors/files/cookieless links. **Biometric Lock:** `UserConsentVerifier.RequestVerificationAsync()` (**Windows Hello** Face/Fingerprint/PIN). Paste back via `SendInput` (`Ctrl+V`) after yielding focus. | **Full parity + Event-driven (0 polling!)** |
| **7** | **Floating Notes** | Always-on-top `NSPanel` + Apple Notes HTML sync + Touch ID | Always-on-top lightweight WinUI/RichEdit mini window (`Ctrl+Alt+N`), stays over full-screen apps, supports rich text + pasted screenshots, local Markdown/SQLite vault with optional export/sync to Obsidian/OneNote/Markdown folder, **Windows Hello** lock. | **Full parity** |
| **8** | **Undo ("Recents")** | FSEvents `MoveFinder` + `NSWorkspace` app termination | **Closed Apps:** `SetWinEventHook` / WMI / ETW or lightweight foreground process tracker captures closed GUI apps (`exe path` + args) to reopen via `Ctrl+Alt+Z`.<br>**File Move / Rename / Delete:** `ReadDirectoryChangesW` on User Profile folders (`Desktop`, `Documents`, `Downloads`, `Pictures`) + Recycle Bin `$I*`/`$R*` parser to restore trashed files safely without overwriting! | **Full parity** |
| **9** | **Devices & AirPods Battery** | `IOBluetooth` + `CoreBluetooth` | **Standard BT peripherals:** `SetupDi` / `CM_Get_DevNode_Property` with `DEVPKEY_Bluetooth_Battery` (`{104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2`) + BLE GATT Battery Service (`0x180F`).<br>**AirPods / Beats Left-Right-Case rings:** Passive `BluetoothLEAdvertisementWatcher` parsing Apple Continuity manufacturer data (`CompanyId = 0x004C`, type `0x07` proximity pairing payload) — works natively on Windows Bluetooth 4.0+ adapters! | **Full parity (huge delight factor on Windows!)** |
| **10** | **Focus Timer** | 15/25/50m timer + keep-awake (`IOPMAssertion`) | Built-in timer with circular progress ring in pill wing & taskbar tray icon, `+5 min`, pause, pinned micro-task, and keep-awake via `SetThreadExecutionState(ES_CONTINUOUS \| ES_DISPLAY_REQUIRED)`. Optional integration with Windows Focus Sessions / Do Not Disturb. | **Full parity** |
| **11** | **Desktops (Virtual Desktops)** | Private `SkyLight` spaces API (opt-in) | Public `IVirtualDesktopManager` (move window / check desktop) + well-known undocumented `IVirtualDesktopManagerInternal` COM interface (with version-guarded fallback per Windows 11 build 22621 / 26100+ so OS updates degrade cleanly, just like Veylit's SkyLight guard!). Dragging a window to the pill displays desktop tiles and moves the window across virtual desktops. | **Comparable (opt-in, version-guarded)** |
| **12** | **Living Light** | On-demand Metal edge shader window (`<1.5s`) | On-demand full-screen click-through DirectComposition + **Win2D / HLSL Pixel Shader** overlay triggered by `WM_POWERBROADCAST` (plug/unplug/battery low), `WTSRegisterSessionNotification` (unlock/wake), and Bluetooth audio connect. Window created on event and destroyed immediately after animation (`0%` idle cost). | **Full parity** (note: PC laptops don't expose physical charger port side reliably, so default to symmetrical dual-edge or user-selectable Left/Right/Both!) |
| **13** | **System HUDs (Volume / Brightness / Battery)** | CoreAudio + private DisplayServices | **Volume:** `IAudioEndpointVolumeCallback` (instant, event-driven).<br>**Brightness:** `WmiMonitorBrightness` (laptop internal displays) + **DDC/CI** (`GetMonitorBrightness` / `SetMonitorBrightness` via `dxva2.dll`) for external desktop monitors!<br>**Battery:** `WM_POWERBROADCAST` (`PBT_APMPOWERSTATUSCHANGE`).<br>**Bonus Windows HUDs:** Caps Lock / Num Lock / Mic Mute indicator! | **Windows WINS on external monitors (DDC/CI)!** |
| **14** | **Automatic Privacy** | Private `SLSIsScreenWatcherPresent` + helper bundle IDs | **1) Windows Superpower:** `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` makes Pillora **100% invisible** to Zoom, Teams, Discord, OBS, and Snipping Tool whenever Privacy Mode is on!<br>**2) Auto-Detection:** Detect running screen-share helpers/windows (Zoom/Teams/Discord/OBS/Meet), display duplication (`QueryDisplayConfig` clone topology), and active webcam via registry (`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam` `LastUsedTimeStop == 0`). | **Windows WINS decisively!** (`WDA_EXCLUDEFROMCAPTURE` is a public, official Win32 API!) |
| **15** | **Lock Screen Widget** | Private `SkyLight` window layer over macOS Lock Screen | **Honest Windows Constraint:** Windows isolates the Lock Screen on the **Winlogon Secure Desktop** (`WinSta0\Winlogon`). User-mode apps **cannot** draw custom floating overlays over the Windows Lock Screen (for anti-spoofing security).<br>**Clean Windows Alternatives:** (a) Windows natively renders GSMTC media controls on the lock screen; (b) optionally ship a **Windows 11 Lock Screen Widget Provider** (Adaptive Cards) for Focus/Today status; (c) trigger Pillora's **Living Light unlock sweep + Welcome Peek** the instant the user unlocks (`WTS_SESSION_UNLOCK`)! | **Platform limitation (handled honestly & gracefully)** |

---

## 4. Packaging, Code Signing & Auto-Update Strategy on Windows

Veylit faced a major adoption hurdle on macOS: Gatekeeper warnings without a $99/yr Apple Developer cert. On Windows, **SmartScreen** is the equivalent gatekeeper — and Windows has a huge modern advantage in 2026:

1. **Code Signing:** **Azure Trusted Signing** (Microsoft's cloud HSM signing service, ~$9.99/month) signs `.exe`/`.msi`/`.msix` binaries directly in GitHub Actions with immediate Microsoft SmartScreen reputation—eliminating scary *"Windows protected your PC"* popups on day one.
2. **Package Distribution:**
   - **Direct Installer:** Lightweight `.exe` setup via **Velopack** (modern successor to Squirrel — delta updates, ~2-second silent install, no UAC prompt needed for per-user install in `%LOCALAPPDATA%\Pillora`).
   - **WinGet CLI 1-Liner (Windows equivalent of Veylit's Homebrew pill):**
     ```powershell
     winget install Pillora.Pillora
     ```
   - **Microsoft Store (Optional v1.0+):** MSIX package (requires `runFullTrust` capability for Win32 hooks/overlay) for massive consumer discovery & built-in Store auto-updates.
3. **Cryptographically Verified Auto-Updates:**
   - Mirror Veylit's trust model: daily check against GitHub Releases (or Velopack feed) + **Ed25519 signature verification** against a pinned public key before applying updates on restart.
4. **URL Protocol & Deep Linking:**
   - Register `pillora://` protocol (`pillora://timer`, `pillora://note`, `pillora://clipboard`, `pillora://drop?path=...`, `pillora://activity?...`, `pillora://privacy`) so PowerToys Run, Stream Deck, AutoHotkey, and scripts can drive PILLORA effortlessly!
