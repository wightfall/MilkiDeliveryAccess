using System;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Diagnostics;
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
    /// - Blocks OnUISubmit, OnUICancel, OnPlayerInventory (I), and OnPlayerMap (M) when overlays/modals are open,
    ///   when typing inside a menu with FirstLetterNavigation enabled, or when the window is unfocused.
    /// Every hook is registered individually via <see cref="ResilientPatcher"/> and wrapped in try/catch.
    /// </summary>
    internal static class FocusPatches
    {
        private const string Group = "FocusPatches";

        internal static void Register(Harmony harmony, PatchHealthReport report, ManualLogSource? logger)
        {
            Type self = typeof(FocusPatches);
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "ButtonToggle_OnSelect", "ButtonToggle", "OnSelect", self, prefixMethodName: nameof(ButtonToggle_OnSelect_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DropdownAutoscroller_OnSelect", "DropdownAutoscroller", "OnSelect", self, prefixMethodName: nameof(DropdownAutoscroller_OnSelect_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "MenuPanelMain_Open", "MenuPanelMain", "Open", self, postfixMethodName: nameof(MenuPanelMain_Open_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InputsManager_RefreshMenuActions", "InputsManager", "RefreshMenuActions", self, postfixMethodName: nameof(InputsManager_RefreshMenuActions_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InputsManager_OnUISubmit", "InputsManager", "OnUISubmit", self, prefixMethodName: nameof(InputsManager_OnUISubmit_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InputsManager_OnUICancel", "InputsManager", "OnUICancel", self, prefixMethodName: nameof(InputsManager_OnUICancel_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InputsManager_OnPlayerInventory", "InputsManager", "OnPlayerInventory", self, prefixMethodName: nameof(InputsManager_OnPlayerInventory_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InputsManager_OnPlayerMap", "InputsManager", "OnPlayerMap", self, prefixMethodName: nameof(InputsManager_OnPlayerMap_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveReset_Open", "SaveReset", "Open", self, postfixMethodName: nameof(SaveReset_Open_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveReset_Close", "SaveReset", "Close", self, postfixMethodName: nameof(SaveReset_Close_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveReset_OnButtonYesClicked", "SaveReset", "OnButtonYesClicked", self, postfixMethodName: nameof(SaveReset_OnButtonYesClicked_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FarmFoodSlot_OnInputMouseClick", "FarmFoodSlot", "OnInputMouseClick", self, prefixMethodName: nameof(FarmFoodSlot_OnInputMouseClick_Prefix));
        }

        private static bool ButtonToggle_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so keyboard/controller focus is never cleared
            return false;
        }

        private static bool DropdownAutoscroller_OnSelect_Prefix()
        {
            // Skip WaitAndDeselect() so TMP_Dropdown keeps focus
            return false;
        }

        private static void MenuPanelMain_Open_Postfix()
        {
            try
            {
                if (Singleton<TEMP_LettersManager>.HasInstance && TEMP_LettersManager.IsActive)
                {
                    return;
                }
                // Set EventSystem focus silently; OnScreenTransition -> FocusManager.OnScreenChanged
                // owns the single "Main Menu. Play, button, 1 of 5" announcement so Escape never double-speaks.
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.EnsureMainMenuFocus(announce: false);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("MenuPanelMain.Open", ex);
            }
        }

        private static void InputsManager_RefreshMenuActions_Postfix()
        {
            try
            {
                // Keep EventSystem visual selection intact while preventing InputSystemUIInputModule
                // from double-processing Arrows/Submit/Cancel alongside FocusManager and MenuAccessibilityController.
                if (EventSystem.current != null)
                {
                    EventSystem.current.sendNavigationEvents = false;
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InputsManager.RefreshMenuActions", ex);
            }
        }

        private static bool InputsManager_OnUISubmit_Prefix(InputAction.CallbackContext context)
        {
            try
            {
                if (!Application.isFocused) return false;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin != null && plugin.IsAnyModOverlayOpen)
                {
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InputsManager.OnUISubmit", ex);
                return true;
            }
        }

        private static bool InputsManager_OnUICancel_Prefix(InputAction.CallbackContext context)
        {
            try
            {
                if (!Application.isFocused) return false;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return true;

                return !ShouldBlockGameCancel(plugin);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InputsManager.OnUICancel", ex);
                return true;
            }
        }

        private static bool InputsManager_OnPlayerInventory_Prefix(InputAction.CallbackContext context)
        {
            try
            {
                if (ShouldBlockHudHotkeys()) return false;
                if (context.performed)
                {
                    MilkiDeliveryAccessPlugin.Instance?.DiscardTypedText(swallowNextNativeFrame: true);
                }
                return true;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InputsManager.OnPlayerInventory", ex);
                return true;
            }
        }

        private static bool InputsManager_OnPlayerMap_Prefix(InputAction.CallbackContext context)
        {
            try
            {
                if (ShouldBlockHudHotkeys()) return false;
                if (context.performed)
                {
                    MilkiDeliveryAccessPlugin.Instance?.DiscardTypedText(swallowNextNativeFrame: true);
                }
                return true;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InputsManager.OnPlayerMap", ex);
                return true;
            }
        }

        private static void SaveReset_Open_Postfix()
        {
            try
            {
                ScreenDetector.IsSaveResetOpen = true;
                MilkiDeliveryAccessPlugin.Instance?.DiscardTypedText(swallowNextNativeFrame: true);
                MilkiDeliveryAccessPlugin.LogDebug("SaveReset opened.");
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SaveReset.Open", ex);
            }
        }

        private static void SaveReset_Close_Postfix()
        {
            try
            {
                ScreenDetector.IsSaveResetOpen = false;
                MilkiDeliveryAccessPlugin.LogDebug("SaveReset closed.");
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SaveReset.Close", ex);
            }
        }

        private static void SaveReset_OnButtonYesClicked_Postfix(SaveReset __instance)
        {
            try
            {
                bool isSure = GameReflection.GetBool(GameReflection.SaveReset_IsSure, __instance, false);
                if (isSure)
                {
                    var plugin = MilkiDeliveryAccessPlugin.Instance;
                    plugin?.SpeakModKey("mod.ui.save_reset_step2", SpeechPriority.High);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SaveReset.OnButtonYesClicked", ex);
            }
        }

        private static bool FarmFoodSlot_OnInputMouseClick_Prefix()
        {
            try
            {
                // Don't auto-close food selection panel while keyboard food selection is active
                if (MilkiDeliveryAccessPlugin.Instance?.IsSelectingCowFood ?? false)
                {
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FarmFoodSlot.OnInputMouseClick", ex);
                return true;
            }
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

            // While inside any game menu with FirstLetterNavigation enabled, typing 'I' or 'M'
            // (or Thai keys mapped to physical I/M) must search the list instead of closing/switching menus.
            if (plugin.Settings != null
                && plugin.Settings.FirstLetterNavigation
                && Singleton<UIManager>.HasInstance
                && UIManager.IsAnyMenuOpened)
            {
                return true;
            }

            return false;
        }
    }
}
