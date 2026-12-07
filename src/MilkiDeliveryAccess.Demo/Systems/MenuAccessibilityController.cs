using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Coordinates Wood Panel tab cycling ([ / ] / Ctrl+Tab / Gamepad LB &amp; RB) respecting WrapMenus
    /// and routes inputs to MapNavigator and FarmShopInventoryController for all in-game custom menus.
    /// </summary>
    internal sealed class MenuAccessibilityController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;
        private readonly MapNavigator _mapNav;
        private readonly FarmShopInventoryController _fsi;

        private static readonly ScreenId[] WoodTabs =
        {
            ScreenId.Inventory,
            ScreenId.Map,
            ScreenId.Quests,
            ScreenId.InGamePauseSettings
        };

        public MenuAccessibilityController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings,
            MapNavigator mapNav,
            FarmShopInventoryController fsi)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _settings = settings;
            _mapNav = mapNav;
            _fsi = fsi;
        }

        public void OnScreenChanged(ScreenId screen)
        {
            switch (screen)
            {
                case ScreenId.Map:
                    _mapNav.OnOpened();
                    break;
                case ScreenId.Inventory:
                    _fsi.OnInventoryOpened();
                    break;
                case ScreenId.Quests:
                    _fsi.OnQuestsOpened();
                    break;
                case ScreenId.Upgrades:
                    _fsi.OnUpgradesOpened();
                    break;
                case ScreenId.Shop:
                    _fsi.OnShopOpened();
                    break;
                case ScreenId.FarmCow:
                    _fsi.OnFarmCowOpened();
                    break;
            }
        }

        /// <summary>
        /// Processes menu input. Returns true if a Wood Panel tab switch occurred this frame
        /// so callers (such as InGamePauseSettings) skip running FocusManager on the same frame.
        /// </summary>
        public bool Update(ModInput input, ScreenId screen)
        {
            // Wood Panel tab switching: [ and ] or Ctrl+Tab or Gamepad LB/RB
            if (IsWoodPanelTab(screen) && (input.TabNext || input.TabPrev))
            {
                SwitchWoodTab(screen, input.TabNext ? +1 : -1);
                return true;
            }

            switch (screen)
            {
                case ScreenId.Map:
                    _mapNav.Update(input);
                    break;
                case ScreenId.Inventory:
                    _fsi.UpdateInventory(input);
                    break;
                case ScreenId.Quests:
                    _fsi.UpdateQuests(input);
                    break;
                case ScreenId.Upgrades:
                    _fsi.UpdateUpgrades(input);
                    break;
                case ScreenId.Shop:
                    _fsi.UpdateShop(input);
                    break;
                case ScreenId.FarmCow:
                    _fsi.UpdateFarmCow(input);
                    break;
            }

            return false;
        }

        private static bool IsWoodPanelTab(ScreenId screen)
        {
            return screen == ScreenId.Inventory
                || screen == ScreenId.Map
                || screen == ScreenId.Quests
                || screen == ScreenId.InGamePauseSettings;
        }

        private void SwitchWoodTab(ScreenId current, int delta)
        {
            int idx = System.Array.IndexOf(WoodTabs, current);
            if (idx < 0) return;

            int nextIdx = NavigationHelper.StepIndex(idx, delta, WoodTabs.Length, _settings.WrapMenus, out bool hitBoundary);
            if (hitBoundary)
            {
                _audio.PlayModCue(ModAudioCue.UiBoundary);
            }

            if (nextIdx == idx)
            {
                _speech.Enqueue(
                    _loc.T("mod.ui.tab_switched", HelpRegistry.GetScreenName(current, _loc)),
                    _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
                return;
            }

            ScreenId target = WoodTabs[nextIdx];
            switch (target)
            {
                case ScreenId.Inventory:
                    UIManager.OpenInventory();
                    break;
                case ScreenId.Map:
                    UIManager.OpenMap(false);
                    break;
                case ScreenId.Quests:
                    UIManager.OpenQuests();
                    break;
                case ScreenId.InGamePauseSettings:
                    UIManager.OpenSettings();
                    break;
            }

            _speech.Enqueue(
                _loc.T("mod.ui.tab_switched", HelpRegistry.GetScreenName(target, _loc)),
                _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
        }
    }
}
