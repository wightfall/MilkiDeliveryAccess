using System;
using System.Collections.Generic;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Reflection;
using TMPro;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Gameplay event hooks for sound playback tracking, speed tutorial bubble, empty quest UI guard,
    /// road animal spawns, day/night transitions, energy warnings, quests, and villager trust gains.
    /// Respects Application.isFocused, ModSettingsData toggles, SpeechQueue coalescing, and MessageBuffer recording.
    /// </summary>
    internal static class GameplayPatches
    {
        private static bool _announcedSpeedTuto;

        /// <summary>
        /// Monotonic counter incremented whenever the game's <see cref="SoundsManager.PlaySound"/> actually plays
        /// a non-preview sound effect this frame. Used by <see cref="AudioBeaconSystem.RunWithCueFallback"/>
        /// to guarantee zero double-play between game SFX and mod UI cues.
        /// </summary>
        internal static int GameSoundPlayCount { get; private set; }

        internal static void ResetSessionFlags()
        {
            _announcedSpeedTuto = false;
        }

        [HarmonyPatch(typeof(SoundsManager), nameof(SoundsManager.PlaySound))]
        [HarmonyPrefix]
        private static void SoundsManager_PlaySound_Prefix(ESoundName soundName, out bool __state)
        {
            __state = false;
            if (soundName == ESoundName.None || AudioBeaconSystem.IsInternalPreview)
            {
                return;
            }

            var played = GameReflection.GetSoundsPlayedThisFrame();
            if (played != null && played.Contains(soundName))
            {
                return;
            }

            var dict = GameReflection.GetSoundsDict();
            if (dict != null && dict.TryGetValue(soundName, out var list) && list != null && list.Count > 0)
            {
                __state = true;
            }
        }

        [HarmonyPatch(typeof(SoundsManager), nameof(SoundsManager.PlaySound))]
        [HarmonyPostfix]
        private static void SoundsManager_PlaySound_Postfix(bool __state)
        {
            if (__state)
            {
                GameSoundPlayCount++;
            }
        }

        [HarmonyPatch(typeof(SpeedButtonsController), nameof(SpeedButtonsController.Refresh))]
        [HarmonyPostfix]
        private static void SpeedButtonsController_Refresh_Postfix(SpeedButtonsController __instance)
        {
            if (_announcedSpeedTuto || __instance == null) return;

            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            var bubble = GameReflection.GetField<GameObject>(GameReflection.SpeedButtons_TutoBubble, __instance);
            if (bubble == null || !bubble.activeSelf) return;

            _announcedSpeedTuto = true;
            var tmps = bubble.GetComponentsInChildren<TMP_Text>(includeInactive: false);
            var parts = new List<string>(tmps.Length);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < tmps.Length; i++)
            {
                string raw = TextSanitizer.Sanitize(tmps[i].text, collapseNewlines: true);
                if (!string.IsNullOrEmpty(raw) && seen.Add(raw))
                {
                    parts.Add(plugin.Loc.TranslateGameText(raw));
                }
            }

            if (parts.Count > 0)
            {
                string msg = plugin.Loc.JoinSentences(parts.ToArray());
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                plugin.RecordGameplayMessage(BufferCategory.Travel, msg);
            }
        }

        [HarmonyPatch(typeof(QuestsUI), "Refresh")]
        [HarmonyPrefix]
        private static bool QuestsUI_Refresh_Prefix()
        {
            var visible = QuestsManager.GetVisibleQuests();
            if (visible == null || visible.Count == 0)
            {
                MilkiDeliveryAccessPlugin.Log?.LogWarning("QuestsUI.Refresh skipped: no visible quests.");
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(ActionsManager), nameof(ActionsManager.CompleteAction))]
        [HarmonyPrefix]
        private static bool ActionsManager_CompleteAction_Prefix()
        {
            var current = GameReflection.GetField<ActionData>(GameReflection.ActionsManager_CurrentActionData, null);
            if (current == null)
            {
                MilkiDeliveryAccessPlugin.LogDebug("ActionsManager.CompleteAction skipped: no active ActionData.");
                if (Singleton<UIManager>.HasInstance)
                {
                    UIManager.RefreshMenuStatus();
                }
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(ActionsManager), nameof(ActionsManager.CancelAction))]
        [HarmonyPrefix]
        private static bool ActionsManager_CancelAction_Prefix()
        {
            var current = GameReflection.GetField<ActionData>(GameReflection.ActionsManager_CurrentActionData, null);
            if (current == null)
            {
                MilkiDeliveryAccessPlugin.LogDebug("ActionsManager.CancelAction skipped: no active ActionData.");
                if (Singleton<UIManager>.HasInstance)
                {
                    UIManager.RefreshMenuStatus();
                }
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(RoadEventsManager), "SpawnRandomAnimal")]
        [HarmonyPostfix]
        private static void RoadEventsManager_SpawnRandomAnimal_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;

            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing, pan: 0.6f);
            string cueMsg = plugin.Loc.T("key.catch_animal.desc");
            plugin.RecordGameplayMessage(BufferCategory.Travel, cueMsg);
            if (!SettingsData.IsAutoClickAnimals && plugin.Settings.AutoAnnouncePassingObjects)
            {
                plugin.Speech.Enqueue(cueMsg, SpeechPriority.Queued);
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
            string msg = $"{phase}, {time}";
            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
            plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);
        }

        [HarmonyPatch(typeof(DayNightManager), nameof(DayNightManager.StartNewDay))]
        [HarmonyPostfix]
        private static void DayNightManager_StartNewDay_Postfix()
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;
            if (PlayerData.Day <= 0) return;

            plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, plugin.Loc.T("pattern.day", PlayerData.Day));
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.ChangeEnergy))]
        [HarmonyPrefix]
        private static void PlayerData_ChangeEnergy_Prefix(out int __state)
        {
            __state = PlayerData.Energy;
        }

        [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.ChangeEnergy))]
        [HarmonyPostfix]
        private static void PlayerData_ChangeEnergy_Postfix(int __state)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null) return;
            if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

            if (__state > 0 && PlayerData.Energy <= 0)
            {
                string lowMsg = $"{plugin.Loc.TranslateGameText("Slow")}, {plugin.Loc.T("mod.ui.cost_energy", 0)}";
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, lowMsg);
            }
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.StartQuest))]
        [HarmonyPostfix]
        private static void Quest_StartQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            string msg = plugin.Loc.T("mod.ui.quest_new", plugin.Loc.TranslateGameText(__instance.DisplayedName));
            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
            plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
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
            plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
        }

        [HarmonyPatch(typeof(Quest), nameof(Quest.CompleteQuest))]
        [HarmonyPostfix]
        private static void Quest_CompleteQuest_Postfix(Quest __instance)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || __instance == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
            string msg = plugin.Loc.T("mod.ui.quest_completed", plugin.Loc.TranslateGameText(__instance.DisplayedName));
            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
            plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
        }

        [HarmonyPatch(typeof(FullScreenAnimationsManager), nameof(FullScreenAnimationsManager.LaunchLoveGain))]
        [HarmonyPostfix]
        private static void FullScreenAnimationsManager_LaunchLoveGain_Postfix(CharacterData characterData)
        {
            var plugin = MilkiDeliveryAccessPlugin.Instance;
            if (plugin == null || !plugin.CanSpeakGameEvent()) return;
            plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);

            string baseMsg = plugin.Loc.T("mod.ui.love_gain");
            string msg;
            if (characterData != null && characterData.DataObject != null)
            {
                string charName = plugin.Loc.TranslateGameText(characterData.DataObject.DisplayName);
                msg = $"{charName}: {baseMsg}";
            }
            else
            {
                msg = baseMsg;
            }

            plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
            plugin.RecordGameplayMessage(BufferCategory.Deliveries, msg);
        }
    }
}
