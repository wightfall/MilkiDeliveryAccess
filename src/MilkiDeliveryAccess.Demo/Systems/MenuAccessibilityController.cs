using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Input;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Coordinates Wood Panel tab cycling ([ / ] / Ctrl+Tab / Gamepad LB &amp; RB) and routes inputs
    /// to MapNavigator and FarmShopInventoryController for all in-game custom menus.
    /// </summary>
    internal sealed class MenuAccessibilityController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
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
            MapNavigator mapNav,
            FarmShopInventoryController fsi)
        {
            _speech = speech;
            _loc = loc;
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

        public void Update(ModInput input, ScreenId screen)
        {
            // Wood Panel tab switching: [ and ] or Ctrl+Tab or Gamepad LB/RB
            if (IsWoodPanelTab(screen) && (input.TabNext || input.TabPrev))
            {
                SwitchWoodTab(screen, input.TabNext ? +1 : -1);
                return;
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

            int nextIdx = (idx + delta + WoodTabs.Length) % WoodTabs.Length;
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

            _speech.Output(_loc.T("mod.ui.tab_switched", HelpRegistry.GetScreenName(target, _loc)), interrupt: true);
        }
    }
}
