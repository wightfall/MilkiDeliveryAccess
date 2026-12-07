# MilkiDeliveryAccess.Full (Planned Edition)

This directory reserves the edition project for the full Steam release of ***Milki Delivery*** (Steam AppID `4259360`).

## Shared Core Architecture (`v1.1.0`)

All engine-agnostic accessibility systems live in [`src/MilkiDeliveryAccess.Core`](../MilkiDeliveryAccess.Core/):
- **Prism v0.18.4 Native Interop & Thread-Safe Speech Queue** (`prism.dll` P/Invoke wrapper, `SpeechQueue` with `Queued` / `Interrupt` / `High` priorities, burst coalescing, Narrator UIA probing, non-interrupting `RefreshBackend(onlyIfUnavailableOrFallback: true)`, backend recovery)
- **Localization Engine** (English + Thai + extensible canonical plain-text `.txt` format via `LocaleTextFormat` with read-only legacy `.json` fallback, missing-key fallback, token formatting, dynamic game text pattern matching)
- **Rich-Text Cleaner & Language-Aware Punctuation** (`TextSanitizer` — TMP/uGUI tag stripping, `UsesAsciiPeriod`, `NormalizeForSpeech`, `JoinSentences` with zero accidental `..` in English and space-joined Thai output)
- **Help, Key-Binding & Sound-Cue Browser Logic** (`ScreenId`, `HelpRegistry`, `ReferenceBrowserModel` with Group-Heading tree navigation, `WrapNavigation`, and silent cue preview toggle)
- **Complete Mod Settings Model** (`ModSettingsData` — 27 settings incl. `WrapMenus`, `AnnounceSoundCuePreview`, `EnableShiftTabNavigation`, `DebugLogging`, Master + per-cue volumes — and `ModSettingsMenuModel` with Group-Heading navigation, live cue preview, and 2-step reset confirmation)
- **World Scanner & Audio Beacon Math** (`WorldScannerModel` with 5 category filters, `ScannerEntry`, boundary detection, and `NavigationMath`)
- **Installer & Update Engine** (GitHub Releases SemVer comparison, Steam library discovery, edition detection, Zip Slip protection, `install-manifest.json`, fresh-install `BepInEx.cfg` disk-logging seeding)

## Adding the Full-Version Plugin

When adding support for the full version:
1. Create `MilkiDeliveryAccess.Full.csproj` (`netstandard2.1`) referencing `MilkiDeliveryAccess.Core` and the Full version's `MilkiDelivery_Data\Managed\` assemblies (via a `FullGameDir` property, default `C:\Program Files (x86)\Steam\steamapps\common\Milki Delivery`).
2. Reuse the common UI, Dialogue, Map, Delivery, Cow Care, Inventory, Quest, `F6` Mod Settings, `F7` World Scanner, `Shift+F1` Reference Browser, and `Application.isFocused` Steam Overlay safety patterns established in `MilkiDeliveryAccess.Demo`.
3. Adapt hooks for Full-only biomes (Forest, Seaside, Mountain), collectibles, mail, vending machines, night campfire scenes, full-game quests (`QUEST_HERMIT`, `QUEST_VEGAN`, `QUEST_YOYO_BRIDGE_SEA`, `QUEST_YOYO_MOUNTAIN_MACHINE`, etc.), and Steamworks/achievement announcements if present in the Full release.
4. Generate/extend `locales/game_th.txt` using `python tools/extract_game_strings.py --out-txt`.
5. Register the Full edition target in `MilkiDeliveryAccess.Installer` so the installer automatically detects whether the user has the Demo, Full version, or both installed.
