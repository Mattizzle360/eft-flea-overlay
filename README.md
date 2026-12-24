# EFT Flea & Best Trader Cursor Overlay

A lightweight, **100% external** Windows overlay for **Escape from Tarkov** that pops up a compact price comparison card attached to your cursor whenever you hover over **any item that can be sold on the Flea Market or to any Trader** — comparing:
- **Most recent lowest Flea Market offer** (`lastLowPrice`) with live **`$` (USD)** and **`€` (EUR)** equivalents using Tarkov's live Peacekeeper/Skier exchange rates
- **Highest buy offer across all 9 traders** (Prapor, Therapist, Fence, Skier, Peacekeeper, Mechanic, Ragman, Jaeger, Ref) + the winning trader's name
- **Per-slot loot value color coding:**
  - **Yellow (`20K+/SLOT`)** — Items averaging **≥ 20,000 ₽ per 1×1 slot** (customizable in tray menu) highlight in bright yellow so you know instantly to loot them
  - **Cyan** — Mid-value items (`10,000 – 19,999 ₽/slot`)
  - **Muted Slate Gray** — Low-value items (`< 10,000 ₽/slot`)

Whichever pays more is highlighted with **`★`** so you know instantly whether to list it on the Flea Market or sell straight to a trader.

> **100% External / Zero Game Attachment:** Never attaches to Escape from Tarkov, never opens its process, never reads memory, never hooks DirectX, and never modifies game files.

## Quick Start

1. Set Escape from Tarkov to **Borderless** (`Settings -> Graphics -> Screen Mode`).
2. Double-click **EFT Flea Overlay** on your Desktop (or `Launch-Overlay.bat`).
3. Hover over any Flea-sellable item in your stash or in-raid — the tooltip appears above your cursor and disappears automatically when you move off.

## Controls

- **`F8`** — Pause / Resume hover detection
- **`F9`** — Live OCR debug snapshot (saves `last_capture.png` + `debug.log`)
- **Right-click the `₽` tray icon** — Switch **PvP / PvE**, refresh live prices manually (auto-refreshes every **5 minutes**), change opacity, preview tooltip, or exit.
