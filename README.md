# EFT Dynamic Island Price & Spawn Map Overlay

A lightweight, **100% external** Apple Dynamic Island–styled Windows companion overlay for **Escape from Tarkov** with two seamless features:

1. **Dynamic Island Cursor Price Tooltip:** Hover over any sellable item (Flea Market or Trader) to see the live **most recent lowest Flea price** (with live `$` / `€` equivalents) vs the **highest offer across all 9 traders**, highlighted in **Apple Yellow** for items averaging **≥ 20,000 ₽ per 1×1 slot**.
2. **2nd-Monitor Frameless Photo-Realistic Raid Map + Dynamic Island Notch:** Full-bleed rounded photo-realistic Tarkov terrain (adaptive aspect ratio per map) paired with a floating jet-black **Dynamic Island Notch** (`#F8000000`, `22px` corners, glowing status dot, clickable map picker, inline `LOCKED`/`AUTO` chip, nearest PMC threat, and facing/coords), symmetrical corner pills (`↑N | Del:ON/OFF` and `★ Tasks | Boss | Mines | – | ×`), and a slim 2-column **Bottom Dynamic Island Dock** (Nearest Extract | Pinned/Nearest Quest) that expands into a searchable hairline Extracts & Tasks sheet on click. Passively detects the map you queued into from Tarkov's read-only `Logs` folder and locks your raid map so moving mid-raid **never jumps maps**, while drawing **highlighted Quest Item (`★` gold) & Task (`◆` purple) buildings**, **Boss spawn zones**, and **Minefield/Sniper borders**. Cursor price tooltips stay strictly on your primary monitor.

> **Windows 11 PrintScreen Tip:** Windows 11 intercepts `PrintScreen` by default to open Snipping Tool before Tarkov sees it. Either:
> - **Option A (Easiest):** In Tarkov, go to `Settings -> Controls -> Take screenshot` and rebind it to **`F12`** or **`Insert`**, OR
> - **Option B:** In Windows 11, go to `Settings -> Accessibility -> Keyboard` and turn **OFF** *"Use the Print screen key to open screen capture"*.

> **100% External / Zero Game Attachment:** Never attaches to Escape from Tarkov, never opens its process, never reads memory, never hooks DirectX, and never modifies game files. Set Tarkov Display Mode to **Borderless**.

> **Use at your own risk:** external does not mean approved. Battlestate Games has not said that OCR or map-position tools are allowed.

## Build

Install the .NET 10 SDK, then run `build.ps1` to produce `TarkovOverlay.exe`. The exe runs on PCs without .NET. Start it with `--show-map` (or `Launch-Overlay.bat`) to open the map right away.

## Quick Start

1. Set Escape from Tarkov to **Borderless** (`Settings -> Graphics -> Screen Mode`).
2. Double-click **EFT Flea Overlay** on your Desktop (or `Launch-Overlay.bat`).
3. **Price Check (off by default):** Turn it on with `Prices:OFF` on the map or `F8`, then hover any item in your stash or in-raid — the Dynamic Island capsule pops up above your cursor (refreshes live via HTTP ETag on every re-hover) and disappears automatically when you move off.
4. **Where Did I Spawn?:** Press **`PrintScreen`** in-raid — the Spawn & Extract Map pops up automatically on your **2nd monitor** showing where you are, which way you're facing, nearby PMC spawns, and clickable extract routes.

## How prices and scanning work

- Flea and trader are compared **after the Flea listing fee** (base rate, without hideout or skill discounts). The tooltip shows the after-fee amount and how long ago tarkov.dev last saw the price.
- The area around the cursor (860x220 px) is read only while Tarkov is the active window. It is held in memory and never saved, except with F9 (`%APPDATA%\TarkovFleaOverlay`).

## Map layers

`★ Tasks` and `Boss` start hidden; click them to show them. After a raid screenshot, possible PMC spawns 35-180 m away turn orange and the title shows the nearest one. These are fixed spawn points, not live players.

## This raid's extracts

When the countdown before a raid starts, the overlay looks at the right side of the game screen about once a second, for up to 50 seconds, until it has read Tarkov's extract list. It works with the price checker off. The map then shows only those extracts (`This raid`; `PMC`, `Scav` and `All` bring the others back). If the list was missed, press `O` in game to show it and take a Tarkov screenshot while it is visible. Matching uses English names.

After a raid screenshot, a dotted green line leads from you to the closest extract shown. Pick another extract or a task for a route to that one.

## Keys

Open the drawer at the bottom of the map and choose `Keys` for every key used on that map: the room or building it opens, how far away it is after a raid screenshot, and the quests that use it. `Quest` means the quest needs the door it opens; `Find or hand in` means it wants the key itself. The app does not know which quests you have finished. Click a key to zoom to its door, and right-click the bottom left of the dock to clear it. The `Keys` button at the top right marks all locks on the map (purple = quest key).

## Screenshots

With `Del:ON`, new Tarkov screenshots are deleted after they are read, including ones taken in the menus. Files that were there before, and files with any other name, are left alone.

## Controls

| Hotkey | Action |
|---|---|
| **`PrintScreen`** | Drop live directional spawn pin & pop up Spawn/Extract Map on **Monitor 2** |
| **`F7`** | Show / Hide Spawn & Extract Map manually |
| **`F8`** | Turn the item price checker on / off (also the `Prices` button on the map; remembered) |
| **Mouse wheel** or **`+` / `−`** | Zoom the map, up to 8x. The number between them returns to the whole map |
| **Drag the map** | Move around while zoomed in. Drag the title in the top middle to move the window |
| **`Me`** | Zoom to your last position. This also happens by itself after each raid screenshot |
| **Drag an edge or corner** | Resize the map window; the size is remembered. Double-click an edge for automatic size |
| **`–`** | Minimize to the taskbar. A new screenshot or `F7` brings it back |
| **`F9`** | Live OCR debug snapshot (`last_capture.png` + `debug.log`) |
| **`F10`** | Scan open **Gun Inspect window** and total **Mechanic's price for the gun + all visible attached mods** |

Right-click the gold **`₽`** icon in your system tray to switch **PvP / PvE**, adjust the **Yellow Highlight Threshold** (`15k / 20k / 25k / 30k ₽/slot`), toggle the Spawn Map, change opacity, or exit.
