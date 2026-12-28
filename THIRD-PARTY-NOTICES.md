# Third-Party Notices

**MilkiDeliveryAccess** is an unofficial, fan-made accessibility mod for *Milki Delivery* (developed by Blibloop, Doot, and Zakku; published by Doot Tiny Games and Wholesome Games Presents). This project is not affiliated with or endorsed by the game's developers or publishers, and distributes no copyrighted game files or assets.

MilkiDeliveryAccess uses and/or distributes the following third-party open-source software:

---

## 1. PRISM (`ethindp/prism`)
- **Version:** `0.18.4`
- **Project URL:** <https://github.com/ethindp/prism>
- **License:** Mozilla Public License 2.0 (`MPL-2.0`) — <https://www.mozilla.org/en-US/MPL/2.0/>
- **Usage:** Screen reader and text-to-speech abstraction library (`prism.dll`) used by the mod (and optionally the installer) to communicate with NVDA, JAWS, Windows Narrator (via UIA), OneCore, SAPI, and other assistive technologies.
- **Notice:** Unmodified prebuilt release binaries of `prism.dll` are distributed. Prism's upstream `NOTICE` and `LICENSES` directory come with the Demo package, in the folder `BepInEx\plugins\MilkiDeliveryAccess\prism-licenses`. Source code for Prism is available at <https://github.com/ethindp/prism>.

---

## 2. BepInEx (`BepInEx/BepInEx`)
- **Version:** `5.4.23.6` (LTS)
- **Project URL:** <https://github.com/BepInEx/BepInEx>
- **License:** GNU Lesser General Public License v2.1 (`LGPL-2.1`) — <https://www.gnu.org/licenses/old-licenses/lgpl-2.1.en.html>
- **Usage:** Unity Mono plugin loader framework installed into the user's game folder by the installer or manual install instructions.
- **Bundled Components in BepInEx 5.4.23.6:**
  - **UnityDoorstop** (`4.6.0`) — <https://github.com/NeighTools/UnityDoorstop> (LGPL-2.1)
  - **HarmonyX** (`2.9.0`) — <https://github.com/BepInEx/HarmonyX> (MIT License)
  - **MonoMod** (`22.1.29.1`) — <https://github.com/MonoMod/MonoMod> (MIT License)
  - **Mono.Cecil** (`0.10.4`) — <https://github.com/jbevain/cecil> (MIT License)

---

## 3. xUnit.net (Test Suite Only)
- **Project URL:** <https://github.com/xunit/xunit>
- **License:** Apache License 2.0
- **Usage:** Automated unit test framework used only during development and CI; not distributed in mod or installer releases.
