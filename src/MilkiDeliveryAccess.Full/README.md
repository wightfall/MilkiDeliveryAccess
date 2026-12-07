# MilkiDeliveryAccess.Full (Planned Edition)

This directory reserves the edition project for the full Steam release of ***Milki Delivery*** (Steam AppID `4259360`).

## Shared Core Architecture

All engine-agnostic accessibility systems live in [`src/MilkiDeliveryAccess.Core`](../MilkiDeliveryAccess.Core/):
- **Prism v0.18.4 Native Interop** (`prism.dll` P/Invoke wrapper, Narrator UIA fallback, backend recovery)
- **Localization Engine** (English + Thai + extensible JSON string tables, missing-key fallback, token formatting)
- **Rich-Text Cleaner** (TMP/uGUI tag stripping, whitespace normalization, speech-friendly formatting)
- **Help, Key-Binding & Sound-Cue Browser Logic**
- **Navigation / Audio Beacon Math**
- **Installer & Update Engine** (GitHub Releases SemVer comparison, Steam library discovery, edition detection)

## Adding the Full-Version Plugin

When adding support for the full version:
1. Create `MilkiDeliveryAccess.Full.csproj` (`netstandard2.1`) referencing `MilkiDeliveryAccess.Core` and the Full version's `MilkiDelivery_Data\Managed\` assemblies (via a `FullGameDir` property, default `C:\Program Files (x86)\Steam\steamapps\common\Milki Delivery`).
2. Reuse the common UI, Dialogue, Map, Delivery, Cow Care, Inventory, and Quest accessibility patterns established in `MilkiDeliveryAccess.Demo`, adapting hooks for Full-only biomes (Forest, Seaside, Mountain), collectibles, mail, vending machines, night campfire scenes, and full-game quests (`QUEST_HERMIT`, `QUEST_VEGAN`, `QUEST_YOYO_BRIDGE_SEA`, `QUEST_YOYO_MOUNTAIN_MACHINE`, etc.).
3. Register the Full edition target in `MilkiDeliveryAccess.Installer` so the installer automatically detects whether the user has the Demo, Full version, or both installed.
