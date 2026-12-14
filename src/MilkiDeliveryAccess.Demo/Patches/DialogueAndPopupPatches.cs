using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Diagnostics;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Reflection;
using MilkiDeliveryAccess.Demo.Systems;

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
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DialogueUI_CloseEnd", "DialogueUI", "OnDialogueUIAnimatorCloseEnd", self, postfixMethodName: nameof(DialogueUI_CloseEnd_Postfix));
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
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenFirstTimeMenu", "TEMP_LettersManager", "OpenFirstTimeMenu", self, postfixMethodName: nameof(Letters_OpenFirstTime_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OpenBackToMenu", "TEMP_LettersManager", "OpenBackToMenu", self, postfixMethodName: nameof(Letters_OpenBackToMenu_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OnButtonClicked", "TEMP_LettersManager", "OnButtonClicked", self, postfixMethodName: nameof(Letters_Dismissed_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Letters_OnButtonMenuClicked", "TEMP_LettersManager", "OnButtonMenuClicked", self, postfixMethodName: nameof(Letters_Dismissed_Postfix));
        }

        private static void DialogueBubble_StartLine_Postfix(DialogueLine line)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.CanSpeakGameEvent()) return;

                string rawWithNewlines = TextSanitizer.Sanitize(line.Dialogue, collapseNewlines: false);
                if (string.IsNullOrEmpty(rawWithNewlines)) return;

                string translatedWithNewlines = plugin.Loc.TranslateGameText(line.Dialogue);
                string speaker = string.Empty;
                if (!string.IsNullOrEmpty(line.Name))
                {
                    _lastSpeaker = plugin.Loc.TranslateGameText(line.Name);
                    speaker = _lastSpeaker;
                }
                else if (!string.IsNullOrEmpty(_lastSpeaker))
                {
                    speaker = _lastSpeaker;
                }

                // Populate line-by-line reader (single line stays Count==1 so Up/Down always repeats cleanly)
                string[] rawSegments = TextSanitizer.Sanitize(translatedWithNewlines, collapseNewlines: false).Split('\n');
                var readerLines = new List<string>(rawSegments.Length);
                for (int i = 0; i < rawSegments.Length; i++)
                {
                    string seg = rawSegments[i].Trim();
                    if (seg.Length == 0) continue;
                    if (readerLines.Count == 0 && !string.IsNullOrEmpty(speaker))
                    {
                        readerLines.Add(plugin.Loc.T("mod.ui.dialogue_speaker", speaker, seg));
                    }
                    else
                    {
                        readerLines.Add(seg);
                    }
                }
                plugin.FocusManager?.SetDialogueLines(readerLines);

                string msg = !string.IsNullOrEmpty(speaker)
                    ? plugin.Loc.T("mod.ui.dialogue_speaker", speaker, translatedWithNewlines)
                    : translatedWithNewlines;

                // Queue the first line of a newly opened dialogue so event-driven speech
                // (travel departure, road animal, love gain, quest completion/rewards, autosave) is NEVER cut off;
                // subsequent user-advanced lines interrupt cleanly for responsive skipping.
                SpeechPriority priority = _isFirstDialogueLineInOpen ? SpeechPriority.Queued : SpeechPriority.Interrupt;
                _isFirstDialogueLineInOpen = false;

                plugin.Speech.Enqueue(msg, priority);
                plugin.RecordGameplayMessage(BufferCategory.Dialogue, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DialogueBubble.StartLine", ex);
            }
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

        private static void DialogueUI_CloseEnd_Postfix()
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
                if (plugin == null || interaction == null || !plugin.CanSpeakGameEvent()) return;

                string rawPrompt = plugin.Loc.TranslateGameText(interaction.Info.DialogueLine);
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

                // Always fall back to prompt if choice is empty so the popup is never silent.
                string prompt = (plugin.Settings.EffectiveAnnounceGameDescriptions || string.IsNullOrEmpty(choice))
                    ? rawPrompt
                    : string.Empty;

                string unavailable = !EffectsHelper.IsInteractionChoicePossible(interaction.Info.MainChoice)
                    ? plugin.Loc.T("mod.ui.disabled")
                    : string.Empty;

                var popupLines = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(rawPrompt)) popupLines.Add(rawPrompt);
                string choiceLine = !string.IsNullOrEmpty(unavailable)
                    ? plugin.Loc.JoinSentences(choice, unavailable)
                    : choice;
                if (!string.IsNullOrWhiteSpace(choiceLine)) popupLines.Add(choiceLine);
                string cancelText = plugin.Loc.TranslateGameText("Nevermind.");
                if (!string.IsNullOrWhiteSpace(cancelText)) popupLines.Add(cancelText);
                plugin.FocusManager?.SetInteractionLines(popupLines);

                string msg = plugin.Loc.JoinSentences(prompt, choice, unavailable);
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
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
                if (plugin == null || deliveryActionData == null || !plugin.CanSpeakGameEvent()) return;

                var info = deliveryActionData.DeliveryInfo;
                plugin.FocusManager?.SetDeliveryLines(new[]
                {
                    plugin.Loc.T("mod.line.delivery_header"),
                    plugin.Loc.T("mod.line.delivery_bottles", info.MilkCount, info.PricePerBottle),
                    plugin.Loc.T("mod.line.delivery_total", info.Money),
                    plugin.Loc.T("mod.line.press_continue")
                });
                string msg = plugin.Loc.T("mod.ui.delivery_receipt", info.MilkCount, info.PricePerBottle, info.Money);
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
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
                if (plugin == null || !plugin.CanSpeakGameEvent()) return;

                string dist = plugin.Loc.T("pattern.meters", PlayerData.DailyDistance);
                var nightLines = new List<string>(7);
                if (isPassedOut)
                {
                    nightLines.Add(plugin.Loc.T("mod.night.passed_out"));
                }
                nightLines.Add(plugin.Loc.T("pattern.day", PlayerData.Day));
                nightLines.Add(plugin.Loc.T("mod.line.night_milk", PlayerData.DailyMilk));
                nightLines.Add(plugin.Loc.T("mod.line.night_earned", PlayerData.DailyMoney));
                nightLines.Add(plugin.Loc.T("mod.line.night_total", PlayerData.Money));
                nightLines.Add(plugin.Loc.T("mod.line.night_distance", dist));
                nightLines.Add(plugin.Loc.T("mod.line.press_sleep"));
                plugin.FocusManager?.SetNightSummaryLines(nightLines);

                string summary = plugin.Loc.T("mod.ui.night_summary", PlayerData.Day, PlayerData.DailyMilk, PlayerData.DailyMoney, PlayerData.Money, dist);
                string msg = isPassedOut
                    ? plugin.Loc.JoinSentences(plugin.Loc.T("mod.night.passed_out"), summary)
                    : summary;
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("NightPanel.Setup", ex);
            }
        }

        private static void FarmPanelResults_Open_Postfix()
        {
            try
            {
                ScreenDetector.IsFarmResultsOpen = true;
                ScreenDetector.IsFarmResultsClosing = false;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.CanSpeakGameEvent()) return;

                var results = FarmCowManager.ComputedResults;
                var parts = new List<string>(results.Count);
                var resultLines = new List<string>(results.Count + 2)
                {
                    plugin.Loc.T("mod.line.milk_collected_header")
                };
                for (int i = 0; i < results.Count; i++)
                {
                    var item = results[i];
                    if (item != null && item.DataObject != null)
                    {
                        string entry = $"{item.Amount} {plugin.Loc.TranslateGameText(item.DataObject.DisplayName)}";
                        parts.Add(entry);
                        resultLines.Add(entry);
                    }
                }
                if (parts.Count == 0)
                {
                    resultLines.Add("0");
                }
                resultLines.Add(plugin.Loc.T("mod.line.press_continue"));
                plugin.SetFarmResultsLines(resultLines);

                string summary = parts.Count > 0 ? string.Join(", ", parts) : "0";
                string msg = plugin.Loc.T("mod.ui.cow_milk_results", summary);
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FarmPanelResults.Open", ex);
            }
        }

        private static void FarmPanelResults_Closed_Postfix()
        {
            try
            {
                ScreenDetector.IsFarmResultsOpen = false;
                ScreenDetector.IsFarmResultsClosing = false;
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

        private static void FarmCowHappinessBar_LevelUp_Postfix()
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.CanSpeakGameEvent()) return;

                int lvl = FarmCowManager.HappinessLevelResult + 1;
                int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
                string msg = plugin.Loc.T("mod.ui.cow_happiness", lvl, FarmCowManager.HappinessValueResult, nextReq);
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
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
                if (string.IsNullOrWhiteSpace(text)) return;

                plugin.Speech.Enqueue(
                    plugin.Loc.T("mod.ui.tooltip", plugin.Loc.TranslateGameText(text)),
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

        private static void Letters_OpenFirstTime_Postfix()
        {
            try
            {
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
