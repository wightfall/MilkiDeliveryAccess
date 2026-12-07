using HarmonyLib;
using MilkiDeliveryAccess.Core.Help;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Gameplay event hooks for road animal spawns, day/night transitions, quests, and villager trust gains.
    /// </summary>
    internal static class GameplayPatches
    {
        [HarmonyPatch(typeof(RoadEventsManager), "SpawnRandomAnimal")]
        [HarmonyPostfix]
        private static void RoadEventsManager_SpawnRandomAnimal_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;

            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing, pan: 0.6f);
            if (!SettingsData.IsAutoClickAnimals)
            {
                plugin.Speech.Output(plugin.Loc.T("key.catch_animal.desc"), interrupt: false);
            }
        }

        [HarmonyPatch(typeof(DayNightManager), "ChangeDayState")]
        [HarmonyPostfix]
        private static void DayNightManager_ChangeDayState_Postfix(EDayState newDayState)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

            string phase = plugin.Loc.T("mod.daystate." + newDayState.ToString().ToLowerInvariant());
            string time = plugin.Loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
            plugin.Speech.Output($"{phase}, {time}", interrupt: false);
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.StartQuest))]
        [HarmonyPostfix]
        private static void Quest_StartQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            plugin.Speech.Output(plugin.Loc.T("mod.ui.quest_new", plugin.Loc.TranslateGameText(__instance.DisplayedName)), interrupt: false);
        }

        [HarmonyPatch(typeof(Quest), "ChangeStep")]
        [HarmonyPostfix]
        private static void Quest_ChangeStep_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);

            string name = plugin.Loc.TranslateGameText(__instance.DisplayedName);
            var objs = __instance.GetQuestObjectives();
            string latest = objs != null && objs.Count > 0
                ? plugin.Loc.TranslateGameText(objs[objs.Count - 1].Text)
                : string.Empty;

            string msg = string.IsNullOrEmpty(latest)
                ? plugin.Loc.T("mod.ui.quest_step", name)
                : $"{plugin.Loc.T("mod.ui.quest_step", name)} {latest}";
            plugin.Speech.Output(msg, interrupt: false);
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.CompleteQuest))]
        [HarmonyPostfix]
        private static void Quest_CompleteQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            plugin.Speech.Output(plugin.Loc.T("mod.ui.quest_completed", plugin.Loc.TranslateGameText(__instance.DisplayedName)), interrupt: false);
        }

        [HarmonyPatch(typeof(FullScreenAnimationsManager), nameof(FullScreenAnimationsManager.LaunchLoveGain))]
        [HarmonyPostfix]
        private static void FullScreenAnimationsManager_LaunchLoveGain_Postfix(CharacterData characterData)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);

            string baseMsg = plugin.Loc.T("mod.ui.love_gain");
            if (characterData != null && characterData.DataObject != null)
            {
                string charName = plugin.Loc.TranslateGameText(characterData.DataObject.DisplayName);
                plugin.Speech.Output($"{charName}: {baseMsg}", interrupt: false);
            }
            else
            {
                plugin.Speech.Output(baseMsg, interrupt: false);
            }
        }
    }
}
