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

- **Phase:** Discovery & Architecture Research (Complete)
- **Next Decisions Needed:**
  1. Finalize implementation stack (**WinUI 3 + C# + Win2D/DirectComposition** vs. **Tauri v2 / Rust** vs. **Pure Rust + Win32/DComp**).
  2. Lock MVP feature slice (Core Pill + Now Playing + HUDs + Shelf/Drop vs. Clipboard/Notes/Devices).
  3. Define PILLORA visual tokens (pill proportions, playful color/motion language, sound/micro-interaction cues).
