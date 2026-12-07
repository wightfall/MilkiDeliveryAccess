using HarmonyLib;
using MilkiDeliveryAccess.Demo.Reflection;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Fixes all Unity EventSystem focus-loss bugs in Milki Delivery Demo:
    /// - Prevents ButtonToggle (92 instances) and DropdownAutoscroller from clearing EventSystem selection.
    /// - Restores default selection on MenuPanelMain.Open().
    /// - Keeps EventSystem navigation active when Demo modals (TEMP_LettersManager, NightPanel, SaveReset, HelpBrowser) are open.
    /// - Prevents game UI Submit/Cancel/outside-click from interfering with the Shift+F1 Help Browser or keyboard Food Selector.
    /// </summary>
    internal static class FocusPatches
    {
        [HarmonyPatch(typeof(ButtonToggle), nameof(ButtonToggle.OnSelect))]
        [HarmonyPrefix]
        private static bool ButtonToggle_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so keyboard/controller focus is never cleared!
            return false;
        }

        [HarmonyPatch(typeof(DropdownAutoscroller), nameof(DropdownAutoscroller.OnSelect))]
        [HarmonyPrefix]
        private static bool DropdownAutoscroller_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so TMP_Dropdown keeps focus!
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
            MilkiDeliveryAccessPlugin.Instance?.FocusManager?.EnsureMainMenuFocus();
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
            // Suppress base dialogue/UI submit while Shift+F1 Help Browser is open
            if (MilkiDeliveryAccessPlugin.Instance?.IsHelpBrowserOpen ?? false)
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(InputsManager), nameof(InputsManager.OnUICancel))]
        [HarmonyPrefix]
        private static bool InputsManager_OnUICancel_Prefix(InputAction.CallbackContext context)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return true;

            // Let HelpBrowser, SaveReset, DemoLetters, Cow Food Selector, Farm Results, and nested in-game Settings consume Escape cleanly first
            bool isInGameSettingsSubpanel = Singleton<UIManager>.HasInstance
                && UIManager.Settings != null
                && UIManager.Settings.State == EMenuState.Opened
                && (GameReflection.GetField<MenuPanel>(GameReflection.SettingsUI_InGameSettings, UIManager.Settings)?.IsOpened ?? false);

            if (plugin.IsHelpBrowserOpen
                || ScreenDetector.IsSaveResetOpen
                || ScreenDetector.IsFarmResultsOpen
                || plugin.IsSelectingCowFood
                || isInGameSettingsSubpanel
                || (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive))
            {
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(SaveReset), "Open")]
        [HarmonyPostfix]
        private static void SaveReset_Open_Postfix()
        {
            ScreenDetector.IsSaveResetOpen = true;
        }

        [HarmonyPatch(typeof(SaveReset), "Close")]
        [HarmonyPostfix]
        private static void SaveReset_Close_Postfix()
        {
            ScreenDetector.IsSaveResetOpen = false;
        }

        [HarmonyPatch(typeof(SaveReset), nameof(SaveReset.OnButtonYesClicked))]
        [HarmonyPostfix]
        private static void SaveReset_OnButtonYesClicked_Postfix(SaveReset __instance)
        {
            bool isSure = GameReflection.GetBool(GameReflection.SaveReset_IsSure, __instance, false);
            if (isSure)
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                plugin?.SpeakModKey("mod.ui.save_reset_step2");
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
    }
}
