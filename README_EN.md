<p align="center">
  <img src="assets/app_256.png" width="96" height="96" alt="Against the Storm Decision Helper Icon" />
</p>

<h1 align="center">Against the Storm — Standalone Desktop Decision Helper</h1>

<p align="center">
  Native Windows Companion · No Steam Mods · No Memory Injection · No Game File Edits · Achievement-Safe · <strong>EN / 中文 Bilingual</strong>
</p>

<p align="center">
  <a href="README.md">简体中文</a> · <strong>English</strong>
</p>

<p align="center">
  <a href="https://github.com/licwits/against-the-storm-helper/releases/latest"><strong>⬇️ Download Latest Release (Installer / Portable)</strong></a>
  ·
  <a href="#key-features">Key Features</a>
  ·
  <a href="#system-requirements">System Requirements</a>
  ·
  <a href="#build-from-source">Build from Source</a>
</p>

---

## Download & Installation

Go to the [**Releases Page**](https://github.com/licwits/against-the-storm-helper/releases/latest) and choose either package:

| Edition | File | Description |
| :--- | :--- | :--- |
| **Installer (Recommended)** | `AgainstTheStorm-Helper-v1.1.0-Setup.exe` | Bilingual (EN / 中文) graphical setup wizard, no admin rights required. Custom install path, optional Desktop/Start Menu shortcuts, Steam auto-launch toggle, and one-click uninstall from Windows "Installed Apps". |
| **Portable ZIP** | `AgainstTheStorm-Helper-v1.1.0-Portable.zip` | Unzip anywhere and double-click `风暴之城决策助手.exe` or `启动助手.bat` to run immediately. |

> Windows SmartScreen may show an "Unknown Publisher" prompt on first launch because this is an open-source hobby project without a paid code-signing certificate. Click **More info → Run anyway** to continue.

---

## System Requirements

- **OS**: Windows 10 / Windows 11 (64-bit)
- **Runtimes**: None required (uses built-in .NET Framework 4.8 and native Windows OCR)
- **Recommended Game Settings**:
  - **Language**: **English / Simplified Chinese** (click **`EN / 中`** on the title bar to switch anytime; database and live OCR support both languages. If playing the English version of the game on a Chinese Windows installation, add the `English (United States)` OCR feature under *Windows Settings → Time & Language → Language & Region* for best OCR accuracy.)
  - **Display Mode**: **Borderless Windowed / Windowed** (so the floating HUD can stay visible on top)
- **Game Version**: Includes complete **`v1.11.5R` (all DLCs)** data. After future game updates, run `更新游戏数据.bat` to re-extract fresh data directly from your local Steam client.

---

## Key Features

### 1. Danmaku-Style Transparent Mini HUD & One-Click `EN / 中` Switch
- Inspired by stream-chat overlays: **background opacity is adjustable from `8%` to `100%` while text stays 100% opaque with crisp dark outlines** so it remains readable over the game;
- Includes **Hover Opaque (`👁`)**, **Always on Top (`📌`)**, **Collapse to Mini Capsule (`➖`)**, **`EN / 中` instant language toggle** (defaults to system locale and persists), and **`Alt + Q`** global show/hide;
- Switch effortlessly between three modes: **Mini HUD** ↔ **Top Mini Capsule** ↔ **Full 5-Tab Workbench**.

### 2. Anti-Broken-Chain 5D Scoring Engine (`S / A / B / C / D`)
- **Real-time `Save.save` watcher (fog-of-war safe)**: Automatically filters undiscovered glades (`wasDiscovered == false`) so hidden resources are never spoiled;
- **Upstream & Terrain Constraints (30 pts)**: Flags dead-end traps such as a Bakery without Flour/Clay, farms without fertile soil, or Geyser Pumps without geysers. In Years 1–2, factors in biome soil probability to avoid under-rating early farms;
- **Downstream Value & Reverse Rescue (28 pts)**: When you already unlocked a blocked workshop and a missing upstream blueprint appears, highlights **🔥 Reverse Rescue** bonuses alongside live species Resolve, Reputation push windows, and active Queen's Orders;
- **Weather Mysteries / Crises / Biomes / Map Modifiers (18 pts)**:
  - Covers **all 11 biome mechanics** (Rocky Ravine Black Market/trade, Ashen Thicket Thunderblight Shards/haulers, Coastal Grove algae hostility reduction & Strider Port, Bamboo Flats Fluffbeak fertilizer, Sealed Forest tree-cutting hostility, etc.);
  - Detects **30+ World Map Modifiers** (no geysers, disabled orders, barren/no fertile soil, Watchtower 0 glade hostility, pause disabled, high-danger/double-threat glades, etc.);
  - Warns against picking blueprints for already-discovered repairable ruins, missing glade-event goods, and fuel/food crises;
- **Stacked Bonuses & Species Specializations (14 pts)** and **Scarcity & Star Upgrade (10 pts)**.

### 3. Native Windows OCR Live Sync & Auto-Pick
- Solves the delay before *Against the Storm* flushes consecutive blueprint/cornerstone/order picks to `Save.save`: runs pure in-memory native Windows OCR (1:1 central modal crop, ~`60 ms` per scan) with **no memory reading and no game file edits**;
- Automatically filters persistent HUD edges (top resource bar, top-right order tracker, top-left species portraits) and accurately separates Blueprints, Cornerstones, and Queen's Orders;
- **Cross-language fallback**: On systems with both `en-US` and `zh-Hans-CN` OCR packs installed, automatically falls back to the alternate pack when no modal is matched;
- **No manual "Pick" click needed**: Clicking a card's **Pick** button in-game (strictly ignoring **Decline / Reroll / Close**) auto-records your choice once the modal transitions or closes, with a 15-second green banner and one-click **Undo**, then reconciles automatically when `Save.save` updates.

### 4. Interactive 5-Column Supply-Chain Flowchart
- Renders a WPF vector 5-column horizontal flowchart (`Upstream Sources → Input Slots → Selected Core → Outputs/Consumers → End Needs`) with smooth Bezier S-curves, arrowheads, and red dashed broken-chain markers;
- Supports **click-to-drill-down**, **breadcrumb navigation**, **drag-to-pan**, **`Ctrl + Mouse Wheel` zoom**, and **compact branch folding**.

### 5. Ultra-Low-Overhead Auto-Launch & Auto-Close with Steam
- Background daemon uses a 3-tier Win32 probe (`FindWindow` → `SYNCHRONIZE` PID check → throttled `CreateToolhelp32Snapshot`, ~`1 ms` per 100 checks), never steals Unity foreground focus, and does not slow down Steam startup;
- Automatically launches the Mini HUD when the game opens and exits when the game closes. Toggle anytime via `开启随游戏自动启停.bat` / `关闭随游戏自动启停.bat`.

---

## Shortcuts & Controls

| Action | Description |
| :--- | :--- |
| `Alt + Q` | Global toggle to show / hide the helper window |
| Double-click title bar | Quickly switch between **Mini HUD** and **Full Workbench** |
| Click **`EN / 中`** button | Live switch between English & Simplified Chinese UI, scoring text, and flowchart |
| Drag **`BG`** slider | Adjust background opacity (text remains 100% opaque & sharp) |
| `🔄` Refresh button | Immediately reload `Save.save` and force a fresh OCR scan |

---

## Build from Source

Requirements: Windows 10/11 (uses built-in `csc.exe` and .NET Framework 4.8). Python 3 is only needed if re-extracting game data.

```powershell
# 1. Compile the main executable and run all 19 automated self-test groups
#    (includes bilingual score parity and bilingual OCR checks; never edits game files)
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 2. After a major game patch, auto-detect Steam install, re-extract data, and rebuild
powershell -ExecutionPolicy Bypass -File .\build.ps1 -UpdateData

# 3. Package single-file graphical installer (.exe) and portable ZIP (.zip) into dist\
powershell -ExecutionPolicy Bypass -File .\tools\package_release.ps1 -Version "1.1.0"
```

---

## License & Disclaimer

Released under the [MIT License](LICENSE).
This is an unofficial fan-made companion tool and is not affiliated with or endorsed by Eremite Games or Hooded Horse.
