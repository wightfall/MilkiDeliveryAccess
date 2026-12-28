# MilkiDeliveryAccess `v1.4.3`

[English](README.md) | [ภาษาไทย](README.th.md)

**MilkiDeliveryAccess** is a free, open-source screen reader accessibility mod (**Prism v0.18.4** + **BepInEx 5.4.23.6**) and accessible Windows installer/updater for ***Milki Delivery*** — making the cozy, mouse-driven countryside milk delivery adventure fully playable with keyboard, gamepad, screen readers, braille displays, world scanning, and spatial audio beacons.

> **Disclaimer:** MilkiDeliveryAccess is an unofficial fan-made accessibility project and is not affiliated with or endorsed by Blibloop, Doot, Zakku, Doot Tiny Games, or Wholesome Games Presents. No copyrighted game files or assets are distributed in this repository.

---

## Supported Editions

| Edition | Steam AppID | Status | Notes |
| --- | :---: | --- | --- |
| **Milki Delivery Demo** | `4694360` | **Supported (`v1.4.3`)** | Tested against Demo `1.0.5` (Unity `6000.0.71f1` Windows x64 Mono). Covers Nodoka Fields, all menus, dialogues, quests, cow care, shop, upgrades, map, travel, and demo letters. |
| **Milki Delivery (Full)** | `4259360` | **Planned** | Shared core architecture (`MilkiDeliveryAccess.Core`) and edition detection in the Installer are prepared for a future `MilkiDeliveryAccess.Full` plugin (including future Steamworks/achievement support if present). |

---

## Screen Reader & Assistive Technology Support

Powered by **[PRISM v0.18.4](https://github.com/ethindp/prism)** (`prism.dll` x64, Windows 10+ — no Visual C++ Redistributable or separate NVDA/JAWS client DLLs required):

- **NVDA** (speech + braille via local RPC)
- **JAWS** (speech + braille via COM)
- **Windows Narrator:** the mod does not speak through Narrator, it uses the Windows voice (OneCore) next to it
- **ZoomText**, **Sense Reader**, **ZDSR**, **PC-Talker**, **Boy PC Reader**, **System Access**, **Window-Eyes**
- **Automatic Fallback Speech Engines:** **Windows OneCore** and **Microsoft SAPI 5** when no dedicated screen reader is running
- **Thread-Safe Speech Queue & Smart Backend Probing:** Coalesces same-frame queued announcements using language-aware sentence joining so startup/transition/popup speech (such as the Demo welcome notice) is never cut off, and never calls `prism_backend_stop` on scene loads when a dedicated screen reader is already active.
- Press **`F5`** at any time in-game to reconnect right away if you start or restart your screen reader while playing. The mod also does this by itself within seconds for NVDA and JAWS. While NVDA is closed or still starting, the Windows voice speaks for it.

---

## Key Features (`v1.4.3`)

- **Steam Overlay Detection, `F8` Close Shortcut, Instant `Shift+Tab` Auto-Dismiss & Anti-Cutoff Speech (`v1.4.2`):** Detects Steam Overlay open/close in real time (`SteamOverlayMonitor`), speaks localized open/close announcements, lets you press **`F8`** to close Steam Overlay even while it captures Unity input, and — when **`EnableShiftTabNavigation`** is turned **On** — fires an instant atomic `Escape` pulse to auto-dismiss Steam Overlay (while blocking `Escape` from leaking into game menus), queues rapid follow-up `Shift+Tab`/`Tab` taps during close, heals stuck keys without phantom double-fires (`TabKeyRecoveryTracker`), and briefly holds/replays navigation speech across the dismiss pulse so screen readers never cut off utterances mid-sentence. Also adds the **`ShowStartupDemoNotice`** toggle in `F6` Mod Settings, stops Demo letter speech immediately on `Enter`/`Escape` dismiss, speaks `mod.loaded` first on startup, and restores `X of N` position readouts on Main Menu and EventSystem-focused screens.

- **Zero-Focus-Trap Full Keyboard & Gamepad Play + Auto-Recovery:** Fixes base-game Unity focus bugs (including empty Inspector `_selectables` arrays on Main Menu, Settings, and Credits; `ButtonToggle`, resolution dropdown double-apply, `SaveReset`, `Credits` icon buttons, and `DialogueUI` gamepad double-advance), makes mouse-only `Clickable` controls accessible, guards menu closing animations (`MenuTransition`), re-announces reopened mailbox/demo letters cleanly, automatically recovers null/inactive/off-screen focus after closing overlays or returning from Steam Overlay / `Alt+Tab`, and suppresses repeated speech/logs on single-item lists and boundaries.
- **Controller Plug/Unplug Announcements & Adaptive Controller vs. Keyboard Help & Prompts (`v1.4.1`):** Listens to Unity's `InputSystem.onDeviceChange` to announce controller connection and disconnection cleanly in English and Thai (deduplicating paired `Added`/`Reconnected` and `Disconnected`/`Removed` events and formatting friendly controller names), and automatically adapts all context-sensitive help, shortcut lists, settings hints, and spoken prompts between **Controller** and **Keyboard** controls (e.g., speaking `Select`, `LT+Select`, `RT+Select`, `A`, `B`, `D-Pad`, `LB`/`RB` while using a controller, and switching immediately back to keyboard keys like `F1`, `Shift+F1`, `F6`, `Enter`, `Escape` whenever any keyboard key is pressed — or when the last controller disconnects — until the controller is used again, with stick-drift protection).
- **Button-Safe Arrow-Key Line Reading & Unified Popup Navigation (`v1.4.1`, `ArrowKeyLineReading`):** Pure **Dialogue** uses **`Up` / `Down`** (and **`Home` / `End`**) to read line by line or repeat a single-line dialogue while `Enter`/`Space` advances normally. On **all button-bearing popups** (**Interaction Popup**, **Demo Letters**, **Delivery Receipt**, **End of Day Summary**, and **Milk Results**), `PopupLineAndButtonNavigator` models the popup cleanly as `[read-only text lines...] + [real interactive buttons...]` with initial focus on Button 0 (`OK` / `Nice!` / `Got it!` / `Buy` / `Close` / `Sleep` / `Discord`), so `Up`/`Down`/`Home`/`End` walk seamlessly across both text lines and real buttons, `Tab`/`Left`/`Right` jump directly between real buttons (always confirming single-button OK popups), **`Enter` on a read-only text line re-reads that line safely and NEVER fires a button or deducts coins**, **`Enter` on a real button invokes ONLY that exact focused button** (with `InputSystemUIInputModule.submit` detached so `Nevermind` can never double-fire `Buy`), and turning **`AnnouncePositions`** Off dynamically hides both `Line X of Y` and `X of Y` across every popup and dialogue. Toggleable in `F6` Mod Settings (On by default; turning Off restricts arrows to buttons only).
- **Zero-Cutoff Queued Event Speech & Post-Bridge Map Hardening (`v1.4.0`):** All event-driven travel and popup announcements (travel departure, crossing road animals, road passing objects, first line of newly opened dialogues, interaction popups, delivery receipts, night summaries, milk results, autosaves, and day-state transitions) queue cleanly (`SpeechPriority.Queued`, `interrupt: false`) so NVDA reads both travel departure and road animal cues without cutoffs. Also clears opening-hotkey text bleed (`I`, `M`, `Q`, `G`, `E`, and Thai layout equivalents) on every screen/panel/overlay transition, defaults **`AnnounceFirstLetterNoMatch`** to `Off` (subtle `UiBoundary` tick only), replaces placeholder `TODO` / unfinished Biome 2 map names with localized fallbacks (`B2_Shop` labeled `Undiscovered (Forest)`), guards `MapDescriptionPanel` against missing Biome 2 character data, fixes blocked-path and `delivery ready` milk-count checks, formats `InteractionChoice` button costs with units, guards `Panel - Ending`'s 9-second reveal against accidental early `Enter`, and reads both page number and first item when flipping Inventory pages.
- **First-Letter & Thai/Unicode Type-Ahead Navigation (`FirstLetterNavigation`):** Type any English (`A–Z`, `0–9`), Thai (including leading vowels `เ/แ/โ/ใ/ไ` in natural keyboard order and combining vowel/tone marks), or Unicode character to jump directly to matching items across **every** menu, panel, and overlay (Main Menu, Settings, Credits, Save Reset modal, Demo Notice, Pause Menu, Interaction Popup, Inventory, Map, Quests, Upgrades, Shop, Cow Nook & food picker, `Shift+F1` Help Browser, `F6` Mod Settings, and `F7` World Scanner). Repeat a single letter to cycle matching items, or type multiple characters within 550 ms for prefix search. Respects `WrapMenus` (plays `UiWrap` on wrap, `UiBoundary` on clamp/edge). Toggleable in `F6` Mod Settings.
- **Per-Hook Fault-Tolerant Harmony Patching (`PatchHealthReport`):** Applies every Harmony hook individually inside isolated `try/catch` blocks so a changed or removed method in a future Demo/Full game update never aborts the entire mod. Logs a concise startup patch health summary to `LogOutput.log`, announces a localized warning (`mod.partial_patches_warning`) if any hook fails, guards every patch callback against runtime exceptions, and isolates each subsystem inside `Update()`/`LateUpdate()` so healthy accessibility features (speech, `F1`, `Shift+F1`, `F6`, and working screens) remain active.
- **Quest Rewards Received, Floating Resource FX & Visual-Only Cues:** Independently configurable toggles for exact **quest rewards received** (`AnnounceQuestRewards` — logged into `BufferCategory.Quests`), **floating resource gains/losses** (`AnnounceResourceChanges` — coins, energy, items, villager trust, deduplicated against receipts/shop buys), and **visual-only HUD & world indicators** (`AnnounceVisualCues` — auto-save, riding-to-target, low-energy slow speed, approaching destination, affordable / cannot-afford / locked / maxed badges, daily resource availability / already collected, Milki cow ready / fed / petted flags, unread mailbox, delivery ready, quest available / ready to turn in, tent unlocked, new item / quest update badges, and broken machine / broken path repair).
- **Grouped Mod Settings Menu (`F6`) with Granular Speech & Cue Toggles:** Adjust all **46** mod settings across **4 organized groups** (**47** menu items / **51** tree nodes including 2-step **Reset All Settings to Default**) with concise EN/TH descriptions for every setting and live 5% audio cue previews. Includes **`ShowStartupDemoNotice`** (toggle whether the Demo welcome dialog appears each time the game starts; dismissing any Demo letter via `Enter` or `Escape` immediately stops remaining letter speech and speaks the Main Menu). Control speech verbosity independently via **`AnnounceRoles`**, **`AnnouncePositions`**, **`AnnounceModDescriptions`**, **`AnnounceModHints`**, **`AnnounceGameDescriptions`**, **`AnnounceQuestRewards`**, **`AnnounceResourceChanges`**, and **`AnnounceVisualCues`** (in addition to `AutoReadTooltips` and the `ConciseSpeech` master shorthand) — saved to BepInEx config only when a value actually changes (with automatic migration from legacy `AnnounceRolesAndPositions`).
- **Gameplay-Only Categorized Message Buffer:** Replaces the old `F3` 30-message raw speech history with a dedicated **6-category** gameplay message log (`All Messages`, `Dialogue`, `Quests`, `Deliveries`, `Travel`, `Time and Status`; default 200 messages/category, independent per-category cursors, never logs menu navigation!). Review messages anytime during gameplay with **`,` / `.`** (`Shift` for first/last), switch categories with **`[` / `]`** (`Shift` for first/last), or use the **Controller Right Stick** (`LT + Right Stick` for first/last). Toggleable via **`BufferEnabled`** in `F6` Mod Settings.
- **Map Directions & Routes (`v1.4.3`):** While you are stopped at a location, every other place on the map says which way it lies (for example `to the northeast`). Places that are not next to you say how many trips away they are, where to go first, and whether part of the way needs better tires.
- **More Spoken Detail (`v1.4.3`):** Characters with something new to say are marked `has something to say`, waking up speaks the day number, upgrade and interaction costs say how much you have, and the mod tells you if your settings could not be saved.
- **Nothing Gets Lost (`v1.4.3`):** `Tab` pressed several times while the game freezes for a moment still counts every press, and `Enter` or `Space` pressed after it still goes to the button you moved to. With `EnableShiftTabNavigation` on, `Tab` or `Shift+Tab` pressed right after `Shift+Tab`, while the Steam Overlay is still opening or closing, also counts exactly once and in the right direction. Dialogue, letters, popups and tutorial bubbles that open while you are away are read when you come back. Money, items, rewards and notices that arrive while you are in the Steam Overlay, another window or a mod menu are kept in the message buffer. After NVDA or JAWS restarts, the mod reconnects by itself.
- **Universal `Home` / `End` Menu Navigation:** Jump straight to the first or last item across **every** menu and list (Main Menu, Settings, Save Reset modal, Credits, Demo Notice, Pause Menu, Inventory, Map, Quests, Upgrades, Shop, Interaction Popup, Cow Nook, `Shift+F1` Help Browser, `F6` Mod Settings, `F7` World Scanner, and stopped world targets).
- **Natural In-Game Volume Presets:** Announces the game's 3-bar Music and Sound Effects settings using localized preset names matching their actual mixer levels (`[-80, -10, 0, +10] dB`): **Muted**, **Low**, **Normal** *(default)*, and **Loud** (`ปิดเสียง`, `เบา`, `ปกติ`, `ดังมาก` in Thai), appending `X of 3` only when `AnnouncePositions` is enabled.
- **Interactive World Scanner (`F7`):** Scan and announce nearby world objects with **5 category filters** (`All Objects`, `NPCs and Deliveries`, `Resources`, `Shops and Stations`, `Travel and Exits`), quest/delivery tags, distance & direction, proper singular/plural phrasing (`1 object` vs `N objects`) with zero duplicate readout when only one object (or nearest == selected) is present, and optional position hiding.
- **Group-Heading Tree Navigation (`Shift+F1` & `F6`):** Clean screen-reader-friendly heading navigation where `Page Down` / `Page Up` (or Gamepad `RB` / `LB`) always land on **Group Headings** (reading only the group name and item count), `Down` enters the first item, and `Up` from the first item returns to the heading.
- **Interactive Key List & Sound Cues Browser (`Shift+F1`):** Pauses the game cleanly and lets you browse 7 groups — 4 shortcut groups plus **all 25 game `ESoundName` sound cues** and **7 synthesized mod audio cues** (**32 cues total**). Preloads unloaded Unity `AudioClip` data (`LoadAudioData()`) and PCM peak-normalizes all 25 game cue previews so every single cue plays clearly on the very first press! Respects `AnnouncePositions`, `AnnounceModDescriptions`, and `AnnounceModHints` independently. Disable **Announce Sound Cue Preview** in `F6` Mod Settings to hear pure sound cues without `"Playing sound cue"` speech talking over them.
- **Global Menu Wrapping Toggle (`WrapMenus`):** Configure whether lists, menus, tabs, Map, Inventory, Quests, Shop, Upgrades, Cow Nook, `Shift+F1`, `F6` Mod Settings, `F7` World Scanner, and the **Gameplay Message Buffer** wrap around edges (playing **`UiWrap`**) or stop cleanly (playing **`UiBoundary`**).
- **Spatial Stereo Audio Beacon & 7 Per-Cue Volumes:** Dedicated `_uiSource`, `_beaconSource`, and `_previewSource` channels (peak-normalized to `0.90–0.92` with rich harmonic envelopes & `ignoreListenerVolume = true`) covering `BeaconTarget`, `BeaconArrival`, `UiBoundary`, `NotificationPing`, **`UiWrap`**, **`UiActivate`**, and **`UiClose`** — with automatic game-SFX detection so `UiActivate` and `UiClose` NEVER double-play over built-in game clicks or close sounds! Independent **Master** (`85%` default) and per-cue enable toggles and 5% volume sliders.
- **Full Coverage Polish:** Announces the Day 2+ bike travel fast-forward tutorial bubble, quest rewards (`Reward: ...`), accurate Quests Book pagination (`Page X of N` with boundary tick), empty-quest crash guard on `QuestsUI.Refresh`, night-unusable interactable indicator (`Unavailable at night`), accurate Map travel duration (`1 hour` / `2 hours`), exhaustion pass-out notice and Milki cow happiness on Night Summary, persistent in-game `AutoEnableAutoClickAnimals` / `IsBigCursor` settings across scene loads, path-unblocked announcements, and HUD unread quest / new item badges.
- **Opt-In Debug Test Commands (`EnableDebugCommands`):** Off by default; enable in `F6` Mod Settings or config for file-driven (`debug_commands.txt` -> `debug_command_result.txt`) and `F9` / `Shift+F9` verification of hard-to-reach screens, letters, day states, road events, and cue audits.
- **Context-Sensitive Help (`F1`):** Speaks exact, localized controls (including `Home`/`End` across all 16 menu screens and Gameplay Message Buffer shortcuts) across all **26** `ScreenId` states (22 game/loading/transition screens + `HelpBrowser`, `ModSettings`, `WorldScanner`, `Unknown`).
- **Bilingual English & Thai Plain-Text `.txt` Localization (`F4`):** Includes **766** mod & installer UI strings (`mod_en.txt` / `mod_th.txt`, including full `.gamepad` adaptive help and prompt variants) and a complete **944 / 944** natural Thai translation of *Milki Delivery Demo*'s English game text (`game_th.txt`), with language-aware punctuation (zero accidental `..` in English; space-joined with zero stray ASCII `.` in Thai and other non-ASCII-period scripts).
- **Single-File Standalone Windows Installer & GitHub Updater:** Distributed as a lightweight ~**2 MB** single-file **`MilkiDeliveryAccess-Installer-v1.4.3-win-x64.exe`** on GitHub Releases (framework-dependent `.NET 6+ Windows Desktop Runtime` with automatic `<RollForward>Major</RollForward>` to .NET 6/8/9/10; embeds `prism.dll` extracted once to `%LOCALAPPDATA%\MilkiDeliveryAccess\native\prism-0.18.4\` and EN/TH locales — no `.zip` extraction required!). Bilingual (EN/TH) WinForms app with clean screen-reader focus (uses `QuietRichTextBox` to suppress `.NET 6+` `RichTextBox.OnGotFocus` UIA `MostRecent` speech cutoffs on NVDA/JAWS/Narrator, crisp deterministic `Tab`/`Shift+Tab` order, zero duplicate Release Notes buttons), GitHub-style **Markdown-formatted Release Notes** with a keyboard-accessible **Detected Links** list, automatic Steam library & registry detection, **SHA-256 package checksum verification**, running-game protection, two-pass Zip Slip validation, local `.zip` install, safe config-preserving uninstall, automatic fresh-install `BepInEx.cfg` disk-logging setup, and `F1` help.

---

## Installation

### Option 1: Accessible Windows Installer (Recommended — Single `.exe`)
1. Download **`MilkiDeliveryAccess-Installer-v1.4.3-win-x64.exe`** directly from [GitHub Releases](https://github.com/wightfall/MilkiDeliveryAccess/releases) — no `.zip` extraction required! Distributed as a lightweight ~**2 MB** framework-dependent single-file `.exe` (`--self-contained false`, `<RollForward>Major</RollForward>`) with embedded `prism.dll` and EN/TH locales — requires **`.NET 6+ Windows Desktop Runtime`** (automatically rolls forward to .NET 6, 8, 9, or 10 if already installed).
2. Run **`MilkiDeliveryAccess-Installer-v1.4.3-win-x64.exe`** *(optional flags: `--check-updates`, `--no-update-check`)*.
3. On startup, the installer pre-detects your Steam *Milki Delivery Demo* installation and places focus straight in the **Game Folder** textbox with zero speech cutoff or double-reading (press **`Alt+B`** to browse for a custom/DRM-free folder). When a newer GitHub release is detected, focus moves automatically into the **What's New & Update Status** panel so screen reader users immediately hear the clean, formatted highlights.
4. Press **`Alt+V`** (**View Full Release Notes**, inside *What's New & Update Status*) for GitHub-style styled release notes with zero raw Markdown symbols plus a keyboard-accessible **Detected Links** list (**Enter** or double-click to open, **`Alt+C`** to copy).
5. Press **`Alt+I`** (**Install / Update Mod**) to download and install the latest release from GitHub, or **`Alt+Z`** (**Install from Local Zip...**) for offline packages.
   - Upgrading preserves your user config files (when *Preserve user configuration files* is checked), automatically migrates legacy `AnnounceRolesAndPositions` to the new separate toggles, and removes superseded legacy `.json` locale files tracked by `install-manifest.json`.
   - On fresh installs (when `BepInEx\config\BepInEx.cfg` does not exist yet), the installer seeds minimal `[Logging.Disk]` settings with `WriteUnityLog = true` without overwriting any existing user config.
6. Press **`Alt+G`** (**Launch Game**) to play! Press **`F1`** inside the installer for all installer shortcuts, or **`Alt+L`** to switch between English and Thai.

### Option 2: Manual Installation
1. Download `MilkiDeliveryAccess-Demo-v1.4.3-win-x64.zip` from [GitHub Releases](https://github.com/wightfall/MilkiDeliveryAccess/releases).
2. Extract the archive directly into your *Milki Delivery Demo* root folder (the folder containing `MilkiDelivery.exe`), so that `winhttp.dll`, `doorstop_config.ini`, and `BepInEx\plugins\MilkiDeliveryAccess\` sit beside `MilkiDelivery.exe`.
   - *(Optional for diagnostics)* Copy `BepInEx\config\BepInEx.cfg.recommended` to `BepInEx\config\BepInEx.cfg` if you do not already have a `BepInEx.cfg` (or set `WriteUnityLog = true` under `[Logging.Disk]`).
3. Launch the game. You will hear *"Milki Delivery Access loaded..."* queued cleanly without cutting off the Demo welcome notice.

---

## Controls & Shortcuts

### Global & Screen Reader Shortcuts
| Key / Input | Action |
| --- | --- |
| **`F1`** / Gamepad **`Select`** *(or `L3 + R3`)* | Speak context-sensitive help for the current screen (26 screens covered; automatically adapts between Keyboard and Controller prompts) |
| **`Shift+F1`** / Gamepad **`LT + Select`** | Open or close the **Key List & Sound Cues Browser** |
| **`F2`** / Gamepad **`R3`** | Repeat the last spoken announcement |
| **`F4`** | Switch language (**English** / **ไทย** / any external locale; also available on controller via `RT + Select` → Language) |
| **`F5`** | Reconnect the screen reader now (after a restart of NVDA or JAWS the mod also reconnects by itself within seconds) |
| **`F6`** / Gamepad **`RT + Select`** | Open or close the **Mod Settings** menu |
| **`F7`** / Gamepad **`X`** *(while stopped at a location)* | Open the **World Scanner** for nearby objects |
| **`F8`** | Close **Steam Overlay** if open (works even while Steam Overlay captures input), or reset stuck keys and re-announce the current screen |
| **`Control`** / Gamepad **`L3`** | Stop current speech immediately and clear queued announcements |

### World Exploration, Scanner & Audio Beacon (Stopped at Location)
| Key / Input | Action |
| --- | --- |
| **`Left` / `Right` Arrows**, **`Tab`**, or **`Home` / `End`** / Gamepad **D-Pad Left/Right** or **`LB` / `RB`** | Cycle nearby world interactables from left to right, or jump to the leftmost/rightmost target (Steam-Overlay-safe; announces name, direction, distance in meters, night availability) |
| **`F7`** / Gamepad **`X`** | Open the interactive **World Scanner** overlay / hear area summary & nearest object |
| **`Page Up` / `Page Down`** or **`[` / `]`** / Gamepad **`LB` / `RB`** *(in Scanner)* | Switch World Scanner filter category (`All`, `NPCs & Deliveries`, `Resources`, `Shops & Stations`, `Travel & Exits`) |
| **Arrow Keys**, **`Tab`**, or **`Home` / `End`** / Gamepad **D-Pad / Left Stick** *(in Scanner)* | Step through filtered World Scanner targets without conflicting with the Gameplay Message Buffer |
| **`,` / `.`** *(Comma / Period)* or **Controller Right Stick Up / Down** | Review previous or next message in the active **Gameplay Message Buffer** category *(gameplay only)* |
| **`[` / `]`** or **Controller Right Stick Left / Right** | Switch active **Gameplay Message Buffer** category *(gameplay only)* |
| **`Shift+,` / `Shift+.`**, **`Shift+[` / `Shift+]`**, or **LT + Right Stick** | Jump to the first or last message or category in the **Gameplay Message Buffer** *(gameplay only)* |
| **`Enter` / `Space` / `E`** / Gamepad South (**`A`**) | Ride to and interact with the selected world object |
| **`A` / `D`** / **Left Stick** | Manually ride Neha's bike left or right along the current location's road (WorldStop only; stops cleanly on release and announces road edges and passing interactables; bike travel between locations is auto-ridden with `1`/`2`/`3` or `X`/`LB`/`RB` speed controls) |
| **`B`** / Gamepad **`LT + X`** *(or `Y` in Scanner)* | Toggle stereo audio beacon toward the selected target |
| **`H`** / Gamepad **`Y`** | Announce HUD status (day, time, location, energy, money, milk) |
| **`T`** / Gamepad **`LT + Y`** | Announce current location, time of day, and target count |
| **`G`** / Gamepad **`RT + Y`** | Go to the location Signpost to open the travel map |
| **`I`** / **`M`** / **`Q`** *(or Gamepad **`Start` / `B`** then **`LB` / `RB`**)* | Open Inventory / Map / Quests Book *(press `Escape` to close when `FirstLetterNavigation` is On; `I`/`M`/`Q` also close when Off)* |
| **`N`** / Gamepad **`RT + X`** | Pitch the tent to sleep (when the tent upgrade is unlocked) |
| **`Escape`** / Gamepad East (**`B`**) or **`Start`** | Open Pause / Settings menu |

### Bike Travel Controls
| Key / Input | Action |
| --- | --- |
| **`1` or `Space`** / Gamepad **`X`** | Pause or toggle bike travel speed |
| **`2`** / Gamepad **`LB`** | Set travel speed to **Normal** *(Controller `LB` steps speed down: Fast → Normal → Paused)* |
| **`3`** / Gamepad **`RB`** | Set travel speed to **Fast** *(Controller `RB` steps speed up: Paused → Normal → Fast)* |
| **`C`** / Gamepad South (**`A`**) | Catch a passing road animal for +1 coin *(not needed while auto click on animals is on, which is the default)* |
| **`H` or `R`** / Gamepad **`Y`** | Announce destination, travel speed, energy, money, time of day, and milk bottles |
| **`T`** / Gamepad **`LT + Y`** | Announce the day, time, where you are riding to, energy, money, and milk while traveling |

### Menus, Tabs & Popups
| Key / Input | Action |
| --- | --- |
| **Arrow Keys** or **`Tab`** / **D-Pad or Left Stick** | Navigate buttons, toggles, items, quests, upgrades, or revealed map locations *(optional `Shift+Tab` is OFF by default for Steam Overlay; enable in `F6` Mod Settings if desired)* |
| **Letters / Digits** *(A–Z, 0–9, Thai, Unicode)* | First-letter cycling & 550 ms multi-character prefix type-ahead across menus, lists, `Shift+F1`, `F6`, and `F7` *(when `FirstLetterNavigation` is On; use `Escape` to close menus instead of `I`/`M`/`Q`)* |
| **`Enter` / `Space`** / Gamepad South (**`A`**) | Activate focused control, buy item/upgrade, travel on map, confirm choice, toggle setting, or advance dialogue |
| **`Left` / `Right`** *(or D-Pad / Left Stick Left / Right, in Mod Settings)* | Adjust volume sliders in **5%** steps (with instant live cue preview), flip toggles, or cycle choices |
| **`[` / `]`** or **`Ctrl+Tab`** / Gamepad **`LB` / `RB`** | Switch Wood Panel tabs (Inventory, Map, Quests, Pause Menu) or Upgrade categories (Bike / Farm). On keyboard layouts where `[` and `]` type letters, such as Thai, use **`Ctrl+[`** / **`Ctrl+]`** |
| **`Page Up` / `Page Down`** | Turn pages in Inventory or Quests *(keyboard only)*, or *(also Gamepad `LB` / `RB`)* jump directly to **Group Headings** in `Shift+F1` (`LT+Select`) and `F6` (`RT+Select`) Mod Settings |
| **`Home` / `End`** | Jump directly to the first or last item/control/heading across **all** menus, modals, lists, overlays, and stopped world targets |
| **`Ctrl+P`** *(or `P` when not matching a row)* / Gamepad **`Y`** *(in Cow Nook)* | Pet Milki to boost happiness |
| **`Left` / `Right`** or **`+` / `-`** *(on a food slot in Cow Nook)* | Change the food quantity. On keyboard layouts where `=` and `-` type letters, such as Thai, use **`Ctrl+=`** / **`Ctrl+-`** |
| **`Delete` or `Ctrl+X`** *(or bare `X` when `FirstLetterNavigation` is Off)* / Gamepad **`X`** *(in Inventory)* | Discard the selected discardable item |
| **`Ctrl+H`** / **`Y`** *(Inventory, Shop, Upgrades)* · **`Ctrl+C`** / **`Y`** *(Quests)* · **`Ctrl+B`** / **`Y`** *(Scanner)* | Announce upgrade stats (or wallet in Shop/Upgrades) / read villager friendship meters / toggle audio beacon without colliding with first-letter typing *(bare `H`/`C`/`B` still work when `FirstLetterNavigation` is Off)* |
| **`Escape`** / Gamepad East (**`B`**) *(or **`Start`** on Pause)* | Close current menu, modal, overlay, receipt, or demo letter |

---

## Group-Heading Navigation (`Shift+F1` Browser & `F6` Mod Settings)

Both **`Shift+F1`** (Key List & Sound Cues Browser) and **`F6`** (Mod Settings) pause the game cleanly, preserve your previous focus on close, and share the exact same accessible **Group-Heading tree navigation**:

1. **Opens on Group 1 Heading** (announces only the group name and how many items/settings it contains).
2. **`Page Down` / `Page Up`** *(or Gamepad RB / LB)*: **Always** jumps straight to the next or previous **Group Heading** (reading only the group name + item count — never dumping the first entry underneath automatically).
3. **`Down Arrow`**: From a Group Heading, enters **item 1** of that group; steps sequentially through items; from the last item of a group, lands on the **next Group Heading**.
4. **`Up Arrow`**: Steps backward through items; from **item 1**, returns **back to that Group Heading**; from a Group Heading, lands on the **last item of the previous group**.
5. **`Home` / `End`**: Jumps to the first Group Heading / last item of the last group.
6. **Wrapping (`WrapMenus`)**: Wraps cleanly when enabled, or stays on the edge and plays the `UiBoundary` tick when disabled.

### `Shift+F1` Groups (7 Groups — 32 Playable Sound Cues)
1. Global and Screen Reader Shortcuts *(9 shortcuts)*
2. World Exploration, Scanner, Message Buffer, and Audio Beacon *(16 shortcuts)*
3. Bike Travel Controls *(6 shortcuts)*
4. Menus, Tabs, and Popups *(10 shortcuts — includes arrow-key line reading and first-letter & type-ahead navigation)*
5. **Sound Cues: UI and Menus** *(11 game `ESoundName` cues — preloaded via `LoadAudioData()` & PCM peak-normalized)*
6. **Sound Cues: Farm, Deliveries, and World** *(14 game `ESoundName` cues — preloaded via `LoadAudioData()` & PCM peak-normalized)*
7. **Sound Cues: Mod Audio Beacons and UI Cues** *(7 synthesized mod cues: `BeaconTarget`, `BeaconArrival`, `UiBoundary`, `NotificationPing`, **`UiWrap`**, **`UiActivate`**, **`UiClose`**)*

> **Tip:** To listen to sound cues cleanly without speech talking over them, open **`F6` Mod Settings → General and Speech → Announce Sound Cue Preview** and set it to **Off**.

### `F6` Mod Settings (4 Groups — 46 Settings + Reset = 47 Items / 51 Tree Nodes)
Every single setting includes a concise localized description (controlled by **`AnnounceModDescriptions`**), and config writes only occur when a value actually changes (logging the exact setting ID and new value).
1. **General and Speech (21):** `Language`, **`ShowStartupDemoNotice`** *(default On — toggle whether the Demo welcome notice dialog appears each time the game starts; turn Off to go straight to Main Menu on launch)*, `InterruptOnNavigation` *(default On)*, `AnnounceSoundCuePreview` *(On)*, `AutoReadTooltips` *(On)*, `AutoReadScreenTransitions` *(On)*, **`AnnounceRoles`** *(On — control types like `button`, `toggle`, `dropdown`, `tab`)*, **`AnnouncePositions`** *(On — ALL `X of Y`, `group X of Y`, `page X of Y`, `Target X of Y`, `Message X of Y`, `category X of 6`, and `2 of 3` volume steps)*, **`AnnounceModDescriptions`** *(On — descriptions in `F6` & `Shift+F1`)*, **`AnnounceModHints`** *(On — key usage hints like `"Press Enter to listen"`, `"Press Down arrow to browse items"`)*, **`AnnounceGameDescriptions`** *(On — in-game flavor & effect descriptions for items, upgrades, quests, food, and popups; separate from `AutoReadTooltips`)*, **`AnnounceQuestRewards`** *(On — exact coins/items/upgrades received on quest completion, logged to `Quests` buffer)*, **`AnnounceResourceChanges`** *(On — floating resource gains & losses for coins, energy, items, and villager trust)*, **`AnnounceVisualCues`** *(On — visual-only HUD & world indicators: auto-save, riding-to-target, low-energy slow speed, approaching destination, affordability/locked/maxed badges, cow/mailbox/NPC flags, tent unlocked, repair indicators)*, `AnnounceTravelMilestones` *(On)*, `TravelMilestoneMeters` *(25 / **50** / 100 m)*, `AutoEnableAutoClickAnimals` *(On)*, `ConciseSpeech` *(Off — quick shorthand omitting descriptions, hints, roles, and positions)*, `EnableShiftTabNavigation` *(**Off** — Steam Overlay safe)*, `DebugLogging` *(Off)*, **`EnableDebugCommands`** *(**Off** — opt-in `F9` / `debug_commands.txt` test runner)*.
2. **Menus, Wrapping, Scanner, and Message Buffer (8):** `WrapMenus` *(On)*, **`FirstLetterNavigation`** *(On — A–Z, 0–9, Thai & Unicode first-letter cycling and 550 ms type-ahead across menus, lists, and overlays)*, **`AnnounceFirstLetterNoMatch`** *(**Off** — speak `"No item starting with X"` when unmatched; when Off, plays only the subtle `UiBoundary` tick)*, **`ArrowKeyLineReading`** *(**On** — `Up`/`Down`/`Home`/`End` line-by-line reading & single-line repeat in Dialogue, Demo Letters, Delivery Receipt, Night Summary, Milk Results, and Interaction Popups)*, `ScannerEnabled` *(On)*, `ScannerCategory` *(All / NpcAndDelivery / Resources / ShopAndStations / TravelAndExits)*, `AutoAnnouncePassingObjects` *(On)*, **`BufferEnabled`** *(On — Gameplay Message Buffer & shortcuts)*.
3. **Audio and Sound Cue Volumes (17):** `MasterCueVolume` *(**85%**, 5% steps)*, `BeaconEnabled` *(On)*, `BeaconTargetEnabled` *(On)* & `BeaconTargetVolume` *(**80%**)*, `BeaconArrivalEnabled` *(On)* & `BeaconArrivalVolume` *(**90%**)*, `UiBoundaryEnabled` *(On)* & `UiBoundaryVolume` *(**80%**)*, **`UiWrapEnabled`** *(On)* & **`UiWrapVolume`** *(**80%**)*, **`UiActivateEnabled`** *(On)* & **`UiActivateVolume`** *(**75%**)*, **`UiCloseEnabled`** *(On)* & **`UiCloseVolume`** *(**75%**)*, `NotificationPingEnabled` *(On)* & `NotificationPingVolume` *(**90%**)*, `GameCuePreviewVolume` *(**90%**)* — all peak-normalized (`0.90–0.92`) on dedicated audio sources (`_uiSource`, `_beaconSource`, `_previewSource`). Effective mod cue volume is `cueEnabled ? MasterCueVolume * cueVolume : 0` (beacon cues also require `BeaconEnabled`). `UiActivate` and `UiClose` automatically check whether `SoundsManager.PlaySound` already fired during activation/close so they NEVER double-play over built-in game sound effects. Adjusting any audio control immediately plays a live preview at the new volume.
4. **Reset (1):** **Reset All Settings to Default** — requires pressing **Enter twice** (2-step confirmation) to reset every setting to default and switch language back to English. Moving away cancels the pending confirmation.

---

## Gameplay Message Buffer

The old `F3` 30-message raw speech history has been replaced with a **gameplay-only categorized Message Buffer** (up to **200** messages per category, consecutive duplicates suppressed per category, cleared when returning to `Menu - Main`). **Menu navigation, buttons, settings, tooltips, and overlays are never recorded** — only meaningful gameplay events!

### Categories (6 — independent review cursor per category)
1. **`All Messages`** — chronological feed of every gameplay message across categories
2. **`Dialogue`** — NPC, Neha, Milki, shop, and tutorial dialogue lines + in-game mailbox letters
3. **`Quests`** — quest starts, step updates, and completions
4. **`Deliveries`** — delivery receipts, friendship gains, shop & upgrade purchases, milk production, Milki happiness level-ups
5. **`Travel`** — departures, arrivals, distance milestones, road animal spawns/catches, road interactables, passing objects, Day 2+ fast-forward tutorial bubble
6. **`Time and Status`** — new day / time-of-day transitions, night summary recaps, low-energy / pass-out warnings

### Controls *(Active only during gameplay when `BufferEnabled` is On)*
| Action | Keyboard | Controller |
| --- | --- | --- |
| Previous / Next message | **`,` / `.`** *(Comma / Period)* | **Right Stick Up / Down** |
| First / Last message | **`Shift+,` (`<`) / `Shift+.` (`>`)** | **`LT` + Right Stick Up / Down** |
| Previous / Next category | **`[` / `]`** | **Right Stick Left / Right** |
| First / Last category | **`Shift+[` (`{`) / `Shift+]` (`}`)** | **`LT` + Right Stick Left / Right** |

> Respects `WrapMenus` (plays **`UiWrap`** when wrapping, **`UiBoundary`** when clamped) and `AnnouncePositions` (hides `Message X of Y` and `category X of 6` when disabled). Use **`F2`** anytime to repeat the very last spoken announcement.

---

## `F7` World Scanner

Press **`F7`** while stopped at a location to open the World Scanner and hear a summary of objects in the active filter category plus the nearest object (including `quest available` and `delivery ready` tags):
- **Categories (5):** `All Objects`, `NPCs and Deliveries`, `Resources`, `Shops and Stations`, `Travel and Exits`.
- **`Page Up` / `Page Down`** or **`[` / `]`**: Switch filter category.
- **Arrow Keys**, **`Tab`**, or **`Home` / `End`** *(inside overlay)*: Cycle filtered targets (or jump to first/last), respecting `WrapMenus` and playing `UiWrap` / `UiBoundary`. While stopped outside the overlay, use **`Left` / `Right`**, **`Tab`**, or **`Home` / `End`**.
- **`Enter` / `Space`**: Select, ride to, and interact with the chosen object.
- **`Ctrl+B`** *(or bare `B` when `FirstLetterNavigation` is Off)*: Toggle the stereo audio beacon toward the selected object.
- **`Escape` / `F7`**: Close the scanner overlay and restore focus.

---

## Plain-Text `.txt` Localization & Community Translations

Starting in **`v1.1.0`**, all canonical localization files use a clean, human-editable **plain-text `.txt`** format stored in `BepInEx\plugins\MilkiDeliveryAccess\locales\` (and embedded in `MilkiDeliveryAccess.Core` for built-in EN/TH):

- `locales/mod_en.txt` — **766** mod & installer UI strings (English, including `.gamepad` adaptive prompt variants)
- `locales/mod_th.txt` — **766** mod & installer UI strings (Thai, including `.gamepad` adaptive prompt variants)
- `locales/game_th.txt` — **944** *Milki Delivery Demo* game text translations (Thai)

### Format & Escaping Rules
- **Encoding & Line Endings:** **UTF-8 without BOM**, Unix **LF** (`\n`) line endings.
- **Comments & Blank Lines:** Empty lines and lines whose trimmed start is `#` are ignored.
- **Entries:** `<escaped-key> = <escaped-value>` (the parser splits on the **first unescaped `=`**, trims unescaped ASCII spaces/tabs around `=` and line edges, then unescapes).
- **Supported Escape Sequences:**

| Escape | Meaning | Notes |
| :---: | --- | --- |
| `\\` | Backslash `\` | Always escape literal backslashes |
| `\n` | Line feed (LF) | Multi-line game strings stay on one `.txt` line |
| `\r` | Carriage return (CR) | Preserved losslessly if present |
| `\t` | Tab | Preserved losslessly if present |
| `\=` | Literal `=` | Prevents splitting on `=` inside keys/values |
| `\#` | Literal `#` | Required if a key starts with `#` (and escaped throughout) |
| `\s` | Literal space `' '` | Emitted **only** for leading/trailing spaces so they survive trimming |

### Adding a New Language
1. Copy `locales/mod_en.txt` to `locales/mod_<lang>.txt` (e.g., `mod_ja.txt`, `mod_es.txt`) and update `lang.english_name` and `lang.native_name`.
2. To translate all 944 Demo game strings, copy `locales/game_th.txt` to `locales/game_<lang>.txt` (or generate a fresh `.txt` template with `python tools/extract_game_strings.py --out-txt locales/game_<lang>.txt`).
3. Keep all format placeholders (`{0}`, `{1}`, ...) intact and save as **UTF-8 (no BOM)** with LF line endings.
4. Press **`F4`** in-game (or choose it in **`F6` Mod Settings → Language** or the Installer's **`Alt+L`** dropdown) — no recompiling required!
5. **Legacy `.json` Fallback:** If a community translation still uses `mod_<lang>.json` or `game_<lang>.json` and no matching `.txt` exists for that language code, `LocalizationManager` loads the `.json` file read-only automatically. When both exist, `.txt` always takes precedence.

> **Language-Aware Punctuation:** `TextSanitizer.UsesAsciiPeriod(langCode)` automatically disables ASCII `.` sentence terminators for languages that do not use them (`th`, `lo`, `km`, `my`, `ja`, `zh`, `dz`, `bo`, `ti`, and Indic/Ethiopic scripts), joining sentences with spaces so Thai and CJK/Indic TTS voices never read stray periods aloud while keeping decimals (`12.5`), versions (`v1.4.3`), filenames (`MilkiDelivery.exe`), and Thai `น.` intact.

---

## Steam Overlay & Achievements Compatibility

- **Automatic Steam Overlay Detection, Announcements & `F8` Close Shortcut (`SteamOverlayMonitor`):** When launched through Steam with `GameOverlayRenderer64.dll` loaded, the mod detects Steam Overlay open and close transitions in real time, announces *"Steam Overlay opened. Press F8 or Shift+Tab to close it and return to the game."*, pauses mod input polling and the audio beacon while the overlay is open, lets you press **`F8`** (handled via a foreground-scoped background Win32 `WH_KEYBOARD_LL` hook even while Steam Overlay swallows Unity input) to close Steam Overlay cleanly, and announces *"Steam Overlay closed. Returned to \<screen\>."* plus the focused control on return while resetting any stuck keys and healing menu focus.
- **`Alt` Modifier Guard & Low-Level `Shift+Tab` Capture + Auto-Dismiss (`EnableShiftTabNavigation`):** System shortcuts (`Alt+Tab`, `Alt+Shift+Tab`, `Alt+Enter`, `Alt+F4`) are explicitly ignored so they never trigger in-game mod actions. `EnableShiftTabNavigation` is **Off** by default so Steam Overlay stays accessible on `Shift+Tab` (with spoken open/close announcements and `F8` to close via synthetic `Shift+Tab` + `Escape` fallback). When you turn **`EnableShiftTabNavigation`** **On** in `F6` Mod Settings, the mod enables backward `Shift+Tab` focus cycling, **immediately auto-dismisses Steam Overlay via an atomic synthetic `Escape` pulse if Windows Raw Input (`WM_INPUT`) triggers it** (while blocking `Escape` from leaking into game menus), briefly holds navigation speech across the dismiss pulse so NVDA/screen readers never cut off announcements or item positions mid-utterance, captures rapid follow-up `Shift+Tab` / `Tab` taps queued during overlay close, and recovers stuck `Shift`/`Ctrl`/`Alt`/`Tab`/`Escape` keys automatically via `TabKeyRecoveryTracker` without phantom double-fires.
- **Why tapping `Shift+Tab` without holding `Shift` can feel slightly laggy/crunchy when Steam Overlay is still bound to `Shift+Tab`:** Steam's injected `GameOverlayRenderer64.dll` reads `Shift+Tab` directly through Windows Raw Input (`WM_INPUT`) and re-triggers Steam Overlay every time `Shift` is released and pressed again. For safety and Steam compatibility, the mod intentionally does **not** patch, detour, or unload Steam's overlay DLL in memory; instead, it auto-dismisses the overlay as quickly as Steam allows (~25–40 ms round-trip per fresh tap). To get **completely smooth, instant (`0 ms`) `Shift+Tab` navigation**:
  - **Quick tip (keep Steam Overlay enabled):** **Hold `Shift` while tapping `Tab` repeatedly** — after the first press, Steam Overlay does not re-open while `Shift` stays held, so every follow-up step is instant.
  - **Best experience (instant even when tapping without holding `Shift`):** Disable Steam Overlay for this game only in Steam (**Right-click Milki Delivery Demo → Properties → General → turn Off *Enable the Steam Overlay while in-game***) or rebind the overlay shortcut away from `Shift+Tab` in **Steam → Settings → In-Game → Overlay shortcut key(s)**.
- **Steam Achievements:** *Milki Delivery Demo* (`4694360`) ships without Steamworks SDK or achievements (`winhttp.dll` UnityDoorstop does not interfere with `GameOverlayRenderer64.dll`). Full-version (`4259360`) Steamworks/achievement announcements will be evaluated when the Full edition launches.

---

## Diagnostics & `BepInEx\LogOutput.log`

- **Log File Location:** `<GameFolder>\BepInEx\LogOutput.log`
- **Capturing Unity Exceptions:** Both `MilkiDeliveryAccess.Installer.exe` (on fresh installs) and `tools\deploy_local.ps1` configure `[Logging.Disk]` with `Enabled = true` and `WriteUnityLog = true` in `BepInEx\config\BepInEx.cfg` so Unity runtime exceptions appear in `LogOutput.log`. Manual `.zip` releases include `BepInEx\config\BepInEx.cfg.recommended` without overwriting existing user configs.
- **Verbose Debug Tracing:** Always-on logs record the startup summary banner (Prism version/backend, active language, locale counts, Harmony patch count), scene loads, screen transitions, anomaly warnings, and caught exceptions. For deeper troubleshooting (focus changes, button activations, input polling, speech queue dispatches), enable **Debug Logging** inside **`F6` Mod Settings → General and Speech** (or in `BepInEx\config\com.milkideliveryaccess.demo.cfg`).

---

## Debug Test Commands & Step-by-Step Testing Guide *(Opt-In)*

> **Warning — Back Up Your Save Files First!** Commands such as `give_resources`, `teleport` *(which calls `SaveManager.BuildAndSaveMain()`)*, `trigger_daystate`, and `open_savereset` modify gameplay or save state. Always back up `%USERPROFILE%\AppData\LocalLow\DootTinyGames\MilkiDelivery\` (or your game save folder) before running debug commands, and turn **`EnableDebugCommands`** back **Off** when finished!

### How to Enable
1. Open **`F6` Mod Settings → General and Speech → Enable Debug Test Commands** and switch it to **On** — **OR** set `EnableDebugCommands = true` in `BepInEx\config\com.milkideliveryaccess.demo.cfg` (default is **`false`**; when disabled, `F9` and `debug_commands.txt` do nothing).
2. *(Recommended)* Enable **`DebugLogging = true`** at the same time so full traces appear in `BepInEx\LogOutput.log`.
3. While the game is running, either:
   - Press **`F9`** to run `status` and hear a spoken snapshot of the active scene, screen, location, focus, and audio backend.
   - Press **`Shift+F9`** to run `audit_cues` and verify preload status, duration, raw PCM peak, normalized gain, and effective volume for all **32** cues (25 game + 7 mod).
   - Write one command per line into **`BepInEx\plugins\MilkiDeliveryAccess\debug_commands.txt`** (polled every ~120 ms; automatically cleared once queued). Results are logged to `BepInEx\LogOutput.log` **and** written to **`BepInEx\plugins\MilkiDeliveryAccess\debug_command_result.txt`**.

### Command Reference (All 32 Commands)
| Command | Arguments | Description |
| --- | --- | --- |
| `help` | *(none)* | List all available debug test commands |
| `status` | *(none)* | Report active scene, `ScreenId`, focused control, location, day/time, `bikeX`/`stopX`, and speech backend (`F9`) |
| `patch_health` | *(none)* | Log full `PatchHealthReport` summary and per-hook Harmony patch status (`OK` / `FAIL`) |
| `audit_cues` | *(none)* | Audit all 32 cues (loadState, duration, raw PCM peak, normalized gain, effective volume) (`Shift+F9`) |
| `play_cue` | `<name>` | Preview a game `ESoundName` or mod `ModAudioCue` by name (e.g. `play_cue Ring`, `play_cue UiWrap`) |
| `dump_map` | *(none)* | Dump all revealed map points and all `Database.World` locations with resolved names and announcements |
| `speech_history` | `[n]` | Dump the last `n` spoken utterances from `PrismSpeechService` history (default `20`) |
| `buffer_seed` | *(none)* | Populate sample messages across all Gameplay Message Buffer categories for testing |
| `buffer_dump` | *(none)* | Dump current counts, cursors, and entries for all 6 buffer categories |
| `buffer_clear` | *(none)* | Clear all Gameplay Message Buffer categories and reset cursors |
| `open_letter` | `<first\|back\|letter\|ending\|ending_live>` | Open a Demo letter popup (`letter` requires `Game - Main` scene!). `ending` skips the opening animation; `ending_live` plays it as in the game, so the letter appears after about 9 seconds |
| `open_savereset` | *(none)* | Open Settings and trigger the 2-step Reset Save confirmation modal |
| `open_menu` | `<main\|settings\|credits\|inventory\|map\|map_signpost\|quests\|pause\|pause_settings\|upgrades\|shop\|farmcow\|delivery\|night\|interaction\|dialogue\|dialogue_multi\|dialogue_chain>` | Open the specified menu, panel, or popup directly (`farmcow` works only until Milki has been fed that day, as in the game) |
| `close_menus` | *(none)* | Close active menus/overlays safely |
| `spawn_road_animal` | *(none)* | Spawn a random passing road animal while traveling |
| `spawn_road_event` | *(none)* | Spawn a random road interactable event while on a road path |
| `spawn_road_dog` | *(none)* | Spawn the friendly road dog encounter while on a road path |
| `trigger_daystate` | `<morning\|day\|sunset\|night>` | Jump clock & day state cleanly (triggers `ChangeDayState` announcements) |
| `give_resources` | `<money> <milk> <energy> [hay]` | Adjust coins, milk bottles, energy, and optional hay amount |
| `teleport` | `<ELocationId>` | Teleport immediately to a location (e.g. `B1_Farm`, `B1_Shop`, `B2_Shop`) — *auto-saves!* |
| `travel` | `<ELocationId>` | Start biking trip to the target location |
| `set_setting` | `<id> <value>` | Set a mod setting by its `F6` item ID (e.g. `set_setting announce_positions false`) |
| `ride` | `<left\|right\|stop> [frames]` | Inject synthetic manual bike riding input along the current `WorldStop` road (default `15` frames) |
| `queue_key` | `<key>` | Queue a synthetic keyboard press (e.g. `Home`, `End`, `Enter`, `Escape`, `Comma`, `Period`, `F6`) |
| `queue_key_text` | `<key> <text>` | Queue a synthetic keyboard press and text characters on the exact same frame (for testing opening-hotkey text bleed) |
| `queue_text` | `<text>` | Queue synthetic Unicode/EN/TH text characters into first-letter / type-ahead navigation (e.g. `queue_text cr`, `queue_text เคว`) |
| `queue_pad` | `<action>` | Queue a synthetic gamepad input (`select`, `lt_select`, `rt_select`, `start`, `l3`, `r3`, `south`, `east`, `west`, `north`, `lt_x`, `rt_x`, `lt_y`, `rt_y`, `lb`, `rb`, `dpad_*`, `rstick_*`, `lt_rstick_*`) |
| `simulate_focus` | `<false\|true>` | Simulate `OnApplicationFocus` loss/regain (e.g. testing Alt-Tab / Steam Overlay recovery) |
| `simulate_overlay` | `<open\|close>` | Simulate Steam Overlay open/close state transitions (announces open/close, pauses/resumes input, heals focus) |
| `simulate_device` | `<connect\|disconnect> [id] [name]` | Simulate a controller plug/unplug `InputSystem.onDeviceChange` event (deduplicated by ID, announces connection status, updates input mode) |
| `input_mode` | `[keyboard\|controller]` | Query or explicitly switch the active Keyboard vs. Controller adaptive prompt mode |
| `wait` | `<ms>` | Wait the given milliseconds before executing the next queued line |

### Copy-Pasteable Step-by-Step Testing Recipes

**Recipe 1 — Audit All 32 Sound Cues & Verify New UI Cues (from Main Menu):**
```text
status
audit_cues
play_cue UiWrap
wait 350
play_cue UiActivate
wait 350
play_cue UiClose
wait 350
play_cue UIGeneric
```

**Recipe 2 — Verify Main Menu Focus, `Home`/`End`, & Focus Loss/Regain Recovery:**
```text
open_menu main
wait 300
queue_key End
wait 250
queue_key Home
wait 250
simulate_focus false
wait 250
simulate_focus true
wait 250
status
```

**Recipe 3 — Verify Gameplay Message Buffer (Keyboard & Controller Right Stick, in `Game - Main`):**
```text
buffer_clear
buffer_seed
wait 200
queue_key Comma
wait 250
queue_key Period
wait 250
queue_pad rstick_right
wait 250
queue_pad lt_rstick_up
wait 250
buffer_dump
```

**Recipe 4 — Verify Hard-to-Reach Screens (Demo Letters, Night Recap, Day States, Shop):**
```text
open_letter first
wait 500
close_menus
wait 300
trigger_daystate sunset
wait 400
trigger_daystate night
wait 400
give_resources 50 4 100 5
wait 250
open_menu shop
wait 500
close_menus
```

**Recipe 5 — Verify Patch Health & First-Letter / Thai Type-Ahead Navigation:**
```text
patch_health
wait 200
open_menu main
wait 300
queue_text cr
wait 300
status
set_setting language th
wait 250
queue_text ต
wait 300
status
set_setting language en
```

---

## Context-Sensitive Help (`F1`) — All 26 Screens

`F1` covers all 26 `ScreenId` states: `Unknown`, `SceneTransition`, `MenuTransition`, `MainMenu`, `Settings`, `SaveResetModal`, `Credits`, `DemoLetters`, `IntroCutscene`, `GameplayStopped`, `GameplayTraveling`, `GameplayActionSequence`, `Inventory`, `Map`, `Quests`, `InGamePauseSettings`, `Upgrades`, `Shop`, `InteractionPopup`, `Dialogue`, `FarmCow`, `DeliveryReceipt`, `NightSummary`, `HelpBrowser`, `ModSettings`, and `WorldScanner`.

---

## Repository Layout & Building from Source

```text
MilkiDeliveryAccess/
├── src/
│   ├── MilkiDeliveryAccess.Core/       # netstandard2.1 — Prism ABI, SpeechQueue (w/ emission hold), MessageBufferModel, SteamOverlayTracker, TabKeyRecoveryTracker, FirstLetterNavigator, PatchHealthReport, TextSanitizer, VolumePresetFormatter, LocaleTextFormat, Localization, Help/Browser, ModSettings, WorldScanner, NavigationMath, MarkdownReleaseNotesParser, Updater/Installer Engine
│   ├── MilkiDeliveryAccess.Demo/       # netstandard2.1 — BepInEx 5 + HarmonyX accessibility plugin for Demo (4694360)
│   ├── MilkiDeliveryAccess.Full/       # Planned Full-version edition guide (4259360)
│   └── MilkiDeliveryAccess.Installer/  # net6.0-windows — Single-file accessible WinForms Installer (embedded prism.dll, QuietRichTextBox), What's New & GitHub-Styled Release Notes Updater
├── tests/
│   └── MilkiDeliveryAccess.Tests/      # net6.0 — Comprehensive xUnit test suite
├── locales/                            # mod_en.txt, mod_th.txt (766 keys), game_th.txt (944 keys)
├── tools/                              # extract_game_strings.py (--out-txt), deploy_local.ps1, package_release.ps1
└── .github/workflows/                  # ci.yml (.txt validator + builds + tests) & release.yml
```

### Build, Test, Deploy & Package Commands (.NET 6 SDK+)

```powershell
# Build Core, Installer, Tests, and (when local GameDir + BepInExDir exist) Demo mod with strict warnings
dotnet build MilkiDeliveryAccess.sln -c Release -p:TreatWarningsAsErrors=true

# Run all xUnit unit & integration tests
dotnet test MilkiDeliveryAccess.sln -c Release

# Build in CI mode (no Steam game installation required)
dotnet build MilkiDeliveryAccess.sln -c Release -p:BuildMod=false -p:TreatWarningsAsErrors=true

# Deploy locally into Steam Milki Delivery Demo (writes install-manifest.json & ensures WriteUnityLog = true)
.\tools\deploy_local.ps1

# Package Demo mod ZIP + lightweight ~2 MB framework-dependent single-file Installer EXE + SHA256SUMS.txt into dist\
# (default for both local builds and GitHub Releases; pass -SelfContainedInstaller only if you explicitly need a ~66 MB self-contained EXE)
.\tools\package_release.ps1
```

---

## License & Third-Party Notices

- **MilkiDeliveryAccess source code:** [MIT License](LICENSE)
- **PRISM (`v0.18.4`):** Mozilla Public License 2.0 (`MPL-2.0`) — <https://github.com/ethindp/prism>
- **BepInEx (`v5.4.23.6` LTS):** GNU Lesser General Public License v2.1 (`LGPL-2.1`) — <https://github.com/BepInEx/BepInEx> (bundles UnityDoorstop `4.6.0`, HarmonyX `2.9.0`, MonoMod `22.1.29.1`, Mono.Cecil `0.10.4`)

See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for complete license details.
