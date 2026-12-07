using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Systems;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Harmony hooks for immediate, clean screen-reader announcements of dialogues, shop bubbles,
    /// interaction popups, delivery receipts, end-of-day summaries, milk results, tooltips, and demo letters.
    /// </summary>
    internal static class DialogueAndPopupPatches
    {
        private static string _lastSpeaker = string.Empty;

        [HarmonyPatch(typeof(DialogueBubble), nameof(DialogueBubble.StartLine))]
        [HarmonyPostfix]
        private static void DialogueBubble_StartLine_Postfix(DialogueLine line)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            string rawText = TextSanitizer.Sanitize(line.Dialogue, collapseNewlines: true);
            if (string.IsNullOrEmpty(rawText)) return;

            string translatedText = plugin.Loc.TranslateGameText(line.Dialogue);
            if (!string.IsNullOrEmpty(line.Name))
            {
                _lastSpeaker = plugin.Loc.TranslateGameText(line.Name);
                plugin.Speech.Output(plugin.Loc.T("mod.ui.dialogue_speaker", _lastSpeaker, translatedText), interrupt: true);
            }
            else if (!string.IsNullOrEmpty(_lastSpeaker))
            {
                plugin.Speech.Output(plugin.Loc.T("mod.ui.dialogue_speaker", _lastSpeaker, translatedText), interrupt: true);
            }
            else
            {
                plugin.Speech.Output(translatedText, interrupt: true);
            }
        }

        [HarmonyPatch(typeof(DialogueUI), nameof(DialogueUI.Open))]
        [HarmonyPrefix]
        private static void DialogueUI_Open_Prefix()
        {
            _lastSpeaker = string.Empty;
        }

        [HarmonyPatch(typeof(InteractionUI), nameof(InteractionUI.Open))]
        [HarmonyPostfix]
        private static void InteractionUI_Open_Postfix(InteractionData interaction)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            var sb = new StringBuilder();
            string prompt = plugin.Loc.TranslateGameText(interaction.Info.DialogueLine);
            if (!string.IsNullOrEmpty(prompt))
            {
                sb.Append(prompt);
            }

            string choice = plugin.Loc.TranslateGameText(interaction.Info.MainChoice.ContentText);
            if (!string.IsNullOrEmpty(choice))
            {
                if (sb.Length > 0) sb.Append(". ");
                sb.Append(choice);
            }

            string costs = plugin.FormatCosts(interaction.Info.MainChoice.CostEffects);
            if (!string.IsNullOrEmpty(costs))
            {
                sb.Append(" (").Append(costs).Append(")");
            }

            if (!EffectsHelper.IsInteractionChoicePossible(interaction.Info.MainChoice))
            {
                sb.Append(". ").Append(plugin.Loc.T("mod.ui.disabled"));
            }

            plugin.Speech.Output(sb.ToString(), interrupt: true);
        }

        [HarmonyPatch(typeof(DeliveryUI), nameof(DeliveryUI.Open))]
        [HarmonyPostfix]
        private static void DeliveryUI_Open_Postfix(DeliveryActionData deliveryActionData)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            var info = deliveryActionData.DeliveryInfo;
            plugin.Speech.Output(
                plugin.Loc.T("mod.ui.delivery_receipt", info.MilkCount, info.PricePerBottle, info.Money),
                interrupt: true);
        }

        [HarmonyPatch(typeof(NightPanel), nameof(NightPanel.Setup))]
        [HarmonyPostfix]
        private static void NightPanel_Setup_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            string dist = plugin.Loc.T("pattern.meters", PlayerData.DailyDistance);
            plugin.Speech.Output(
                plugin.Loc.T("mod.ui.night_summary", PlayerData.Day, PlayerData.DailyMilk, PlayerData.DailyMoney, PlayerData.Money, dist),
                interrupt: true);
        }

        [HarmonyPatch(typeof(FarmPanelResults), nameof(FarmPanelResults.Open))]
        [HarmonyPostfix]
        private static void FarmPanelResults_Open_Postfix()
        {
            ScreenDetector.IsFarmResultsOpen = true;
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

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
            plugin.Speech.Output(plugin.Loc.T("mod.ui.cow_milk_results", summary), interrupt: true);
        }

        [HarmonyPatch(typeof(FarmPanelResults), nameof(FarmPanelResults.OnResultsAnimatorClosed))]
        [HarmonyPostfix]
        private static void FarmPanelResults_Closed_Postfix()
        {
            ScreenDetector.IsFarmResultsOpen = false;
        }

        [HarmonyPatch(typeof(FarmCowHappinessBar), "LevelUp")]
        [HarmonyPostfix]
        private static void FarmCowHappinessBar_LevelUp_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            int lvl = FarmCowManager.HappinessLevelResult + 1;
            int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
            plugin.Speech.Output(plugin.Loc.T("mod.ui.cow_happiness", lvl, FarmCowManager.HappinessValueResult, nextReq), interrupt: false);
        }

        [HarmonyPatch(typeof(TooltipManager), nameof(TooltipManager.ActivateTooltip))]
        [HarmonyPostfix]
        private static void TooltipManager_ActivateTooltip_Postfix(string text)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.AutoReadTooltips) return;
            if (string.IsNullOrWhiteSpace(text)) return;

            plugin.Speech.Output(plugin.Loc.T("mod.ui.tooltip", plugin.Loc.TranslateGameText(text)), interrupt: false);
        }

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenLetter))]
        [HarmonyPostfix]
        private static void Letters_OpenLetter_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter();

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenEnding))]
        [HarmonyPostfix]
        private static void Letters_OpenEnding_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter();

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenFirstTimeMenu))]
        [HarmonyPostfix]
        private static void Letters_OpenFirstTime_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter();

        [HarmonyPatch(typeof(TEMP_LettersManager), nameof(TEMP_LettersManager.OpenBackToMenu))]
        [HarmonyPostfix]
        private static void Letters_OpenBackToMenu_Postfix() => MilkiDeliveryAccessPlugin.Instance?.FocusManager?.AnnounceAndFocusDemoLetter();
    }
}
