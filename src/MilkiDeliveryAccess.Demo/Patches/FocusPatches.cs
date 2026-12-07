using HarmonyLib;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Demo.Reflection;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Fixes all Unity EventSystem focus-loss and input-leakage bugs in Milki Delivery Demo:
    /// - Prevents ButtonToggle (92 instances) and DropdownAutoscroller from clearing EventSystem selection.
    /// - Restores default selection on MenuPanelMain.Open() (unless TEMP_LettersManager is active).
    /// - Prevents InputSystemUIInputModule from double-processing Arrows/Submit/Cancel alongside mod controllers.
    /// - Blocks OnUISubmit, OnUICancel, OnPlayerInventory (I), and OnPlayerMap (M) when overlays/modals are open
    ///   or when the window is unfocused (Steam Overlay / Alt-Tab safety).
    /// </summary>
    internal static class FocusPatches
    {
        [HarmonyPatch(typeof(ButtonToggle), nameof(ButtonToggle.OnSelect))]
        [HarmonyPrefix]
        private static bool ButtonToggle_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so keyboard/controller focus is never cleared
            return false;
        }

        [HarmonyPatch(typeof(DropdownAutoscroller), nameof(DropdownAutoscroller.OnSelect))]
        [HarmonyPrefix]
        private static bool DropdownAutoscroller_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so TMP_Dropdown keeps focus
            return false;
        }

        [HarmonyPatch(typeof(MenuPanelMain), nameof(MenuPanelMain.Open))]
        [HarmonyPostfix]
        private static void MenuPanelMain_Open_Postfix()
        {
            if (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
            {
                return;
            }
            // Set EventSystem focus silently; OnScreenTransition -> FocusManager.OnScreenChanged
            // owns the single "Main Menu. Play, button, 1 of 5" announcement so Escape never double-speaks.
            MilkiDeliveryAccessPlugin.Instance?.FocusManager?.EnsureMainMenuFocus(announce: false);
        }

        [HarmonyPatch(typeof(InputsManager), "RefreshMenuActions")]
        [HarmonyPostfix]
        private static void InputsManager_RefreshMenuActions_Postfix()
        {
            // Keep EventSystem visual selection intact while preventing InputSystemUIInputModule
            // from double-processing Arrows/Submit/Cancel alongside FocusManager and MenuAccessibilityController.
            if (EventSystem.current != null)
            {
                EventSystem.current.sendNavigationEvents = false;
            }
        }

        [HarmonyPatch(typeof(InputsManager), nameof(InputsManager.OnUISubmit))]
        [HarmonyPrefix]
        private static bool InputsManager_OnUISubmit_Prefix(InputAction.CallbackContext context)
        {
            if (!Application.isFocused) return false;
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin != null && plugin.IsAnyModOverlayOpen)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(InputsManager), nameof(InputsManager.OnUICancel))]
        [HarmonyPrefix]
        private static bool InputsManager_OnUICancel_Prefix(InputAction.CallbackContext context)
        {
            if (!Application.isFocused) return false;
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return true;

            if (ShouldBlockGameCancel(plugin))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(InputsManager), nameof(InputsManager.OnPlayerInventory))]
        [HarmonyPrefix]
        private static bool InputsManager_OnPlayerInventory_Prefix(InputAction.CallbackContext context)
        {
            return !ShouldBlockHudHotkeys();
        }

        [HarmonyPatch(typeof(InputsManager), nameof(InputsManager.OnPlayerMap))]
        [HarmonyPrefix]
        private static bool InputsManager_OnPlayerMap_Prefix(InputAction.CallbackContext context)
        {
            return !ShouldBlockHudHotkeys();
        }

        [HarmonyPatch(typeof(SaveReset), "Open")]
        [HarmonyPostfix]
        private static void SaveReset_Open_Postfix()
        {
            ScreenDetector.IsSaveResetOpen = true;
            MilkiDeliveryAccessPlugin.LogDebug("SaveReset opened.");
        }

        [HarmonyPatch(typeof(SaveReset), "Close")]
        [HarmonyPostfix]
        private static void SaveReset_Close_Postfix()
        {
            ScreenDetector.IsSaveResetOpen = false;
            MilkiDeliveryAccessPlugin.LogDebug("SaveReset closed.");
        }

        [HarmonyPatch(typeof(SaveReset), nameof(SaveReset.OnButtonYesClicked))]
        [HarmonyPostfix]
        private static void SaveReset_OnButtonYesClicked_Postfix(SaveReset __instance)
        {
            bool isSure = GameReflection.GetBool(GameReflection.SaveReset_IsSure, __instance, false);
            if (isSure)
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                plugin?.SpeakModKey("mod.ui.save_reset_step2", SpeechPriority.High);
            }
        }

        [HarmonyPatch(typeof(FarmFoodSlot), nameof(FarmFoodSlot.OnInputMouseClick))]
        [HarmonyPrefix]
        private static bool FarmFoodSlot_OnInputMouseClick_Prefix()
        {
            // Don't auto-close food selection panel while keyboard food selection is active
            if (MilkiDeliveryAccessPlugin.Instance?.IsSelectingCowFood ?? false)
            {
                return false;
            }
            return true;
        }

        private static bool ShouldBlockGameCancel(MilkiDeliveryAccessPlugin plugin)
        {
            if (plugin.IsAnyModOverlayOpen
                || ScreenDetector.IsSaveResetOpen
                || ScreenDetector.IsFarmResultsOpen
                || plugin.IsSelectingCowFood
                || (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
                || (Singleton<DayNightManager>.HasInstance && DayNightManager.IsSleeping))
            {
                return true;
            }

            // Block MainMenuManager.OnUICancel when Settings or Credits is open so FocusManager cleanly calls OnButtonBackToMainClicked()
            var mainMenu = GameReflection.GetSingleton<MainMenuManager>();
            if (mainMenu != null)
            {
                var settings = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelSettings, mainMenu);
                var credits = GameReflection.GetField<MenuPanel>(GameReflection.MainMenu_PanelCredit, mainMenu);
                if ((settings != null && settings.IsOpened) || (credits != null && credits.IsOpened))
                {
                    return true;
                }
            }

            // Block UIManager.OnUICancel during in-game Settings subpanel, InteractionUI, and DeliveryUI
            // (prevents spurious Wood Panel close SFX/animation or double-close)
            if (Singleton<UIManager>.HasInstance)
            {
                if (UIManager.Settings != null && UIManager.Settings.State == EMenuState.Opened)
                {
                    var inGameSettings = GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings);
                    if (inGameSettings != null && inGameSettings.IsOpened)
                    {
                        return true;
                    }
                }

                if (UIManager.Interaction != null && UIManager.Interaction.State == EMenuState.Opened)
                {
                    return true;
                }

                if (UIManager.Delivery != null && UIManager.Delivery.State == EMenuState.Opened)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ShouldBlockHudHotkeys()
        {
            if (!Application.isFocused) return true;
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return false;

            if (plugin.IsAnyModOverlayOpen
                || ScreenDetector.IsSaveResetOpen
                || ScreenDetector.IsFarmResultsOpen
                || plugin.IsSelectingCowFood
                || (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
                || (Singleton<DayNightManager>.HasInstance && DayNightManager.IsSleeping))
            {
                return true;
            }

            return false;
        }
    }
}
