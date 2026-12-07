# MilkiDeliveryAccess

Screen reader accessibility mod (**Prism** + **BepInEx 5**) and accessible Windows installer/updater for ***Milki Delivery*** (Demo supported; architected for the Full version).

> **Status:** Active development. Currently targeting *Milki Delivery Demo* (Steam AppID `4694360`, Unity `6000.0.71f1` x64 Mono), with shared core modules ready for a future *Milki Delivery* Full version (`4259360`) edition.

## Architecture

- **`src/MilkiDeliveryAccess.Core`** (`netstandard2.1`) — Engine-agnostic core library: Prism `v0.18.4` C ABI P/Invoke wrapper, localization engine, rich-text sanitizer, help / key-binding / sound-cue browser logic, navigation/beacon math, and installer/updater engine logic.
- **`src/MilkiDeliveryAccess.Demo`** (`netstandard2.1`) — BepInEx 5 (`v5.4.23.6`) + HarmonyX plugin targeting *Milki Delivery Demo*.
- **`src/MilkiDeliveryAccess.Full`** — Edition placeholder and architecture guide for the future Full-version plugin sharing `MilkiDeliveryAccess.Core`.
- **`src/MilkiDeliveryAccess.Installer`** (`net6.0-windows`, WinForms) — Screen-reader-accessible Windows installer & updater (auto-detects Steam/custom installs, installs/updates BepInEx + MDAccess + Prism, supports clean uninstall).
- **`tests/MilkiDeliveryAccess.Tests`** (`net6.0`, xUnit) — Unit tests for `Core` and installer/updater logic.

## Building

Requires **.NET 6 SDK** (or newer).

```powershell
# Build Core, Installer, Tests, and (when local GameDir + BepInExDir exist) Demo mod
dotnet build MilkiDeliveryAccess.sln

# Run unit tests
dotnet test MilkiDeliveryAccess.sln

# Build without a local game install (CI mode)
dotnet build MilkiDeliveryAccess.sln -p:BuildMod=false
```

To point to a custom game installation or BepInEx core directory:

```powershell
dotnet build MilkiDeliveryAccess.sln -p:GameDir="D:\SteamLibrary\steamapps\common\Milki Delivery Demo" -p:BepInExDir="D:\deps\BepInEx\core"
```

## License & Third-Party Notices

Mod source code is licensed under the [MIT License](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for Prism (`MPL-2.0`) and BepInEx (`LGPL-2.1`) notices.
