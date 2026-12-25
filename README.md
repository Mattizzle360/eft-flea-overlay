# EFT Dynamic Island Price & Spawn Map Overlay

A lightweight, **100% external** Apple Dynamic Island–styled Windows companion overlay for **Escape from Tarkov** with two seamless features:

1. **Dynamic Island Cursor Price Tooltip:** Hover over any sellable item (Flea Market or Trader) to see the live **most recent lowest Flea price** (with live `$` / `€` equivalents) vs the **highest offer across all 9 traders**, highlighted in **Apple Yellow** for items averaging **≥ 20,000 ₽ per 1×1 slot**.
2. **2nd-Monitor Spawn & Extract Map:** Press Escape from Tarkov's **Take screenshot** key when you spawn into any raid — the overlay reads the `(X, Y, Z)` coordinates and facing angle that Tarkov natively writes to `Documents\Escape from Tarkov\Screenshots\`, automatically pops up on your **2nd monitor** (without stealing focus!), auto-detects your map & nearest landmark, drops a glowing directional **YOU** pin, highlights **nearby PMC spawns** (orange), shows **all extract pins + clickable route line**, and lists every extract with distance & turn direction. Cursor price tooltips stay strictly on your primary monitor.

> **Windows 11 PrintScreen Tip:** Windows 11 intercepts `PrintScreen` by default to open Snipping Tool before Tarkov sees it. Either:
> - **Option A (Easiest):** In Tarkov, go to `Settings -> Controls -> Take screenshot` and rebind it to **`F12`** or **`Insert`**, OR
> - **Option B:** In Windows 11, go to `Settings -> Accessibility -> Keyboard` and turn **OFF** *"Use the Print screen key to open screen capture"*.

> **100% External / Zero Game Attachment:** Never attaches to Escape from Tarkov, never opens its process, never reads memory, never hooks DirectX, and never modifies game files. Set Tarkov Display Mode to **Borderless**.

## Quick Start

1. Set Escape from Tarkov to **Borderless** (`Settings -> Graphics -> Screen Mode`).
2. Double-click **EFT Flea Overlay** on your Desktop (or `Launch-Overlay.bat`).
3. **Price Check:** Hover any item in your stash or in-raid — the Dynamic Island capsule pops up above your cursor (refreshes live via HTTP ETag on every re-hover) and disappears automatically when you move off.
4. **Where Did I Spawn?:** Press **`PrintScreen`** in-raid — the Spawn & Extract Map pops up automatically on your **2nd monitor** showing where you are, which way you're facing, nearby PMC spawns, and clickable extract routes.

## Controls

| Hotkey | Action |
|---|---|
| **`PrintScreen`** | Drop live directional spawn pin & pop up Spawn/Extract Map on **Monitor 2** |
| **`F7`** | Show / Hide Spawn & Extract Map manually |
| **`F8`** | Pause / Resume hover price detection |
| **`F9`** | Live OCR debug snapshot (`last_capture.png` + `debug.log`) |
| **`F10`** | Scan open **Gun Inspect window** and total **Mechanic's price for the gun + all visible attached mods** |

Right-click the gold **`₽`** icon in your system tray to switch **PvP / PvE**, adjust the **Yellow Highlight Threshold** (`15k / 20k / 25k / 30k ₽/slot`), toggle the Spawn Map, change opacity, or exit.
