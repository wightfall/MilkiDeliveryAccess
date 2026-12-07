using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Demo.Reflection;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Accurately detects all 26 ScreenId states in Milki Delivery Demo in strict priority order,
    /// safely handling EMenuState.Closing transitions so world navigation never fires mid-close animation.
    /// </summary>
    internal sealed class ScreenDetector
    {
        public static bool IsSaveResetOpen { get; internal set; }
        public static bool IsFarmResultsOpen { get; internal set; }
        public static bool IsFarmResultsClosing { get; internal set; }

        public ScreenId Detect(bool isHelpBrowserOpen, bool isModSettingsOpen = false, bool isWorldScannerOpen = false)
        {
            if (isHelpBrowserOpen)
            {
                return ScreenId.HelpBrowser;
            }

            if (isModSettingsOpen)
            {
                return ScreenId.ModSettings;
            }

            if (isWorldScannerOpen)
            {
                return ScreenId.WorldScanner;
            }

            if (SceneTransitionManager.IsLoading)
            {
                return ScreenId.SceneTransition;
            }

            // Demo Letters / Popups overlay (present in both Menu - Main and Game - Main)
            if (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
            {
                return ScreenId.DemoLetters;
            }

            string scene = SceneTransitionManager.CurrentScene;

            if (scene == SceneTransitionManager.SCENE_MENU_MAIN)
            {
                if (IsSaveResetOpen)
                {
                    return ScreenId.SaveResetModal;
                }

                var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
                if (mainMenu != null)
                {
                    var settings = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu);
                    if (settings != null && settings.IsOpened)
                    {
                        return ScreenId.Settings;
                    }

                    var credits = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelCredit, mainMenu);
                    if (credits != null && credits.IsOpened)
                    {
                        return ScreenId.Credits;
                    }
                }

                return ScreenId.MainMenu;
            }

            if (scene == SceneTransitionManager.SCENE_GAME_INTRO)
            {
                if (Singleton<UIManager>.HasInstance)
                {
                    if (UIManager.Dialogue != null && UIManager.Dialogue.State == EMenuState.Opened)
                    {
                        return ScreenId.Dialogue;
                    }

                    if (UIManager.IsAnyMenuOpened)
                    {
                        return ScreenId.MenuTransition;
                    }
                }
                return ScreenId.IntroCutscene;
            }

            if (scene == SceneTransitionManager.SCENE_GAME_MAIN)
            {
                if (Singleton<DayNightManager>.HasInstance && DayNightManager.IsSleeping)
                {
                    return ScreenId.NightSummary;
                }

                if (Singleton<UIManager>.HasInstance)
                {
                    if (UIManager.Delivery != null && UIManager.Delivery.State == EMenuState.Opened)
                        return ScreenId.DeliveryReceipt;

                    if (UIManager.Dialogue != null && UIManager.Dialogue.State == EMenuState.Opened)
                        return ScreenId.Dialogue;

                    if (UIManager.Interaction != null && UIManager.Interaction.State == EMenuState.Opened)
                        return ScreenId.InteractionPopup;

                    if (UIManager.Upgrades != null && UIManager.Upgrades.State == EMenuState.Opened)
                        return ScreenId.Upgrades;

                    if (UIManager.Shop != null && UIManager.Shop.State == EMenuState.Opened)
                        return ScreenId.Shop;

                    if (UIManager.FarmCow != null && UIManager.FarmCow.State == EMenuState.Opened)
                        return ScreenId.FarmCow;

                    if (UIManager.Inventory != null && UIManager.Inventory.State == EMenuState.Opened)
                        return ScreenId.Inventory;

                    if (UIManager.Map != null && UIManager.Map.State == EMenuState.Opened)
                        return ScreenId.Map;

                    if (UIManager.Quests != null && UIManager.Quests.State == EMenuState.Opened)
                        return ScreenId.Quests;

                    if (UIManager.Settings != null && UIManager.Settings.State == EMenuState.Opened)
                    {
                        var inGameSettings = GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings);
                        if (inGameSettings != null && inGameSettings.IsOpened)
                        {
                            return ScreenId.Settings;
                        }
                        return ScreenId.InGamePauseSettings;
                    }

                    // Any panel still in EMenuState.Closing -> quiet transition state (never fall through to gameplay)
                    if (UIManager.IsAnyMenuOpened)
                    {
                        return ScreenId.MenuTransition;
                    }
                }

                if (Singleton<ActionsManager>.HasInstance && ActionsManager.IsActing)
                {
                    return ScreenId.GameplayActionSequence;
                }

                if (Singleton<TripManager>.HasInstance)
                {
                    switch (TripManager.State)
                    {
                        case ETripState.Traveling:
                            return ScreenId.GameplayTraveling;
                        case ETripState.WorldStop:
                            return ScreenId.GameplayStopped;
                        case ETripState.Sleeping:
                            return ScreenId.NightSummary;
                    }
                }
            }

            return ScreenId.Unknown;
        }
    }
}
