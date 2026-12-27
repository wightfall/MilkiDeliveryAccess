using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Diagnostics;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Reflection;
using MilkiDeliveryAccess.Demo.Systems;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Harmony hooks for immediate, clean screen-reader announcements of dialogues, shop bubbles,
    /// interaction popups, delivery receipts, end-of-day summaries, milk results, tooltips, and demo letters.
    /// Every hook is registered individually via <see cref="ResilientPatcher"/> and wrapped in try/catch.
    /// </summary>
    internal static class DialogueAndPopupPatches
    {
        private const string Group = "DialogueAndPopupPatches";
        internal static bool AllowOpenFirstTimeForDebug { get; set; }

        private static string _lastSpeaker = string.Empty;
        private static bool _isFirstDialogueLineInOpen = true;

        internal static void ResetLastSpeaker()
        {
            _lastSpeaker = string.Empty;
            _isFirstDialogueLineInOpen = true;
        }

        internal static void Register(Harmony harmony, PatchHealthReport report, ManualLogSource? logger)
        {
            Type self = typeof(DialogueAndPopupPatches);
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DialogueBubble_StartLine", "DialogueBubble", "StartLine", self, postfixMethodName: nameof(DialogueBubble_StartLine_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DialogueUI_Open", "DialogueUI", "Open", self, prefixMethodName: nameof(DialogueUI_Open_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DialogueUI_EndDialogue", "DialogueUI", "EndDialogue", self, postfixMethodName: nameof(DialogueUI_EndDialogue_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DialogueUI_CloseEnd", "DialogueUI", "OnDialogueUIAnimatorCloseEnd", self, prefixMethodName: nameof(DialogueUI_CloseEnd_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "ShopUI_Close", "ShopUI", "Close", self, postfixMethodName: nameof(ShopUI_Close_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InteractionUI_Open", "InteractionUI", "Open", self, postfixMethodName: nameof(InteractionUI_Open_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InteractionUI_OnMainChoiceButtonClicked", "InteractionUI", "OnMainChoiceButtonClicked", self, prefixMethodName: nameof(InteractionUI_OnMainChoiceButtonClicked_Prefix), postfixMethodName: nameof(InteractionUI_OnMainChoiceButtonClicked_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DeliveryUI_Open", "DeliveryUI", "Open", self, postfixMethodName: nameof(DeliveryUI_Open_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "NightPanel_Setup", "NightPanel", "Setup", self, postfixMethodName: nameof(NightPanel_Setup_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FarmPanelResults_Open", "FarmPanelResults", "Open", self, postfixMethodName: nameof(FarmPanelResults_Open_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FarmPanelResults_Closed", "FarmPanelResults", "OnResultsAnimatorClosed", self, postfixMethodName: nameof(FarmPanelResults_Closed_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FarmCowManager_ApplyFeedingResults", "FarmCowManager", "ApplyFeedingResults", self, prefixMethodName: nameof(FarmCowManager_ApplyFeedingResults_Prefix), postfixMethodName: nameof(FarmCowManager_ApplyFeedingResults_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FarmCowHappinessBar_LevelUp", "FarmCowHappinessBar", "LevelUp", self, postfixMethodName: nameof(FarmCowHappinessBar_LevelUp_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "TooltipManager_ActivateTooltip", "TooltipManager", "ActivateTooltip", self, postfixMethodName: nameof(TooltipManager_ActivateTooltip_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenLetter", "TEMP_LettersManager", "OpenLetter", self, postfixMethodName: nameof(Letters_OpenLetter_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenEnding", "TEMP_LettersManager", "OpenEnding", self, postfixMethodName: nameof(Letters_OpenEnding_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenFirstTimeMenu", "TEMP_LettersManager", "OpenFirstTimeMenu", self, prefixMethodName: nameof(Letters_OpenFirstTime_Prefix), postfixMethodName: nameof(Letters_OpenFirstTime_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenBackToMenu", "TEMP_LettersManager", "OpenBackToMenu", self, postfixMethodName: nameof(Letters_OpenBackToMenu_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OnButtonClicked", "TEMP_LettersManager", "OnButtonClicked", self, postfixMethodName: nameof(Letters_Dismissed_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OnButtonMenuClicked", "TEMP_LettersManager", "OnButtonMenuClicked", self, postfixMethodName: nameof(Letters_Dismissed_Postfix));
        }

        private static void DialogueBubble_StartLine_Postfix(DialogueBubble __instance, DialogueLine line)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                string rawWithNewlines = TextSanitizer.Sanitize(line.Dialogue, collapseNewlines: false);
                if (string.IsNullOrEmpty(rawWithNewlines)) return;

                bool isTuto = __instance != null && __instance.GetComponentInParent<TutoDialogue>() != null;
                bool isShopBubble = !isTuto
                    && Singleton<UIManager>.HasInstance
                    && UIManager.Shop != null
                    && UIManager.Shop.State == EMenuState.Opened
                    && (UIManager.Dialogue == null || UIManager.Dialogue.State != EMenuState.Opened);

                string rawDialogue = line.Dialogue;
                string rawSpeaker = string.Empty;
                if (isTuto)
                {
                    rawSpeaker = line.Name;
                }
                else
                {
                    if (!string.IsNullOrEmpty(line.Name))
                    {
                        _lastSpeaker = line.Name;
                    }
                    rawSpeaker = _lastSpeaker;
                }

                // Populate line-by-line reader for actual dialogues (skip tutorial/shop side bubbles so they never clobber DialogueUI lines)
                if (!isTuto && !isShopBubble)
                {
                    // Built again after a language change, so keep the game's own text here, not the translation.
                    plugin.FocusManager?.SetDialogueLines(() => BuildDialogueLines(plugin.Loc, rawSpeaker, rawDialogue));
                }

                string BuildMessage()
                {
                    string text = plugin.Loc.TranslateGameText(rawDialogue);
                    return string.IsNullOrEmpty(rawSpeaker)
                        ? text
                        : plugin.Loc.T("mod.ui.dialogue_speaker", plugin.Loc.TranslateGameText(rawSpeaker), text);
                }

                string msg = BuildMessage();
                plugin.RecordGameplayMessage(BufferCategory.Dialogue, msg);

                // Queue the first line of a newly opened dialogue (and any shop/tutorial side bubble) so event-driven speech
                // (travel departure, road animal, love gain, quest completion/rewards, new-item badge, autosave) is NEVER cut off;
                // subsequent user-advanced lines interrupt cleanly for responsive skipping.
                SpeechPriority priority;
                if (isTuto || isShopBubble)
                {
                    priority = SpeechPriority.Queued;
                }
                else
                {
                    priority = _isFirstDialogueLineInOpen ? SpeechPriority.Queued : SpeechPriority.Interrupt;
                    _isFirstDialogueLineInOpen = false;
                }

                if (!isTuto && !isShopBubble)
                {
                    plugin.SpeakOpening(ScreenId.Dialogue, BuildMessage, priority);
                }
                else
                {
                    plugin.SpeakBubble(
                        () => __instance != null && __instance.gameObject.activeInHierarchy ? BuildMessage() : string.Empty,
                        priority);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DialogueBubble.StartLine", ex);
            }
        }

        private static List<string> BuildDialogueLines(LocalizationManager loc, string rawSpeaker, string rawDialogue)
        {
            string speaker = string.IsNullOrEmpty(rawSpeaker) ? string.Empty : loc.TranslateGameText(rawSpeaker);
            string[] segments = TextSanitizer.Sanitize(loc.TranslateGameText(rawDialogue), collapseNewlines: false).Split('\n');
            var lines = new List<string>(segments.Length);
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i].Trim();
                if (seg.Length == 0) continue;
                lines.Add(lines.Count == 0 && speaker.Length > 0 ? loc.T("mod.ui.dialogue_speaker", speaker, seg) : seg);
            }
            return lines;
        }

        private static void DialogueUI_Open_Prefix()
        {
            _lastSpeaker = string.Empty;
            _isFirstDialogueLineInOpen = true;
        }

        private static void DialogueUI_EndDialogue_Postfix()
        {
            _lastSpeaker = string.Empty;
            _isFirstDialogueLineInOpen = true;
        }

        // Must run before the game's method: that one can open the next dialogue and speak its first line.
        private static void DialogueUI_CloseEnd_Prefix()
        {
            _lastSpeaker = string.Empty;
            _isFirstDialogueLineInOpen = true;
        }

        private static void ShopUI_Close_Postfix()
        {
            _lastSpeaker = string.Empty;
            _isFirstDialogueLineInOpen = true;
        }

        private static void InteractionUI_Open_Postfix(InteractionData interaction)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || interaction == null) return;

                bool canSpeak = plugin.CanSpeakGameEvent();
                if (plugin.FocusManager != null)
                {
                    plugin.FocusManager.SetupInteractionPopup(interaction.Info.DialogueLine);
                }
                else if (canSpeak)
                {
                    string choice = plugin.Loc.TranslateGameText(interaction.Info.MainChoice.ContentText);
                    string costs = plugin.FormatCosts(interaction.Info.MainChoice.CostEffects);
                    if (!string.IsNullOrEmpty(costs) && !string.IsNullOrEmpty(choice))
                    {
                        choice = $"{choice} ({costs})";
                    }
                    else if (!string.IsNullOrEmpty(costs))
                    {
                        choice = costs;
                    }
                    string prompt = (plugin.Settings.EffectiveAnnounceGameDescriptions || string.IsNullOrEmpty(choice))
                        ? plugin.Loc.TranslateGameText(interaction.Info.DialogueLine)
                        : string.Empty;
                    string unavailable = !EffectsHelper.IsInteractionChoicePossible(interaction.Info.MainChoice)
                        ? plugin.Loc.T("mod.ui.disabled")
                        : string.Empty;
                    string msg = plugin.Loc.JoinSentences(prompt, choice, unavailable);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InteractionUI.Open", ex);
            }
        }

        private static void InteractionUI_OnMainChoiceButtonClicked_Prefix(InteractionUI __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance == null || __instance.State != EMenuState.Opened) return;
                var current = GameReflection.GetField<InteractionData>(GameReflection.InteractionUI_CurrentInteraction, __instance);
                if (current != null && current.Info.InteractionType == EInteractionType.MakeDelivery)
                {
                    // DeliveryUI.Open announces the full delivery receipt immediately afterward;
                    // suppress duplicate floating -milk / +coins FX spam for this transfer.
                    GameplayPatches.BeginSuppressResourceFx();
                    __state = true;
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InteractionUI.OnMainChoiceButtonClicked.Prefix", ex);
            }
        }

        private static void InteractionUI_OnMainChoiceButtonClicked_Postfix(bool __state)
        {
            if (__state)
            {
                GameplayPatches.EndSuppressResourceFx();
            }
        }

        private static void DeliveryUI_Open_Postfix(DeliveryActionData deliveryActionData)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || deliveryActionData == null) return;

                bool canSpeak = plugin.CanSpeakGameEvent();
                var info = deliveryActionData.DeliveryInfo;
                var lines = new[]
                {
                    plugin.Loc.T("mod.line.delivery_header"),
                    plugin.Loc.T("mod.line.delivery_bottles", info.MilkCount, info.PricePerBottle),
                    plugin.Loc.T("mod.line.delivery_total", info.Money)
                };
                string BuildSummary() => plugin.Loc.T("mod.ui.delivery_receipt", info.MilkCount, info.PricePerBottle, info.Money);
                string msg = BuildSummary();
                if (plugin.FocusManager != null)
                {
                    plugin.FocusManager.SetupDeliveryReceipt(lines, BuildSummary);
                }
                else if (canSpeak)
                {
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DeliveryUI.Open", ex);
            }
        }

        private static void NightPanel_Setup_Postfix(bool isPassedOut)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                bool canSpeak = plugin.CanSpeakGameEvent();
                string msg = BuildNightSummary(plugin, isPassedOut);
                if (plugin.FocusManager != null)
                {
                    plugin.FocusManager.SetupNightSummary(BuildNightLines(plugin, isPassedOut), () => BuildNightSummary(plugin, isPassedOut), isPassedOut: isPassedOut);
                }
                else if (canSpeak)
                {
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("NightPanel.Setup", ex);
            }
        }

        internal static List<string> BuildNightLines(MilkiDeliveryAccessPlugin plugin, bool isPassedOut)
        {
            var lines = new List<string>(8);
            if (isPassedOut)
            {
                lines.Add(plugin.Loc.T("mod.night.passed_out"));
            }
            lines.Add(plugin.Loc.T("pattern.day", PlayerData.Day));
            lines.Add(plugin.Loc.T("mod.line.night_milk", PlayerData.DailyMilk));
            if (PlayerData.DailyMilk > 0)
            {
                lines.Add(BuildNightPriceLine(plugin));
            }
            lines.Add(plugin.Loc.T("mod.line.night_earned", PlayerData.DailyMoney));
            lines.Add(plugin.Loc.T("mod.line.night_total", PlayerData.Money));
            lines.Add(plugin.Loc.T("mod.line.night_distance", plugin.Loc.T("pattern.meters", PlayerData.DailyDistance)));
            string cowLine = BuildNightCowHappinessLine(plugin);
            if (!string.IsNullOrEmpty(cowLine))
            {
                lines.Add(cowLine);
            }
            return lines;
        }

        private static string BuildNightSummary(MilkiDeliveryAccessPlugin plugin, bool isPassedOut)
        {
            string dist = plugin.Loc.T("pattern.meters", PlayerData.DailyDistance);
            return plugin.Loc.JoinSentences(
                isPassedOut ? plugin.Loc.T("mod.night.passed_out") : string.Empty,
                plugin.Loc.T("mod.ui.night_summary", PlayerData.Day, PlayerData.DailyMilk, PlayerData.DailyMoney, PlayerData.Money, dist),
                BuildNightPriceLine(plugin),
                BuildNightCowHappinessLine(plugin));
        }

        private static string BuildNightPriceLine(MilkiDeliveryAccessPlugin plugin)
        {
            return PlayerData.DailyMilk > 0
                ? plugin.Loc.T("mod.line.night_price", PlayerData.DailyMoney / PlayerData.DailyMilk)
                : string.Empty;
        }

        private static string BuildNightCowHappinessLine(MilkiDeliveryAccessPlugin plugin)
        {
            try
            {
                var levels = CowParams.AscendingHappinessLevels;
                if (levels == null || levels.Length == 0) return string.Empty;
                int clampedLvl = Mathf.Clamp(PlayerData.CowHappinessLevel, 0, levels.Length - 1);
                int req = levels[clampedLvl].HappinessToNextLevel;
                return plugin.Loc.T("mod.ui.cow_happiness", PlayerData.CowHappinessLevel + 1, PlayerData.CowHappinessValue, req);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void FarmPanelResults_Open_Postfix()
        {
            try
            {
                ScreenDetector.IsFarmResultsOpen = true;
                ScreenDetector.IsFarmResultsClosing = false;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                List<string> resultLines = BuildFarmResultLines(plugin.Loc, out string msg);
                plugin.SetupFarmResults(resultLines, () =>
                {
                    BuildFarmResultLines(plugin.Loc, out string summary);
                    return summary;
                });
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FarmPanelResults.Open", ex);
            }
        }

        internal static List<string> BuildFarmResultLines(LocalizationManager loc, out string summaryAnnouncement)
        {
            var results = FarmCowManager.ComputedResults;
            var parts = new List<string>(results.Count);
            for (int i = 0; i < results.Count; i++)
            {
                var item = results[i];
                if (item != null && item.DataObject != null)
                {
                    parts.Add($"{item.Amount} {loc.TranslateGameText(item.DataObject.DisplayName)}");
                }
            }
            if (parts.Count == 0)
            {
                parts.Add("0");
            }

            summaryAnnouncement = loc.T("mod.ui.cow_milk_results", string.Join(", ", parts));
            var lines = new List<string>(parts.Count + 1) { loc.T("mod.line.milk_collected_header") };
            lines.AddRange(parts);
            return lines;
        }

        private static void FarmPanelResults_Closed_Postfix()
        {
            try
            {
                ScreenDetector.IsFarmResultsOpen = false;
                ScreenDetector.IsFarmResultsClosing = false;
                MilkiDeliveryAccessPlugin.Instance?.ClearFarmResultsState();
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FarmPanelResults.OnResultsAnimatorClosed", ex);
            }
        }

        private static void FarmCowManager_ApplyFeedingResults_Prefix(out bool __state)
        {
            // FarmPanelResults.Open already announced the produced milk summary;
            // suppress duplicate floating +milk / -food FX when FarmCowUI.Close commits the batch.
            GameplayPatches.BeginSuppressResourceFx();
            __state = true;
        }

        private static void FarmCowManager_ApplyFeedingResults_Postfix(bool __state)
        {
            if (__state)
            {
                GameplayPatches.EndSuppressResourceFx();
            }
        }

        private static void FarmCowHappinessBar_LevelUp_Postfix(FarmCowHappinessBar __instance)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                int animLevel = GameReflection.GetInt(
                    GameReflection.FarmHappinessBar_CurrentAnimationLevel,
                    __instance,
                    FarmCowManager.HappinessLevelResult);
                var levels = CowParams.AscendingHappinessLevels;
                int clampedLvl = levels != null && levels.Length > 0
                    ? Mathf.Clamp(animLevel, 0, levels.Length - 1)
                    : 0;
                int nextReq = levels != null && levels.Length > 0
                    ? levels[clampedLvl].HappinessToNextLevel
                    : FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
                int displayedVal = animLevel == FarmCowManager.HappinessLevelResult
                    ? FarmCowManager.HappinessValueResult
                    : 0;

                string msg = plugin.Loc.T("mod.ui.cow_happiness", animLevel + 1, displayedVal, nextReq);
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FarmCowHappinessBar.LevelUp", ex);
            }
        }

        private static void TooltipManager_ActivateTooltip_Postfix(string text)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.AutoReadTooltips || !plugin.CanSpeakGameEvent()) return;
                // A panel that opens under a mouse nobody is touching also shows a tooltip.
                if (!plugin.PointerMovedRecently()) return;
                if (string.IsNullOrWhiteSpace(text) ||
                    string.Equals(text.Trim(), "<MISSING TEXT>", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string clean = TextSanitizer.Sanitize(plugin.Loc.TranslateGameText(text), collapseNewlines: true);
                if (string.IsNullOrEmpty(clean)) return;

                plugin.Speech.Enqueue(
                    plugin.Loc.T("mod.ui.tooltip", clean),
                    SpeechPriority.Queued);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TooltipManager.ActivateTooltip", ex);
            }
        }

        // Demo Letters are announced once via FocusManager.OnScreenChanged(ScreenId.DemoLetters)
        // (and deduplicated inside AnnounceAndFocusDemoLetter), eliminating the startup double-speak bug.
        private static void Letters_OpenLetter_Postfix()
        {
            try
            {
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.OpenLetter", ex);
            }
        }

        private static void Letters_OpenEnding_Postfix()
        {
            try
            {
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.OpenEnding", ex);
            }
        }

        private static bool Letters_OpenFirstTime_Prefix()
        {
            try
            {
                var inst = MilkiDeliveryAccessPlugin.Instance;
                if (!AllowOpenFirstTimeForDebug && inst != null && inst.Settings != null && !inst.Settings.ShowStartupDemoNotice)
                {
                    MilkiDeliveryAccessPlugin.Log?.LogInfo("Skipped startup Demo welcome notice (ShowStartupDemoNotice=Off).");
                    return false;
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.OpenFirstTimeMenu.Prefix", ex);
            }
            return true;
        }

        private static void Letters_OpenFirstTime_Postfix()
        {
            try
            {
                if (!TEMP_LettersManager.IsActive)
                {
                    return;
                }
                // Speak "Milki Delivery Access loaded..." first before queuing the Demo welcome notice.
                MilkiDeliveryAccessPlugin.Instance?.EnsureWelcomeAnnounced();
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.OpenFirstTimeMenu", ex);
            }
        }

        private static void Letters_OpenBackToMenu_Postfix()
        {
            try
            {
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.OpenBackToMenu", ex);
            }
        }

        private static void Letters_Dismissed_Postfix()
        {
            try
            {
                // Clear cached letter panel so reopening Farm Mailbox always re-reads the letter body.
                MilkiDeliveryAccessPlugin.Instance?.FocusManager?.ClearDemoLetterState();
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("TEMP_LettersManager.Dismiss", ex);
            }
        }
    }
}
