# MilkiDeliveryAccess

[English](README.md) | [ภาษาไทย](README.th.md)

**MilkiDeliveryAccess** is a free, open-source screen reader accessibility mod (**Prism v0.18.4** + **BepInEx 5.4.23.6**) and accessible Windows installer/updater for ***Milki Delivery*** — making the cozy, mouse-driven countryside milk delivery adventure fully playable with keyboard, gamepad, screen readers, braille displays, and spatial audio beacons.

> **Disclaimer:** MilkiDeliveryAccess is an unofficial fan-made accessibility project and is not affiliated with or endorsed by Blibloop, Doot, Zakku, Doot Tiny Games, or Wholesome Games Presents. No copyrighted game files or assets are distributed in this repository.

---

## Supported Editions

| Edition | Steam AppID | Status | Notes |
| --- | :---: | --- | --- |
| **Milki Delivery Demo** | `4694360` | **Supported** | Tested against Demo `1.0.5` (Unity `6000.0.71f1` Windows x64 Mono). Covers Nodoka Fields, all menus, dialogues, quests, cow care, shop, upgrades, map, travel, and demo letters. |
| **Milki Delivery (Full)** | `4259360` | **Planned** | Shared core architecture (`MilkiDeliveryAccess.Core`) and edition detection in the Installer are already prepared for a future `MilkiDeliveryAccess.Full` plugin. |

---

## Screen Reader & Assistive Technology Support

Powered by **[PRISM v0.18.4](https://github.com/ethindp/prism)** (`prism.dll` x64, Windows 10+ — no Visual C++ Redistributable or separate NVDA/JAWS client DLLs required):

- **NVDA** (speech + braille via local RPC)
- **JAWS** (speech + braille via COM)
- **Windows Narrator** (explicitly detected and connected via Prism's **UIA** backend once the game window is shown)
- **ZoomText**, **Sense Reader**, **ZDSR**, **PC-Talker**, **Boy PC Reader**, **System Access**, **Window-Eyes**
- **Automatic Fallback Speech Engines:** **Windows OneCore** and **Microsoft SAPI 5** when no dedicated screen reader is running
- Press **`F5`** at any time in-game to reconnect if you start or restart your screen reader while playing.

---

## Key Features

- **Zero-Focus-Trap Full Keyboard & Gamepad Play:** Fixes base-game Unity focus bugs (`MenuPanelMain.Open`, `ButtonToggle`, `DropdownAutoscroller`), makes mouse-only `Clickable` controls accessible (world objects, `QuestNameDisplay` list items, `UICow` petting, Wood Panel tabs, `TEMP_LettersManager` demo notices, `NightPanel`), and prevents double-input issues.
- **Spatial Stereo Audio Beacon:** Synthesizes procedural stereo audio cues at runtime (no external audio files needed) that pan left/right and rise in pitch/tempo as Neha approaches the targeted world interactable, with an arrival chime and road-animal spawn ping.
- **Context-Sensitive Help (`F1`):** Speaks exact, localized controls for whichever of the 22 screens/modals is currently active.
- **Interactive Key List & Sound Cues Browser (`Shift+F1`):** Pauses the game cleanly and lets you browse 7 organized groups — 4 shortcut groups plus **all 25 game `ESoundName` sound cues** and **4 mod audio beacon cues** — press **Enter** on any sound cue to preview it on demand!
- **Bilingual English & Thai Support (`F4`):** Includes **287** mod & installer UI strings and a complete **944 / 944** natural Thai translation of *Milki Delivery Demo*'s English game text (which has no built-in Thai language in the base game), plus automatic discovery of community translations dropped into `locales/`.
- **Accessible Windows Installer & GitHub Updater:** Bilingual (EN/TH) WinForms app with native UIA accessibility + live Prism speech announcements, zero stranded focus during async operations, automatic Steam library detection, GitHub release update checking, local `.zip` installation, safe config-preserving uninstall, and `F1` help.

---

## Installation

### Option 1: Accessible Windows Installer (Recommended)
1. Download `MilkiDeliveryAccess-Installer-v<version>-win-x64.zip` from [GitHub Releases](https://github.com/wightfall/MilkiDeliveryAccess/releases) and extract it.
2. Run **`MilkiDeliveryAccess.Installer.exe`**.
3. The installer automatically detects your Steam *Milki Delivery Demo* installation (or press **`Alt+B`** to browse for a custom/DRM-free folder).
4. Press **`Alt+I`** (**Install / Update Mod**) to download and install the latest release from GitHub, or **`Alt+Z`** (**Install from Local Zip...**) for offline packages.
5. Press **`Alt+G`** (**Launch Game**) to play! Press **`F1`** inside the installer at any time for all installer shortcuts, or **`Alt+L`** to switch between English and Thai.

### Option 2: Manual Installation
1. Download `MilkiDeliveryAccess-Demo-v<version>-win-x64.zip` from [GitHub Releases](https://github.com/wightfall/MilkiDeliveryAccess/releases).
2. Extract the archive directly into your *Milki Delivery Demo* root folder (the folder containing `MilkiDelivery.exe`), so that `winhttp.dll`, `doorstop_config.ini`, and `BepInEx\plugins\MilkiDeliveryAccess\` sit beside `MilkiDelivery.exe`.
3. Launch the game. You will hear *"Milki Delivery Access loaded..."* once the mod initializes.

---

## Controls & Shortcuts

### Global & Screen Reader Shortcuts
| Key / Input | Action |
| --- | --- |
| **`F1`** / Gamepad Select (View) | Speak context-sensitive help for the current screen |
| **`Shift+F1`** | Open or close the **Key List & Sound Cues Browser** |
| **`F2`** | Repeat the last spoken announcement |
| **`F3`** | Cycle through recent speech history (last 30 utterances) |
| **`F4`** | Switch language (**English** / **ไทย** / any external locale) |
| **`F5`** | Reconnect screen reader backend (useful after restarting NVDA/Narrator) |
| **`Control`** | Stop current speech immediately |

### World Exploration & Audio Beacon (Stopped at Location)
| Key / Input | Action |
| --- | --- |
| **`Tab` / `Shift+Tab`** or **`Left` / `Right`** / Gamepad LB/RB | Cycle nearby world interactables from left to right (announces name, direction, distance in meters) |
| **`Enter` / `Space` / `E`** / Gamepad South (A) | Ride to and interact with the selected world object |
| **`A` / `D`** / Left Stick | Manually ride Neha's bike left or right along the road |
| **`B`** | Toggle stereo audio beacon toward the selected target |
| **`H`** | Announce HUD status (day, time, location, energy, money, milk) |
| **`T`** | Announce current location, time of day, and target count |
| **`G`** | Go to the location Signpost to open the travel map |
| **`I`** / **`M`** / **`Q`** | Open or close Inventory / Map / Quests Book |
| **`N`** | Pitch the tent to sleep (when the tent upgrade is unlocked) |
| **`Escape`** / Gamepad East (B) | Open Pause / Settings menu |

### Bike Travel Controls
| Key / Input | Action |
| --- | --- |
| **`1` or `Space`** | Pause or toggle bike travel speed |
| **`2`** | Set travel speed to **Normal** |
| **`3`** | Set travel speed to **Fast** |
| **`C`** / Gamepad South (A) | Catch a passing road animal for +1 coin |
| **`H` or `R`** | Announce destination, travel speed, energy, and money |

### Menus, Tabs & Popups
| Key / Input | Action |
| --- | --- |
| **Arrow Keys** or **`Tab` / `Shift+Tab`** / D-Pad | Navigate buttons, toggles, items, quests, upgrades, or revealed map locations |
| **`Enter` / `Space`** / Gamepad South (A) | Activate focused control, buy item/upgrade, travel on map, confirm choice, or advance dialogue |
| **`[` / `]`** or **`Ctrl+Tab`** / Gamepad LB/RB | Switch Wood Panel tabs (Inventory, Map, Quests, Settings) or Upgrade categories (Bike / Farm) |
| **`Page Up` / `Page Down`** | Turn pages in Inventory or Quests, or jump between **groups** in the `Shift+F1` Browser |
| **`Home` / `End`** | Jump to first or last item in the current group/list |
| **`P`** *(in Milki's Cow Nook)* | Pet Milki to boost happiness |
| **`Delete` or `X`** *(in Inventory)* | Discard the selected discardable item |
| **`C`** *(in Quests Book)* | Read villager satisfaction / friendship meters |
| **`Escape`** / Gamepad East (B) | Close current menu, modal, receipt, or demo letter |

---

## `Shift+F1` Key List & Sound Cues Browser

Press **`Shift+F1`** anywhere to open the reference browser (the game pauses and your previous menu focus is restored when you close it):
- **`Up` / `Down`**: Browse entries within a group
- **`Page Down` / `Page Up`** *(or Gamepad RB / LB)*: Jump directly between **7 group headings**:
  1. Global and Screen Reader Shortcuts
  2. World Exploration and Audio Beacon
  3. Bike Travel Controls
  4. Menus, Tabs, and Popups
  5. **Sound Cues: UI and Menus** (11 game cues)
  6. **Sound Cues: Farm, Deliveries, and World** (14 game cues)
  7. **Sound Cues: Mod Audio Beacons** (4 synthesized mod cues)
- **`Enter`**: Preview/play the selected sound cue immediately (works even while the game is paused!)
- **`Escape`** or **`Shift+F1`**: Close and resume

---

## Adding Community Translations

MilkiDeliveryAccess automatically discovers additional languages from `BepInEx\plugins\MilkiDeliveryAccess\locales\` without recompiling:
1. Copy `locales/mod_en.json` to `locales/mod_<lang>.json` (e.g., `mod_ja.json`, `mod_es.json`) and set `"lang.english_name"` and `"lang.native_name"`.
2. Optionally copy `locales/game_th.json` keys into `locales/game_<lang>.json` to translate all 944 Demo game strings.
3. Save as **UTF-8 (without BOM)** and press **`F4`** in-game to cycle to your new language!

---

## Repository Layout & Building from Source

```text
MilkiDeliveryAccess/
├── src/
│   ├── MilkiDeliveryAccess.Core/       # netstandard2.1 — Prism ABI, Localization, Help/Browser, NavigationMath, Updater/Installer Engine
│   ├── MilkiDeliveryAccess.Demo/       # netstandard2.1 — BepInEx 5 + HarmonyX accessibility plugin for Demo (4694360)
│   ├── MilkiDeliveryAccess.Full/       # Planned Full-version edition guide (4259360)
│   └── MilkiDeliveryAccess.Installer/  # net6.0-windows — Accessible WinForms Installer & GitHub Updater
├── tests/
│   └── MilkiDeliveryAccess.Tests/      # net6.0 — Comprehensive xUnit test suite
├── locales/                            # mod_en.json, mod_th.json (287 keys), game_th.json (944 keys)
├── tools/                              # extract_game_strings.py, deploy_local.ps1, package_release.ps1
└── .github/workflows/                  # ci.yml & release.yml
```

### Build & Test Commands (.NET 6 SDK+)

```powershell
# Build Core, Installer, Tests, and (when local GameDir + BepInExDir exist) Demo mod
dotnet build MilkiDeliveryAccess.sln -c Release

# Run all unit & integration tests
dotnet test MilkiDeliveryAccess.sln -c Release

# Build in CI mode (no Steam game installation required)
dotnet build MilkiDeliveryAccess.sln -c Release -p:BuildMod=false

# Deploy locally into Steam Milki Delivery Demo for testing
.\tools\deploy_local.ps1

# Package release archives + SHA256SUMS.txt into dist\
.\tools\package_release.ps1
```

---

## License & Third-Party Notices

- **MilkiDeliveryAccess source code:** [MIT License](LICENSE)
- **PRISM (`v0.18.4`):** Mozilla Public License 2.0 (`MPL-2.0`) — <https://github.com/ethindp/prism>
- **BepInEx (`v5.4.23.6` LTS):** GNU Lesser General Public License v2.1 (`LGPL-2.1`) — <https://github.com/BepInEx/BepInEx> (bundles UnityDoorstop `4.6.0`, HarmonyX `2.9.0`, MonoMod `22.1.29.1`, Mono.Cecil `0.10.4`)

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for complete license details.
