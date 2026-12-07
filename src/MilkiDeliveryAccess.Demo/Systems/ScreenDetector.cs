using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Accurately detects all 22 verified ScreenId states in Milki Delivery Demo in strict priority order.
    /// </summary>
    internal sealed class ScreenDetector
    {
        public static bool IsSaveResetOpen { get; internal set; }
        public static bool IsFarmResultsOpen { get; internal set; }

        public ScreenId Detect(bool isHelpBrowserOpen)
        {
            if (isHelpBrowserOpen)
            {
                return ScreenId.HelpBrowser;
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
                if (Singleton<UIManager>.HasInstance && UIManager.Dialogue != null && UIManager.Dialogue.State == EMenuState.Opened)
                {
                    return ScreenId.Dialogue;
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
