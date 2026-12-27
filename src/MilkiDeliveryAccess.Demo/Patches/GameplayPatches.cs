using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Diagnostics;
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
    /// road animal spawns, day/night transitions, energy warnings, quests & quest rewards received,
    /// floating resource change FX, autosaves, tent unlock, HUD notification badges, and villager trust gains.
    /// Every hook is registered individually via <see cref="ResilientPatcher"/> and wrapped in try/catch.
    /// </summary>
    internal static class GameplayPatches
    {
        private const string Group = "GameplayPatches";
        private const float AutosaveThrottleSeconds = 2f;

        private static bool _announcedSpeedTuto;
        private static int _newDayFrame = -1;
        private static bool _hasEnteredGameplay;
        private static float _lastAutosaveAnnouncedTime = -10f;

        private static int _questRewardDepth;
        private static int _completeQuestDepth;
        private static int _suppressResourceFxDepth;
        private static int _suppressQuestBadgeDepth;
        private static readonly Dictionary<Quest, string> _pendingQuestRewards = new Dictionary<Quest, string>();

        internal static bool PendingInventoryFirstItemWasNew { get; private set; }

        private static bool _badgeBaselineInitialized;
        private static bool _lastHadUnreadQuest;
        private static bool _lastHadNewItem;
        private static string? _deferredRoadAnimalCue;

        /// <summary>
        /// Monotonic counter incremented whenever the game's <see cref="SoundsManager.PlaySound"/> actually plays
        /// a non-preview sound effect this frame. Used by <see cref="AudioBeaconSystem.RunWithCueFallback"/>
        /// to guarantee zero double-play between game SFX and mod UI cues.
        /// </summary>
        internal static int GameSoundPlayCount { get; private set; }

        internal static void ResetSessionFlags()
        {
            _announcedSpeedTuto = false;
            OnSceneChanged();
        }

        internal static void OnSceneChanged()
        {
            _hasEnteredGameplay = false;
            _lastAutosaveAnnouncedTime = -10f;
            _questRewardDepth = 0;
            _completeQuestDepth = 0;
            _suppressResourceFxDepth = 0;
            _suppressQuestBadgeDepth = 0;
            PendingInventoryFirstItemWasNew = false;
            _pendingQuestRewards.Clear();
            _badgeBaselineInitialized = false;
            _lastHadUnreadQuest = false;
            _lastHadNewItem = false;
            _deferredRoadAnimalCue = null;
        }

        internal static string? ConsumeDeferredRoadAnimalCue()
        {
            string? pending = _deferredRoadAnimalCue;
            _deferredRoadAnimalCue = null;
            return pending;
        }

        internal static void MarkGameplayEntered()
        {
            _hasEnteredGameplay = true;
        }

        internal static void BeginSuppressResourceFx()
        {
            _suppressResourceFxDepth++;
        }

        internal static void EndSuppressResourceFx()
        {
            if (_suppressResourceFxDepth > 0)
            {
                _suppressResourceFxDepth--;
            }
        }

        internal static bool ConsumePendingInventoryFirstItemWasNew()
        {
            bool val = PendingInventoryFirstItemWasNew;
            PendingInventoryFirstItemWasNew = false;
            return val;
        }

        internal static void Register(Harmony harmony, PatchHealthReport report, ManualLogSource? logger)
        {
            Type self = typeof(GameplayPatches);
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SoundsManager_PlaySound", "SoundsManager", "PlaySound", self, prefixMethodName: nameof(SoundsManager_PlaySound_Prefix), postfixMethodName: nameof(SoundsManager_PlaySound_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SpeedButtonsController_Refresh", "SpeedButtonsController", "Refresh", self, postfixMethodName: nameof(SpeedButtonsController_Refresh_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "QuestsUI_Refresh", "QuestsUI", "Refresh", self, prefixMethodName: nameof(QuestsUI_Refresh_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "InventoryUI_Open", "InventoryUI", "Open", self, prefixMethodName: nameof(InventoryUI_Open_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "ActionsManager_CompleteAction", "ActionsManager", "CompleteAction", self, prefixMethodName: nameof(ActionsManager_CompleteAction_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "ActionsManager_CancelAction", "ActionsManager", "CancelAction", self, prefixMethodName: nameof(ActionsManager_CancelAction_Prefix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "RoadEventsManager_SpawnRandomAnimal", "RoadEventsManager", "SpawnRandomAnimal", self, postfixMethodName: nameof(RoadEventsManager_SpawnRandomAnimal_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DayNightManager_ChangeDayState", "DayNightManager", "ChangeDayState", self, prefixMethodName: nameof(DayNightManager_ChangeDayState_Prefix), postfixMethodName: nameof(DayNightManager_ChangeDayState_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "DayNightManager_StartNewDay", "DayNightManager", "StartNewDay", self, prefixMethodName: nameof(DayNightManager_StartNewDay_Prefix), postfixMethodName: nameof(DayNightManager_StartNewDay_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "PlayerData_ChangeEnergy", "PlayerData", "ChangeEnergy", self, prefixMethodName: nameof(PlayerData_ChangeEnergy_Prefix), postfixMethodName: nameof(PlayerData_ChangeEnergy_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Quest_StartQuest", "Quest", "StartQuest", self, prefixMethodName: nameof(Quest_StartOrStep_Prefix), postfixMethodName: nameof(Quest_StartQuest_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Quest_ChangeStep", "Quest", "ChangeStep", self, prefixMethodName: nameof(Quest_StartOrStep_Prefix), postfixMethodName: nameof(Quest_ChangeStep_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Quest_CompleteQuest", "Quest", "CompleteQuest", self, prefixMethodName: nameof(Quest_CompleteQuest_Prefix), postfixMethodName: nameof(Quest_CompleteQuest_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "Quest_GiveRewards", "Quest", "GiveRewards", self, prefixMethodName: nameof(Quest_GiveRewards_Prefix), postfixMethodName: nameof(Quest_GiveRewards_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "BikeFX_AddResourceChangeFX", "BikeFX", "AddResourceChangeFX", self, postfixMethodName: nameof(BikeFX_AddResourceChangeFX_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveManager_LoadMainAndSettingsSave", "SaveManager", "LoadMainAndSettingsSave", self, postfixMethodName: nameof(SaveManager_SyncSettingsSaveData_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveManager_SaveSettings", "SaveManager", "SaveSettings", self, postfixMethodName: nameof(SaveManager_SyncSettingsSaveData_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "SaveManager_BuildAndSaveMain", "SaveManager", "BuildAndSaveMain", self, postfixMethodName: nameof(SaveManager_BuildAndSaveMain_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "UpgradesData_LevelUpUpgrade", "UpgradesData", "LevelUpUpgrade", self, postfixMethodName: nameof(UpgradesData_LevelUpUpgrade_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "ProgressData_UnblockPath", "ProgressData", "UnblockPath", self, postfixMethodName: nameof(ProgressData_UnblockPath_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "HUDMenuButtons_Refresh", "HUDMenuButtons", "Refresh", self, postfixMethodName: nameof(HUDMenuButtons_Refresh_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "FullScreenAnimationsManager_LaunchLoveGain", "FullScreenAnimationsManager", "LaunchLoveGain", self, postfixMethodName: nameof(FullScreenAnimationsManager_LaunchLoveGain_Postfix));
            ResilientPatcher.ApplyHook(harmony, report, logger, Group, "MenuPanelSettings_OnToggleAutoClickAnimals", "MenuPanelSettings", "OnToggleAutoClickAnimals", self, postfixMethodName: nameof(MenuPanelSettings_OnToggleAutoClickAnimals_Postfix));
        }

        private static void SaveManager_SyncSettingsSaveData_Postfix()
        {
            try
            {
                // Vanilla SaveManager.SettingsSaveData is a static field initialized once at type-load instead of forwarding _settingsSaveData.
                // Keeping it synced ensures SettingsData.LoadSave() preserves IsAutoClickAnimals and IsBigCursor across scene loads!
                if (GameReflection.SaveManager_SettingsSaveData != null)
                {
                    object? raw = GameReflection.SaveManager_SettingsSaveData.GetValue(null);
                    if (raw is SettingsSaveData latest)
                    {
                        SaveManager.SettingsSaveData = latest;
                    }
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SaveManager.SyncSettingsSaveData", ex);
            }
        }

        private static void InventoryUI_Open_Prefix(InventoryUI __instance)
        {
            try
            {
                PendingInventoryFirstItemWasNew = false;
                if (PlayerData.Inventory != null && PlayerData.Inventory.Items != null && PlayerData.Inventory.Items.Count > 0)
                {
                    // Snapshot item 0's IsNew BEFORE InventoryUI.Open() -> Refresh() -> SetSelectedItem() clears it to false.
                    PendingInventoryFirstItemWasNew = PlayerData.Inventory.Items[0] != null && PlayerData.Inventory.Items[0].IsNew;
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("InventoryUI.Open.Prefix", ex);
            }
        }

        private static void SoundsManager_PlaySound_Prefix(ESoundName soundName, out bool __state)
        {
            __state = false;
            try
            {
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
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SoundsManager.PlaySound.Prefix", ex);
            }
        }

        private static void SoundsManager_PlaySound_Postfix(bool __state)
        {
            if (__state)
            {
                GameSoundPlayCount++;
            }
        }

        private static void SpeedButtonsController_Refresh_Postfix(SpeedButtonsController __instance)
        {
            try
            {
                if (_announcedSpeedTuto || __instance == null) return;

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.CanSpeakGameEvent()) return;

                var bubble = GameReflection.GetField<GameObject>(GameReflection.SpeedButtons_TutoBubble, __instance);
                // The bubble is switched on at a stop too, but its parent only shows during a trip.
                if (bubble == null || !bubble.activeInHierarchy || TripManager.State != ETripState.Traveling) return;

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
                    _announcedSpeedTuto = true;
                    string msg = plugin.Loc.JoinSentences(parts.ToArray());
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                    plugin.RecordGameplayMessage(BufferCategory.Travel, msg);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SpeedButtonsController.Refresh", ex);
            }
        }

        private static bool QuestsUI_Refresh_Prefix()
        {
            try
            {
                var visible = QuestsManager.GetVisibleQuests();
                if (visible == null || visible.Count == 0)
                {
                    MilkiDeliveryAccessPlugin.Log?.LogWarning("QuestsUI.Refresh skipped: no visible quests.");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("QuestsUI.Refresh", ex);
                return true;
            }
        }

        private static bool ActionsManager_CompleteAction_Prefix()
        {
            try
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
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("ActionsManager.CompleteAction", ex);
                return true;
            }
        }

        private static bool ActionsManager_CancelAction_Prefix()
        {
            try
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
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("ActionsManager.CancelAction", ex);
                return true;
            }
        }

        private static void RoadEventsManager_SpawnRandomAnimal_Postfix()
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                string cueMsg = plugin.Loc.T(SettingsData.IsAutoClickAnimals ? "mod.animal_passing_auto" : "mod.animal_passing");
                plugin.RecordGameplayMessage(BufferCategory.Travel, cueMsg);
                if (!plugin.CanSpeakGameEvent()) return;

                plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing, pan: 0.6f);
                if (!SettingsData.IsAutoClickAnimals && plugin.Settings.AutoAnnouncePassingObjects)
                {
                    // When spawned during ConfirmDestination() while MapUI is still closing, defer briefly
                    // so OnEnteredTraveling() emits "Traveling to ..." FIRST and queues the animal cue right after.
                    bool mapOrMenuClosing = Singleton<UIManager>.HasInstance && UIManager.IsAnyMenuOpened;
                    if (mapOrMenuClosing)
                    {
                        _deferredRoadAnimalCue = cueMsg;
                    }
                    else
                    {
                        plugin.Speech.Enqueue(cueMsg, SpeechPriority.Queued);
                    }
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("RoadEventsManager.SpawnRandomAnimal", ex);
            }
        }

        private static void DayNightManager_ChangeDayState_Prefix(EDayState newDayState, out bool __state)
        {
            __state = false;
            try
            {
                __state = Singleton<DayNightManager>.HasInstance && DayNightManager.DayState != newDayState;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DayNightManager.ChangeDayState.Prefix", ex);
            }
        }

        private static void DayNightManager_ChangeDayState_Postfix(EDayState newDayState, bool __state)
        {
            try
            {
                if (!__state) return;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

                string phase = plugin.Loc.T("mod.daystate." + newDayState.ToString().ToLowerInvariant());
                string time = plugin.Loc.TranslateGameText($"{PlayerData.GetDisplayedTimeOfDay()} {PlayerData.GetDisplayedAmPm().ToUpperInvariant()}");
                string msg = $"{phase}, {time}";
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);

                // On waking and on loading a save, the location announcement that follows already says the phase and time.
                bool spokenWithLocation = Time.frameCount == _newDayFrame || TripManager.State == ETripState.None;
                if (!spokenWithLocation && plugin.CanSpeakGameEvent())
                {
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DayNightManager.ChangeDayState", ex);
            }
        }

        private static void DayNightManager_StartNewDay_Prefix()
        {
            _newDayFrame = Time.frameCount;
        }

        private static void DayNightManager_StartNewDay_Postfix()
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;
                if (PlayerData.Day <= 0) return;

                string day = plugin.Loc.T("pattern.day", PlayerData.Day);
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, day);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Speech.Enqueue(day, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("DayNightManager.StartNewDay", ex);
            }
        }

        private static void PlayerData_ChangeEnergy_Prefix(out int __state)
        {
            __state = 0;
            try
            {
                __state = PlayerData.Energy;
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("PlayerData.ChangeEnergy.Prefix", ex);
            }
        }

        private static void PlayerData_ChangeEnergy_Postfix(int __state)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

                if (__state > 0 && PlayerData.Energy <= 0)
                {
                    if (plugin.Settings.AnnounceVisualCues)
                    {
                        string slowMsg = plugin.Loc.T("mod.visual.low_energy_slow");
                        if (plugin.CanSpeakGameEvent())
                        {
                            plugin.Speech.Enqueue(slowMsg, SpeechPriority.Queued);
                        }
                        plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, slowMsg);
                    }
                    else
                    {
                        string lowMsg = plugin.Loc.JoinSentences(
                            plugin.Loc.T("mod.visual.low_energy_slow"),
                            plugin.Loc.T("mod.ui.cost_energy", 0));
                        plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, lowMsg);
                    }
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("PlayerData.ChangeEnergy.Postfix", ex);
            }
        }

        private static void Quest_StartOrStep_Prefix(out bool __state)
        {
            _suppressQuestBadgeDepth++;
            __state = true;
        }

        private static void Quest_StartQuest_Postfix(Quest __instance, bool __state)
        {
            if (__state && _suppressQuestBadgeDepth > 0)
            {
                _suppressQuestBadgeDepth--;
            }

            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || __instance == null) return;
                string msg = plugin.Loc.T("mod.ui.quest_new", plugin.Loc.TranslateGameText(__instance.DisplayedName));
                plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("Quest.StartQuest", ex);
            }
        }

        private static void Quest_ChangeStep_Postfix(Quest __instance, bool __state)
        {
            if (__state && _suppressQuestBadgeDepth > 0)
            {
                _suppressQuestBadgeDepth--;
            }

            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || __instance == null) return;

                string name = plugin.Loc.TranslateGameText(__instance.DisplayedName);
                var objs = __instance.GetQuestObjectives();
                string latest = objs != null && objs.Count > 0
                    ? plugin.Loc.TranslateGameText(objs[objs.Count - 1].Text)
                    : string.Empty;

                string msg = plugin.Loc.JoinSentences(plugin.Loc.T("mod.ui.quest_step", name), latest);
                plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("Quest.ChangeStep", ex);
            }
        }

        private static void Quest_CompleteQuest_Prefix(out bool __state)
        {
            _completeQuestDepth++;
            __state = true;
        }

        private static void Quest_CompleteQuest_Postfix(Quest __instance, bool __state)
        {
            if (__state && _completeQuestDepth > 0)
            {
                _completeQuestDepth--;
            }

            try
            {
                string? pendingReward = null;
                if (__instance != null && _pendingQuestRewards.TryGetValue(__instance, out string stored))
                {
                    pendingReward = stored;
                    _pendingQuestRewards.Remove(__instance);
                }

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || __instance == null) return;

                bool canSpeak = plugin.CanSpeakGameEvent();
                string msg = plugin.Loc.T("mod.ui.quest_completed", plugin.Loc.TranslateGameText(__instance.DisplayedName));
                if (canSpeak)
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
                plugin.RecordGameplayMessage(BufferCategory.Quests, msg);

                if (!string.IsNullOrEmpty(pendingReward) && plugin.Settings.AnnounceQuestRewards)
                {
                    string rewardMsg = plugin.Loc.T("mod.quest.reward_received", pendingReward!);
                    if (canSpeak) plugin.Speech.Enqueue(rewardMsg, SpeechPriority.Queued);
                    plugin.RecordGameplayMessage(BufferCategory.Quests, rewardMsg);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("Quest.CompleteQuest", ex);
            }
        }

        private static void Quest_GiveRewards_Prefix(out bool __state)
        {
            // Suppress redundant individual BikeFX.AddResourceChangeFX callouts while quest rewards grant;
            // we announce the entire quest reward bundle cleanly via mod.quest.reward_received.
            _questRewardDepth++;
            __state = true;
        }

        private static void Quest_GiveRewards_Postfix(Quest __instance, bool __state)
        {
            if (__state && _questRewardDepth > 0)
            {
                _questRewardDepth--;
            }

            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || __instance == null || !plugin.Settings.AnnounceQuestRewards) return;

                string summary = FormatQuestRewards(plugin, __instance);
                if (string.IsNullOrEmpty(summary)) return;

                if (_completeQuestDepth > 0)
                {
                    // Defer so Quest.CompleteQuest speaks "Quest completed" BEFORE "Quest reward received".
                    _pendingQuestRewards[__instance] = summary;
                }
                else
                {
                    string rewardMsg = plugin.Loc.T("mod.quest.reward_received", summary);
                    if (plugin.CanSpeakGameEvent())
                    {
                        plugin.Speech.Enqueue(rewardMsg, SpeechPriority.Queued);
                    }
                    plugin.RecordGameplayMessage(BufferCategory.Quests, rewardMsg);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("Quest.GiveRewards", ex);
            }
        }

        private static void BikeFX_AddResourceChangeFX_Postfix(ResourceChangeEffect effect)
        {
            try
            {
                if (_questRewardDepth > 0 || _suppressResourceFxDepth > 0 || effect.Amount == 0)
                {
                    return;
                }

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.Settings.AnnounceResourceChanges)
                {
                    return;
                }

                string msg = string.Empty;
                BufferCategory category = BufferCategory.Deliveries;
                int abs = Math.Abs(effect.Amount);

                switch (effect.Type)
                {
                    case EResourceChangeType.Money:
                        msg = effect.Amount > 0
                            ? plugin.Loc.T("mod.fx.money_gain", abs)
                            : plugin.Loc.T("mod.fx.money_loss", abs);
                        category = BufferCategory.Deliveries;
                        break;

                    case EResourceChangeType.Energy:
                        msg = effect.Amount > 0
                            ? plugin.Loc.T("mod.fx.energy_gain", abs)
                            : plugin.Loc.T("mod.fx.energy_loss", abs);
                        category = BufferCategory.TimeAndStatus;
                        break;

                    case EResourceChangeType.Item:
                    {
                        string itemName = ResolveItemDisplayName(plugin, effect.ItemId);
                        msg = effect.Amount > 0
                            ? plugin.Loc.T("mod.fx.item_gain", itemName, abs)
                            : plugin.Loc.T("mod.fx.item_loss", itemName, abs);
                        category = BufferCategory.Deliveries;
                        break;
                    }

                    case EResourceChangeType.Time:
                    {
                        string dur = plugin.FormatGameDuration(abs);
                        msg = effect.Amount > 0
                            ? plugin.Loc.T("mod.fx.time_gain", dur)
                            : plugin.Loc.T("mod.fx.time_loss", dur);
                        category = BufferCategory.TimeAndStatus;
                        break;
                    }

                    case EResourceChangeType.Love:
                        msg = plugin.Loc.T("mod.ui.love_gain");
                        category = BufferCategory.Deliveries;
                        break;

                    default:
                        return;
                }

                if (!string.IsNullOrEmpty(msg))
                {
                    if (plugin.CanSpeakGameEvent())
                    {
                        plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                    }
                    plugin.RecordGameplayMessage(category, msg);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("BikeFX.AddResourceChangeFX", ex);
            }
        }

        private static void SaveManager_BuildAndSaveMain_Postfix()
        {
            try
            {
                if (!_hasEnteredGameplay || SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN)
                {
                    return;
                }

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.Settings.AnnounceVisualCues || !plugin.CanSpeakGameEvent())
                {
                    return;
                }

                float now = Time.unscaledTime;
                if (now - _lastAutosaveAnnouncedTime < AutosaveThrottleSeconds)
                {
                    return;
                }

                _lastAutosaveAnnouncedTime = now;
                string msg = plugin.Loc.T("mod.visual.autosaved");
                plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                plugin.RecordGameplayMessage(BufferCategory.TimeAndStatus, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("SaveManager.BuildAndSaveMain", ex);
            }
        }

        private static void UpgradesData_LevelUpUpgrade_Postfix(EUpgradeId upgradeId)
        {
            try
            {
                if (upgradeId != EUpgradeId.QuestTent) return;
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !plugin.Settings.AnnounceVisualCues)
                {
                    return;
                }

                string msg = plugin.Loc.T("mod.visual.tent_unlocked");
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
                plugin.RecordGameplayMessage(BufferCategory.Quests, msg);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("UpgradesData.LevelUpUpgrade", ex);
            }
        }

        private static void ProgressData_UnblockPath_Postfix(ELocationId locationId1, ELocationId locationId2)
        {
            try
            {
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN) return;
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                string name1 = ResolveLocationDisplayName(plugin, locationId1);
                string name2 = ResolveLocationDisplayName(plugin, locationId2);
                string msg = plugin.Loc.T("mod.visual.path_unblocked", name1, name2);
                plugin.RecordGameplayMessage(BufferCategory.Travel, msg);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(msg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("ProgressData.UnblockPath", ex);
            }
        }

        private static string ResolveLocationDisplayName(MilkiDeliveryAccessPlugin plugin, ELocationId locationId)
        {
            try
            {
                if (GameReflection.HasMultiSceneSingleton<Database>() && Database.World != null)
                {
                    var obj = Database.World.GetLocationDataObject(locationId);
                    if (obj != null && !string.IsNullOrWhiteSpace(obj.DisplayName))
                    {
                        return plugin.Loc.TranslateGameText(obj.DisplayName);
                    }
                }
            }
            catch
            {
                // Fallback below
            }
            return locationId.ToString();
        }

        private static void HUDMenuButtons_Refresh_Postfix()
        {
            try
            {
                if (SceneTransitionManager.CurrentScene != SceneTransitionManager.SCENE_GAME_MAIN)
                {
                    return;
                }

                bool hasUnreadQuest = GameReflection.HasMultiSceneSingleton<QuestsManager>() && QuestsManager.IsAnyQuestUnread();
                bool hasNewItem = PlayerData.Inventory != null && PlayerData.Inventory.IsAnyItemNew();

                if (!_badgeBaselineInitialized)
                {
                    _badgeBaselineInitialized = true;
                    _lastHadUnreadQuest = hasUnreadQuest;
                    _lastHadNewItem = hasNewItem;
                    return;
                }

                bool questBadgeAppeared = hasUnreadQuest && !_lastHadUnreadQuest;
                bool itemBadgeAppeared = hasNewItem && !_lastHadNewItem;
                _lastHadUnreadQuest = hasUnreadQuest;
                _lastHadNewItem = hasNewItem;

                if (!questBadgeAppeared && !itemBadgeAppeared)
                {
                    return;
                }

                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null || !_hasEnteredGameplay || !plugin.Settings.AnnounceVisualCues)
                {
                    return;
                }

                bool canSpeak = plugin.CanSpeakGameEvent();

                if (questBadgeAppeared && _suppressQuestBadgeDepth == 0)
                {
                    string qMsg = plugin.Loc.T("mod.visual.new_quest_badge");
                    if (canSpeak) plugin.Speech.Enqueue(qMsg, SpeechPriority.Queued);
                    plugin.RecordGameplayMessage(BufferCategory.Quests, qMsg);
                }

                if (itemBadgeAppeared)
                {
                    string iMsg = plugin.Loc.T("mod.visual.new_item_badge");
                    if (canSpeak) plugin.Speech.Enqueue(iMsg, SpeechPriority.Queued);
                    plugin.RecordGameplayMessage(BufferCategory.Deliveries, iMsg);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("HUDMenuButtons.Refresh", ex);
            }
        }

        /// <summary>A mouse click on the toggle goes straight to the game, so the choice is remembered here.</summary>
        private static void MenuPanelSettings_OnToggleAutoClickAnimals_Postfix(bool value)
        {
            try
            {
                MilkiDeliveryAccessPlugin.Instance?.RememberAutoClickChoice(value);
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("MenuPanelSettings.OnToggleAutoClickAnimals", ex);
            }
        }

        private static void FullScreenAnimationsManager_LaunchLoveGain_Postfix(CharacterData characterData)
        {
            try
            {
                var plugin = MilkiDeliveryAccessPlugin.Instance;
                if (plugin == null) return;

                string msg;
                string progressTag = string.Empty;
                string questUnlockedTag = string.Empty;

                if (characterData != null && characterData.DataObject != null)
                {
                    string charName = plugin.Loc.TranslateGameText(characterData.DataObject.DisplayName);
                    msg = plugin.Settings.AnnounceResourceChanges
                        ? plugin.Loc.T("mod.fx.love_gain", charName, 1)
                        : $"{charName}: {plugin.Loc.T("mod.ui.love_gain")}";

                    if (characterData.LoveMax > 0)
                    {
                        progressTag = plugin.Loc.T("pattern.ratio", characterData.Love, (int)characterData.LoveMax);
                    }

                    // Note: CharacterData.AddLove() calls LaunchLoveGain() BEFORE quest.MakeQuestAvailable() runs on the next line,
                    // so quest.Status is still EQuestStatus.None at this exact moment when Love reaches LoveMax.
                    if (plugin.Settings.AnnounceVisualCues
                        && characterData.DataObject.QuestId != EQuestId.None
                        && GameReflection.HasMultiSceneSingleton<QuestsManager>())
                    {
                        var quest = QuestsManager.GetQuest(characterData.DataObject.QuestId);
                        if (quest != null
                            && (quest.Status == EQuestStatus.None || quest.Status == EQuestStatus.Available)
                            && characterData.Love >= characterData.LoveMax)
                        {
                            questUnlockedTag = plugin.Loc.T("mod.visual.quest_available");
                        }
                    }
                }
                else
                {
                    msg = plugin.Loc.T("mod.ui.love_gain");
                }

                string finalMsg = plugin.Loc.JoinSentences(msg, progressTag, questUnlockedTag);
                plugin.RecordGameplayMessage(BufferCategory.Deliveries, finalMsg);
                if (plugin.CanSpeakGameEvent())
                {
                    plugin.Audio?.PlayModCue(ModAudioCue.NotificationPing);
                    plugin.Speech.Enqueue(finalMsg, SpeechPriority.Queued);
                }
            }
            catch (Exception ex)
            {
                ResilientPatcher.LogPatchError("FullScreenAnimationsManager.LaunchLoveGain", ex);
            }
        }

        private static string FormatQuestRewards(MilkiDeliveryAccessPlugin plugin, Quest quest)
        {
            var rewards = quest.Rewards;
            var parts = new List<string>();

            if (rewards.ResourceChanges != null)
            {
                for (int i = 0; i < rewards.ResourceChanges.Length; i++)
                {
                    var eff = rewards.ResourceChanges[i];
                    if (eff.Amount == 0) continue;
                    int abs = Math.Abs(eff.Amount);
                    switch (eff.Type)
                    {
                        case EResourceChangeType.Money:
                            parts.Add(eff.Amount > 0
                                ? plugin.Loc.T("mod.fx.money_gain", abs)
                                : plugin.Loc.T("mod.fx.money_loss", abs));
                            break;
                        case EResourceChangeType.Energy:
                            parts.Add(eff.Amount > 0
                                ? plugin.Loc.T("mod.fx.energy_gain", abs)
                                : plugin.Loc.T("mod.fx.energy_loss", abs));
                            break;
                        case EResourceChangeType.Time:
                            parts.Add(plugin.FormatGameDuration(abs));
                            break;
                        case EResourceChangeType.Item:
                        {
                            string itemName = ResolveItemDisplayName(plugin, eff.ItemId);
                            parts.Add(plugin.Loc.T("mod.ui.cost_item", abs, itemName));
                            break;
                        }
                        case EResourceChangeType.Love:
                        {
                            string charName = ResolveCharacterDisplayName(plugin, quest.AssociatedCharacter);
                            parts.Add(!string.IsNullOrEmpty(charName)
                                ? plugin.Loc.T("mod.fx.love_gain", charName, abs)
                                : plugin.Loc.T("mod.ui.love_gain"));
                            break;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(rewards.ExtraInfo))
            {
                parts.Add(plugin.Loc.TranslateGameText(rewards.ExtraInfo));
            }

            return string.Join(", ", parts);
        }

        private static string ResolveItemDisplayName(MilkiDeliveryAccessPlugin plugin, EInventoryItemId itemId)
        {
            if (GameReflection.HasMultiSceneSingleton<Database>())
            {
                var itemsDb = Database.Items;
                if (itemsDb != null)
                {
                    var dataObj = itemsDb.GetItemDataObject(itemId);
                    if (dataObj != null && !string.IsNullOrWhiteSpace(dataObj.DisplayName))
                    {
                        return plugin.Loc.TranslateGameText(dataObj.DisplayName);
                    }
                }
            }
            return itemId.ToString();
        }

        private static string ResolveCharacterDisplayName(MilkiDeliveryAccessPlugin plugin, ECharacterId charId)
        {
            if (charId != ECharacterId.None && GameReflection.HasMultiSceneSingleton<Database>())
            {
                var charsDb = Database.Characters;
                if (charsDb != null)
                {
                    var dataObj = charsDb.GetCharacterDataObject(charId);
                    if (dataObj != null && !string.IsNullOrWhiteSpace(dataObj.DisplayName))
                    {
                        return plugin.Loc.TranslateGameText(dataObj.DisplayName);
                    }
                }
            }
            return string.Empty;
        }
    }
}
