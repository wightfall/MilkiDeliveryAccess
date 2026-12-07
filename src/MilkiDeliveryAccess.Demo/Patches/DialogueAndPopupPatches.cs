using System.Collections.Generic;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Systems;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Harmony hooks for immediate, clean screen-reader announcements of dialogues, shop bubbles,
    /// interaction popups, delivery receipts, end-of-day summaries, milk results, tooltips, and demo letters.
    /// All announcements use language-aware JoinSentences and respect Application.isFocused.
    /// </summary>
    internal static class DialogueAndPopupPatches
    {
        private static string _lastSpeaker = string.Empty;

        internal static void ResetLastSpeaker()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(DialogueBubble), nameof(DialogueBubble.StartLine))]
        [HarmonyPostfix]
        private static void DialogueBubble_StartLine_Postfix(DialogueLine line)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            string rawText = TextSanitizer.Sanitize(line.Dialogue, collapseNewlines: true);
            if (string.IsNullOrEmpty(rawText)) return;

            string translatedText = plugin.Loc.TranslateGameText(line.Dialogue);
            string msg;
            if (!string.IsNullOrEmpty(line.Name))
            {
                _lastSpeaker = plugin.Loc.TranslateGameText(line.Name);
                msg = plugin.Loc.T("mod.ui.dialogue_speaker", _lastSpeaker, translatedText);
            }
            else if (!string.IsNullOrEmpty(_lastSpeaker))
            {
                msg = plugin.Loc.T("mod.ui.dialogue_speaker", _lastSpeaker, translatedText);
            }
            else
            {
                msg = translatedText;
            }

            plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
            plugin.RecordGameplayMessage(BufferCategory.Dialogue, msg);
        }

        [HarmonyPatch(typeof(DialogueUI), nameof(DialogueUI.Open))]
        [HarmonyPrefix]
        private static void DialogueUI_Open_Prefix()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(DialogueUI), "EndDialogue")]
        [HarmonyPostfix]
        private static void DialogueUI_EndDialogue_Postfix()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(DialogueUI), nameof(DialogueUI.OnDialogueUIAnimatorCloseEnd))]
        [HarmonyPostfix]
        private static void DialogueUI_CloseEnd_Postfix()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(ShopUI), nameof(ShopUI.Close))]
        [HarmonyPostfix]
        private static void ShopUI_Close_Postfix()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(InteractionUI), nameof(InteractionUI.Open))]
        [HarmonyPostfix]
        private static void InteractionUI_Open_Postfix(InteractionData interaction)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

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

            string msg = plugin.Loc.JoinSentences(prompt, choice, unavailable);
            plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
        }

        [HarmonyPatch(typeof(DeliveryUI), nameof(DeliveryUI.Open))]
        [HarmonyPostfix]
        private static void DeliveryUI_Open_Postfix(DeliveryActionData deliveryActionData)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            var info = deliveryActionData.DeliveryInfo;
            string msg = plugin.Loc.T("mod.ui.delivery_receipt", info.MilkCount, info.PricePerBottle, info.Money);
            plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
            plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
        }

        [HarmonyPatch(typeof(NightPanel), nameof(NightPanel.Setup))]
        [HarmonyPostfix]
        private static void NightPanel_Setup_Postfix(bool isPassedOut)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            string dist = plugin.Loc.T("pattern.meters", PlayerData.DailyDistance);
            string summary = plugin.Loc.T("mod.ui.night_summary", PlayerData.Day, PlayerData.DailyMilk, PlayerData.DailyMoney, PlayerData.Money, dist);
            string msg = isPassedOut
                ? plugin.Loc.JoinSentences(plugin.Loc.T("mod.night.passed_out"), summary)
                : summary;
            plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
            plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);
        }

        [HarmonyPatch(typeof(FarmPanelResults), nameof(FarmPanelResults.Open))]
        [HarmonyPostfix]
        private static void FarmPanelResults_Open_Postfix()
        {
            ScreenDetector.IsFarmResultsOpen = true;
            ScreenDetector.IsFarmResultsClosing = false;
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            var results = FarmCowManager.ComputedResults;
            var parts = new List<string>(results.Count);
            for (int i = 0; i < results.Count; i++)
            {
                var item = results[i];
                if (item != null && item.DataObject != null)
                {
                    parts.Add($"{item.Amount} {plugin.Loc.TranslateGameText(item.DataObject.DisplayName)}");
                }
            }
            string summary = parts.Count > 0 ? string.Join(", ", parts) : "0";
            string msg = plugin.Loc.T("mod.ui.cow_milk_results", summary);
            plugin.Speech.Enqueue(msg, SpeechPriority.Interrupt);
            plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
        }

        [HarmonyPatch(typeof(FarmPanelResults), nameof(FarmPanelResults.OnResultsAnimatorClosed))]
        [HarmonyPostfix]
        private static void FarmPanelResults_Closed_Postfix()
        {
            ScreenDetector.IsFarmResultsOpen = false;
            ScreenDetector.IsFarmResultsClosing = false;
        }

        [HarmonyPatch(typeof(FarmCowHappinessBar), "LevelUp")]
        [HarmonyPostfix]
        private static void FarmCowHappinessBar_LevelUp_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            int lvl = FarmCowManager.HappinessLevelResult + 1;
            int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
            string msg = plugin.Loc.T("mod.ui.cow_happiness", lvl, FarmCowManager.HappinessValueResult, nextReq);
            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
            plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
        }

        [HarmonyPatch(typeof(TooltipManager), nameof(TooltipManager.ActivateTooltip))]
        [HarmonyPostfix]
        private static void TooltipManager_ActivateTooltip_Postfix(string text)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.AutoReadTooltips || !plugin.CanSpeakGameEvent()) return;
            if (string.IsNullOrWhiteSpace(text)) return;

            plugin.Speech.Enqueue(
                plugin.Loc.T("mod.ui.tooltip", plugin.Loc.TranslateGameText(text)),
                SpeechPriority.Queued);
        }

        // Demo Letters are announced once via FocusManager.OnScreenChanged(ScreenId.DemoLetters)
        // (and deduplicated inside AnnounceAndFocusDemoLetter), eliminating the startup double-speak bug.
        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenLetter))]
        [HarmonyPostfix]
        private static void Letters_OpenLetter_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenEnding))]
        [HarmonyPostfix]
        private static void Letters_OpenEnding_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenFirstTimeMenu))]
        [HarmonyPostfix]
        private static void Letters_OpenFirstTime_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenBackToMenu))]
        [HarmonyPostfix]
        private static void Letters_OpenBackToMenu_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter(useQueuedPriority: true);
    }
}
