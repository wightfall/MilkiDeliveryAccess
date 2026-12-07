using HarmonyLib;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Speech;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Gameplay event hooks for road animal spawns, day/night transitions, quests, and villager trust gains.
    /// Respects Application.isFocused, ModSettingsData toggles, and SpeechQueue coalescing.
    /// </summary>
    internal static class GameplayPatches
    {
        [HarmonyPatch(typeof(RoadEventsManager), "SpawnRandomAnimal")]
        [HarmonyPostfix]
        private static void RoadEventsManager_SpawnRandomAnimal_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing, pan: 0.6f);
            if (!SettingsData.IsAutoClickAnimals && plugin.Settings.AutoAnnouncePassingObjects)
            {
                plugin.Speech.Enqueue(plugin.Loc.T("key.catch_animal.desc"), SpeechPriority.Queued);
            }
        }

        [HarmonyPatch(typeof(DayNightManager), "ChangeDayState")]
        [HarmonyPostfix]
        private static void DayNightManager_ChangeDayState_Postfix(EDayState newDayState)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

            string phase = plugin.Loc.T("mod.daystate." + newDayState.ToString().ToLowerInvariant());
            string time = plugin.Loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            plugin.Speech.Enqueue($"{phase}, {time}", SpeechPriority.Queued);
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.StartQuest))]
        [HarmonyPostfix]
        private static void Quest_StartQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            plugin.Speech.Enqueue(
                plugin.Loc.T("mod.ui.quest_new", plugin.Loc.TranslateGameText(__instance.DisplayedName)),
                SpeechPriority.Queued);
        }

        [HarmonyPatch(typeof(Quest), "ChangeStep")]
        [HarmonyPostfix]
        private static void Quest_ChangeStep_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);

            string name = plugin.Loc.TranslateGameText(__instance.DisplayedName);
            var objs = __instance.GetQuestObjectives();
            string latest = objs != null && objs.Count > 0
                ? plugin.Loc.TranslateGameText(objs[objs.Count - 1].Text)
                : string.Empty;

            string msg = plugin.Loc.JoinSentences(plugin.Loc.T("mod.ui.quest_step", name), latest);
            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.CompleteQuest))]
        [HarmonyPostfix]
        private static void Quest_CompleteQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            plugin.Speech.Enqueue(
                plugin.Loc.T("mod.ui.quest_completed", plugin.Loc.TranslateGameText(__instance.DisplayedName)),
                SpeechPriority.Queued);
        }

        [HarmonyPatch(typeof(FullScreenAnimationsManager), nameof(FullScreenAnimationsManager.LaunchLoveGain))]
        [HarmonyPostfix]
        private static void FullScreenAnimationsManager_LaunchLoveGain_Postfix(CharacterData characterData)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);

            string baseMsg = plugin.Loc.T("mod.ui.love_gain");
            if (characterData != null && characterData.DataObject != null)
            {
                string charName = plugin.Loc.TranslateGameText(characterData.DataObject.DisplayName);
                plugin.Speech.Enqueue($"{charName}: {baseMsg}", SpeechPriority.Queued);
            }
            else
            {
                plugin.Speech.Enqueue(baseMsg, SpeechPriority.Queued);
            }
        }
    }
}
