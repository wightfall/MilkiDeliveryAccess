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
        internal static List<(string Query, bool CycleFromNext)> CollectSearchSteps(
            FirstLetterNavigator nav,
            ModInput input)
        {
            var steps = new List<(string Query, bool CycleFromNext)>();
            var chars = input.TypedChars;
            for (int i = 0; i < chars.Count; i++)
            {
                if (!nav.TryProcessCharacter(chars[i], out string query, out bool cycleFromNext))
                {
                    continue;
                }

                // When multiple characters arrive in the same frame and extend the current prefix
                // (e.g. "ba" or "bz" via fast typing or queue_text), replace the intermediate prefix
                // step so focus only moves on the final prefix and never silently shifts on a prefix miss.
                if (!cycleFromNext && steps.Count > 0)
                {
                    steps[steps.Count - 1] = (query, false);
                }
                else
                {
                    steps.Add((query, cycleFromNext));
                }
            }

            return steps;
        }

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

            var steps = CollectSearchSteps(nav, input);
            if (steps.Count == 0)
            {
                return false;
            }

            int workingIndex = currentIndex;
            bool anyWrapped = false;
            FirstLetterMatchResult last = default;
            for (int i = 0; i < steps.Count; i++)
            {
                last = FirstLetterNavigator.FindMatch(labels, workingIndex, steps[i].Query, steps[i].CycleFromNext, settings.WrapMenus);
                if (last.Wrapped)
                {
                    anyWrapped = true;
                }
                if (last.Matched)
                {
                    workingIndex = last.Index;
                }
            }

            if (last.Matched)
            {
                if (anyWrapped || last.Wrapped)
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
