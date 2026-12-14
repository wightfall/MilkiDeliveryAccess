using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Input;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Shared first-letter / multi-character type-ahead navigation helper for Unity-side list controllers
    /// (<see cref="FocusManager"/>, <see cref="MapNavigator"/>, <see cref="FarmShopInventoryController"/>).
    /// Handles Unicode/Thai combining marks, same-frame synthetic batches (queue_text), wrap chime,
    /// boundary tick, and localized no-match feedback.
    /// </summary>
    internal static class FirstLetterHelper
    {
        internal static bool TryHandle(
            FirstLetterNavigator nav,
            ModInput input,
            IReadOnlyList<string> labels,
            int currentIndex,
            ModSettingsData settings,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            PrismSpeechService speech,
            out int matchedIndex)
        {
            matchedIndex = currentIndex;
            if (!settings.FirstLetterNavigation || !input.HasTypedText || labels.Count == 0)
            {
                return false;
            }

            int workingIndex = currentIndex;
            bool hadNavigableChar = false;
            FirstLetterMatchResult last = default;
            var chars = input.TypedChars;
            for (int i = 0; i < chars.Count; i++)
            {
                if (!nav.TryProcessCharacter(chars[i], out string query, out bool cycleFromNext))
                {
                    continue;
                }

                hadNavigableChar = true;
                last = FirstLetterNavigator.FindMatch(labels, workingIndex, query, cycleFromNext, settings.WrapMenus);
                if (last.Matched)
                {
                    workingIndex = last.Index;
                }
            }

            if (!hadNavigableChar)
            {
                return false;
            }

            if (last.Matched)
            {
                if (last.Wrapped)
                {
                    audio.PlayModCue(ModAudioCue.UiWrap);
                }
                matchedIndex = last.Index;
                return true;
            }

            audio.PlayModCue(ModAudioCue.UiBoundary);
            if (settings.AnnounceFirstLetterNoMatch && !last.HitBoundary && last.Query.Length > 0)
            {
                string noMatch = TextSanitizer.NormalizeForSpeech(loc.T("mod.first_letter.no_match", last.Query), loc.CurrentLanguage);
                if (!string.IsNullOrEmpty(noMatch))
                {
                    speech.Enqueue(noMatch, settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued);
                }
            }

            return false;
        }
    }
}
