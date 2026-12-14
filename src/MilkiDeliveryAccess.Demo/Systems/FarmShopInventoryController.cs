using System.Collections.Generic;
using System.Linq;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Text;
using MilkiDeliveryAccess.Demo.Audio;
using MilkiDeliveryAccess.Demo.Config;
using MilkiDeliveryAccess.Demo.Input;
using MilkiDeliveryAccess.Demo.Reflection;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Systems
{
    /// <summary>
    /// Full keyboard and controller accessibility for InventoryUI, QuestsUI (including mouse-only QuestNameDisplay
    /// and QuestsCharactersPanel), UpgradesUI, ShopUI, and FarmCowUI (including mouse-only UICow petting,
    /// FarmFoodSlot, FarmFoodSelectionPanel, quantity adjustment, Feed, and FarmPanelResults).
    /// Respects WrapMenus, UiBoundary, ConciseSpeech, AnnounceRolesAndPositions, and language-aware JoinSentences.
    /// </summary>
    internal sealed class FarmShopInventoryController
    {
        private readonly PrismSpeechService _speech;
        private readonly LocalizationManager _loc;
        private readonly AudioBeaconSystem _audio;
        private readonly ModSettingsData _settings;

        private readonly FirstLetterNavigator _firstLetter = new FirstLetterNavigator();
        private readonly LineReaderModel _farmResultsLines = new LineReaderModel();

        private int _inventoryIndex;
        private int _questIndex;
        private bool _questsViewingVillagers;
        private int _villagerIndex;
        private int _upgradeIndex;
        private bool _upgradeCategoryFarm;
        private int _shopIndex;

        // FarmCowUI state
        private int _cowRowIndex; // 0 = Pet Milki, 1..unlockedSlots = Food slots, last = Feed button
        private bool _isSelectingFood;
        private int _activeFoodSlotIndex;
        private int _foodChoiceIndex;

        public bool IsSelectingCowFood => _isSelectingFood;

        public void ResetFirstLetter() => _firstLetter.Reset();

        public void SetFarmResultsLines(IReadOnlyList<string> lines)
        {
            _farmResultsLines.WrapNavigation = _settings.WrapMenus;
            _farmResultsLines.AnnouncePositions = _settings.EffectiveAnnouncePositions;
            _farmResultsLines.SetLines(lines, _loc.CurrentLanguage);
        }

        public FarmShopInventoryController(
            PrismSpeechService speech,
            LocalizationManager loc,
            AudioBeaconSystem audio,
            ModSettingsData settings)
        {
            _speech = speech;
            _loc = loc;
            _audio = audio;
            _settings = settings;
        }

        private SpeechPriority NavPriority() => _settings.InterruptOnNavigation ? SpeechPriority.Interrupt : SpeechPriority.Queued;

        // ==================== INVENTORY ====================

        public void OnInventoryOpened()
        {
            _firstLetter.Reset();
            _inventoryIndex = 0;
            AnnounceInventoryItem(SpeechPriority.Queued);
        }

        public void UpdateInventory(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Inventory == null) return;
            var bag = UIManager.Inventory.Bag;
            var items = PlayerData.Inventory.Items;

            if (input.PageDown)
            {
                _firstLetter.Reset();
                int beforePage = bag.CurrentPage;
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                bag.OnBagArrowRightClicked();
                if (bag.CurrentPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _inventoryIndex = Mathf.Clamp(bag.CurrentPage * bag.ItemsPerPage, 0, Mathf.Max(0, items.Count - 1));
                AnnounceInventoryPage(bag, items.Count);
                return;
            }
            if (input.PageUp)
            {
                _firstLetter.Reset();
                int beforePage = bag.CurrentPage;
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                bag.OnBagArrowLeftClicked();
                if (bag.CurrentPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _inventoryIndex = Mathf.Clamp(bag.CurrentPage * bag.ItemsPerPage, 0, Mathf.Max(0, items.Count - 1));
                AnnounceInventoryPage(bag, items.Count);
                return;
            }

            if (input.CtrlKeyH || (!_settings.FirstLetterNavigation && input.KeyH))
            {
                _firstLetter.Reset();
                AnnounceInventoryUpgradeStats();
                return;
            }

            if (items.Count == 0)
            {
                if (input.Up || input.Down || input.Left || input.Right || input.Confirm)
                {
                    _speech.Enqueue(_loc.TranslateGameText("Select an item to learn more about it."), SpeechPriority.Interrupt);
                }
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_inventoryIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = 0;
                AnnounceInventoryItem();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = items.Count - 1;
                if (_inventoryIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _inventoryIndex = last;
                AnnounceInventoryItem();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_inventoryIndex, +1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = next;
                AnnounceInventoryItem();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_inventoryIndex, -1, items.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _inventoryIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _inventoryIndex = prev;
                AnnounceInventoryItem();
                return;
            }

            var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.InventoryUI_Description, UIManager.Inventory);
            if (input.Confirm && desc != null)
            {
                _firstLetter.Reset();
                if (_inventoryIndex >= 0 && _inventoryIndex < items.Count)
                {
                    var item = items[_inventoryIndex];
                    if (item.DataObject.CanUse)
                    {
                        _audio.RunWithCueFallback(() => desc.OnUseButtonClicked(), ModAudioCue.UiActivate);
                        if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                        {
                            _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                        }
                        AnnounceInventoryItem(SpeechPriority.Interrupt);
                    }
                    else
                    {
                        AnnounceInventoryItem(SpeechPriority.Interrupt);
                    }
                }
                return;
            }

            if ((input.KeyDelete || input.CtrlKeyX || (!_settings.FirstLetterNavigation && input.KeyX)) && desc != null)
            {
                _firstLetter.Reset();
                if (_inventoryIndex >= 0 && _inventoryIndex < items.Count && items[_inventoryIndex].DataObject.CanDiscard)
                {
                    _audio.RunWithCueFallback(() => desc.OnDiscardButtonClicked(), ModAudioCue.UiActivate);
                    if (_inventoryIndex >= PlayerData.Inventory.Items.Count)
                    {
                        _inventoryIndex = Mathf.Max(0, PlayerData.Inventory.Items.Count - 1);
                    }
                    AnnounceInventoryItem(SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    var dobj = items[i]?.DataObject;
                    labels.Add(dobj != null ? _loc.TranslateGameText(dobj.DisplayName) : string.Empty);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _inventoryIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _inventoryIndex = matched;
                    AnnounceInventoryItem();
                }
            }
        }

        private void AnnounceInventoryPage(InventoryPanelBag bag, int itemCount)
        {
            if (_settings.EffectiveAnnouncePositions)
            {
                int maxPages = Mathf.Max(1, (itemCount - 1) / Mathf.Max(1, bag.ItemsPerPage) + 1);
                _speech.Enqueue(_loc.T("mod.ui.page", bag.CurrentPage + 1, maxPages), SpeechPriority.Interrupt);
                AnnounceInventoryItem(SpeechPriority.Queued);
            }
            else
            {
                AnnounceInventoryItem(SpeechPriority.Interrupt);
            }
        }

        private void AnnounceInventoryItem(SpeechPriority? priorityOverride = null)
        {
            var items = PlayerData.Inventory.Items;
            if (items.Count == 0)
            {
                _speech.Enqueue(_loc.TranslateGameText("Select an item to learn more about it."), priorityOverride ?? NavPriority());
                return;
            }

            _inventoryIndex = Mathf.Clamp(_inventoryIndex, 0, items.Count - 1);
            var item = items[_inventoryIndex];
            // Capture IsNew BEFORE SetSelectedItem clears it!
            bool wasNew = item.IsNew;
            UIManager.Inventory.SetSelectedItem(item);

            var dobj = item.DataObject;
            string header = $"{_loc.TranslateGameText(dobj.DisplayName)}, {_loc.T("pattern.quantity", item.Amount)}";
            if (wasNew && _settings.AnnounceVisualCues)
            {
                header = $"{header}, {_loc.T("mod.visual.new_item_badge")}";
            }
            var parts = new List<string>(6) { header };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(dobj.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(dobj.DescriptionEffect));
            }
            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(dobj.DescriptionFlavor))
            {
                parts.Add(_loc.TranslateGameText(dobj.DescriptionFlavor));
            }
            if (dobj.CanUse)
            {
                parts.Add(_loc.TranslateGameText("Use"));
            }
            if (dobj.CanDiscard && !_settings.ConciseSpeech)
            {
                parts.Add(_loc.TranslateGameText("Discard item"));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _inventoryIndex + 1, items.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        private void AnnounceInventoryUpgradeStats()
        {
            string tires = PlayerData.Upgrades.HasUpgrade(EUpgradeId.BikeTires1) ? _loc.TranslateGameText("Dirt") : _loc.TranslateGameText("Basic");
            int bonus = 1 + PlayerData.Upgrades.GetPickResourcesBonus();
            _speech.Enqueue(
                $"{_loc.T("mod.ui.cost_energy", PlayerData.MaxEnergy)}, {tires}, {_loc.T("pattern.quantity", bonus)}, {_loc.T("mod.ui.cost_money", PlayerData.Money)}",
                SpeechPriority.Interrupt);
        }

        // ==================== QUESTS ====================

        public void OnQuestsOpened()
        {
            _firstLetter.Reset();
            _questIndex = 0;
            _questsViewingVillagers = false;
            _villagerIndex = 0;
            AnnounceSelectedQuest(SpeechPriority.Queued);
        }

        public void UpdateQuests(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Quests == null) return;

            if (!_settings.FirstLetterNavigation && input.KeyQ)
            {
                _firstLetter.Reset();
                _audio.RunWithCueFallback(() => UIManager.CloseMainMenus(shouldCloseWoodPanel: true), ModAudioCue.UiClose);
                return;
            }

            if (input.CtrlKeyC || (!_settings.FirstLetterNavigation && input.KeyC))
            {
                _firstLetter.Reset();
                var chars = Database.Characters.GetEncounteredCharacterDatas();
                if (!_questsViewingVillagers)
                {
                    if (chars.Count == 0)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                        return;
                    }
                    _questsViewingVillagers = true;
                    _villagerIndex = Mathf.Clamp(_villagerIndex, 0, chars.Count - 1);
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                    AnnounceSelectedVillager(chars, SpeechPriority.Interrupt);
                }
                else
                {
                    _questsViewingVillagers = false;
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                    AnnounceSelectedQuest(SpeechPriority.Interrupt);
                }
                return;
            }

            if (_questsViewingVillagers)
            {
                UpdateQuestsVillagerList(input);
                return;
            }

            var quests = GetSortedVisibleQuests();
            var book = GameReflection.GetField<QuestsBookPanel>(GameReflection.QuestsUI_BookPanel, UIManager.Quests);
            if ((input.PageDown || input.PageUp) && book != null)
            {
                _firstLetter.Reset();
                if (quests.Count == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                var displays = GameReflection.GetField<QuestNameDisplay[]>(GameReflection.QuestsBook_QuestDisplays, book);
                int perPage = (displays != null && displays.Length > 0) ? displays.Length : 1;
                int maxPages = Mathf.Max(1, (quests.Count - 1) / perPage + 1);
                int beforePage = GameReflection.GetInt(GameReflection.QuestsBook_CurrentPage, book, 0);
                int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                if (input.PageDown) book.OnRightPageButtonClicked();
                else book.OnLeftPageButtonClicked();
                int afterPage = GameReflection.GetInt(GameReflection.QuestsBook_CurrentPage, book, 0);
                if (afterPage == beforePage)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                {
                    _audio.PlayModCue(ModAudioCue.UiActivate);
                }
                _questIndex = Mathf.Clamp(afterPage * perPage, 0, quests.Count - 1);
                if (_settings.EffectiveAnnouncePositions)
                {
                    _speech.Enqueue(_loc.T("mod.ui.page", afterPage + 1, maxPages), SpeechPriority.Interrupt);
                    AnnounceSelectedQuest(SpeechPriority.Queued);
                }
                else
                {
                    AnnounceSelectedQuest(SpeechPriority.Interrupt);
                }
                return;
            }

            if (quests.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_questIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _questIndex = 0;
                AnnounceSelectedQuest();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = quests.Count - 1;
                if (_questIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _questIndex = last;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_questIndex, +1, quests.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _questIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _questIndex = next;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_questIndex, -1, quests.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _questIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _questIndex = prev;
                AnnounceSelectedQuest();
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                AnnounceSelectedQuest(SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(quests.Count);
                for (int i = 0; i < quests.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(quests[i].DisplayedName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _questIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _questIndex = matched;
                    AnnounceSelectedQuest();
                }
            }
        }

        private void UpdateQuestsVillagerList(ModInput input)
        {
            var chars = Database.Characters.GetEncounteredCharacterDatas();
            if (chars.Count == 0)
            {
                _questsViewingVillagers = false;
                return;
            }

            if (input.PageUp || input.PageDown)
            {
                _firstLetter.Reset();
                _questsViewingVillagers = false;
                _audio.PlayModCue(ModAudioCue.UiActivate);
                AnnounceSelectedQuest(SpeechPriority.Interrupt);
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_villagerIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _villagerIndex = 0;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = chars.Count - 1;
                if (_villagerIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _villagerIndex = last;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_villagerIndex, +1, chars.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _villagerIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _villagerIndex = next;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_villagerIndex, -1, chars.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _villagerIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _villagerIndex = prev;
                AnnounceSelectedVillager(chars);
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                AnnounceSelectedVillager(chars, SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(chars.Count);
                for (int i = 0; i < chars.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(chars[i].DataObject.DisplayName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _villagerIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _villagerIndex = matched;
                    AnnounceSelectedVillager(chars);
                }
            }
        }

        private void AnnounceSelectedVillager(List<CharacterData> chars, SpeechPriority? priorityOverride = null)
        {
            if (chars.Count == 0) return;
            _villagerIndex = Mathf.Clamp(_villagerIndex, 0, chars.Count - 1);
            var c = chars[_villagerIndex];
            int pct = Mathf.RoundToInt(c.LoveRatio * 100f);
            var parts = new List<string>(5)
            {
                $"{_loc.TranslateGameText(c.DataObject.DisplayName)} {pct}%"
            };

            ELocationId locId = Database.World.GetCharacterLocationId(c.CharacterId);
            if (DeliveriesManager.HasDelivery(locId))
            {
                parts.Add(_settings.AnnounceVisualCues
                    ? _loc.T("mod.visual.delivery_ready")
                    : _loc.TranslateGameText("Has a delivery request"));
            }

            if (_settings.AnnounceVisualCues && c.DataObject.QuestId != EQuestId.None && GameReflection.HasMultiSceneSingleton<QuestsManager>())
            {
                var q = QuestsManager.GetQuest(c.DataObject.QuestId);
                if (q != null)
                {
                    if (q.Status == EQuestStatus.Available)
                    {
                        parts.Add(_loc.T("mod.visual.quest_available"));
                    }
                    else if (q.Status == EQuestStatus.Ongoing)
                    {
                        parts.Add(q.IsQuestActionOnCharacter(c.CharacterId)
                            ? _loc.T("mod.visual.quest_complete_ready")
                            : _loc.TranslateGameText("Has an ongoing quest"));
                    }
                    else if (q.Status == EQuestStatus.Completed)
                    {
                        parts.Add(_loc.T("mod.ui.toggle_on"));
                    }
                }
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _villagerIndex + 1, chars.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        private static List<Quest> GetSortedVisibleQuests()
        {
            var list = QuestsManager.GetVisibleQuests().OrderByDescending(x => x.Status).ToList();
            list.Reverse();
            return list;
        }

        private void AnnounceSelectedQuest(SpeechPriority? priorityOverride = null)
        {
            var quests = GetSortedVisibleQuests();
            if (quests.Count == 0) return;

            _questIndex = Mathf.Clamp(_questIndex, 0, quests.Count - 1);
            var q = quests[_questIndex];
            // Capture IsUnread BEFORE SetSelectedQuest clears it!
            bool wasUnread = q.IsUnread;
            UIManager.Quests.SetSelectedQuest(q.QuestId);

            string questHeader = $"{_loc.TranslateGameText(q.DisplayedName)}, {(q.Status == EQuestStatus.Completed ? _loc.T("mod.ui.toggle_on") : _loc.TranslateGameText("Has an ongoing quest"))}";
            if (wasUnread && q.Status != EQuestStatus.Completed && _settings.AnnounceVisualCues)
            {
                questHeader = $"{questHeader}, {_loc.T("mod.visual.new_quest_badge")}";
            }
            var parts = new List<string>(6) { questHeader };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(q.QuestDescription))
            {
                parts.Add(_loc.TranslateGameText(q.QuestDescription));
            }

            var objectives = q.GetQuestObjectives();
            for (int i = 0; i < objectives.Count; i++)
            {
                string status = objectives[i].IsCompleted ? _loc.T("mod.ui.toggle_on") : _loc.T("mod.ui.toggle_off");
                parts.Add($"{_loc.TranslateGameText(objectives[i].Text)} ({status})");
            }

            var rewardParts = new List<string>(2);
            if (q.Rewards.ResourceChanges != null && q.Rewards.ResourceChanges.Length > 0)
            {
                string rewardText = FormatCosts(q.Rewards.ResourceChanges);
                if (!string.IsNullOrEmpty(rewardText))
                {
                    rewardParts.Add(rewardText);
                }
            }
            if (!string.IsNullOrWhiteSpace(q.Rewards.ExtraInfo))
            {
                rewardParts.Add(_loc.TranslateGameText(q.Rewards.ExtraInfo));
            }
            if (rewardParts.Count > 0)
            {
                parts.Add(_loc.T("mod.quest.reward", string.Join(", ", rewardParts)));
            }

            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _questIndex + 1, quests.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== UPGRADES ====================

        public void OnUpgradesOpened()
        {
            _firstLetter.Reset();
            var tree = (Singleton<UIManager>.HasInstance && UIManager.Upgrades != null)
                ? GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades)
                : null;
            _upgradeCategoryFarm = IsUpgradeTreeOnFarm(tree, fallback: false);
            _upgradeIndex = 0;
            AnnounceSelectedUpgrade(SpeechPriority.Queued);
        }

        private static bool IsUpgradeTreeOnFarm(UpgradeTreePanel? tree, bool fallback)
        {
            if (tree == null) return fallback;
            var treeFarm = GameReflection.GetField<GameObject>(GameReflection.UpgradeTree_TreeFarm, tree);
            var treeBike = GameReflection.GetField<GameObject>(GameReflection.UpgradeTree_TreeBike, tree);
            if (treeFarm != null && treeBike != null && treeFarm.activeSelf != treeBike.activeSelf)
            {
                return treeFarm.activeSelf;
            }
            if (treeFarm != null)
            {
                return treeFarm.activeSelf;
            }
            return fallback;
        }

        public void UpdateUpgrades(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Upgrades == null) return;

            var tree = GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades);
            if ((input.TabNext || input.TabPrev) && tree != null)
            {
                _firstLetter.Reset();
                _upgradeCategoryFarm = IsUpgradeTreeOnFarm(tree, _upgradeCategoryFarm);
                int curCat = _upgradeCategoryFarm ? 1 : 0;
                int nextCat = NavigationHelper.StepIndex(curCat, input.TabNext ? +1 : -1, 2, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && nextCat == curCat)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }

                _upgradeCategoryFarm = nextCat == 1;
                if (wrapped)
                {
                    _audio.PlayModCue(ModAudioCue.UiWrap);
                    if (_upgradeCategoryFarm) tree.OnToggleCategoryFarm(true);
                    else tree.OnToggleCategoryBike(true);
                }
                else
                {
                    _audio.RunWithCueFallback(() =>
                    {
                        if (_upgradeCategoryFarm) tree.OnToggleCategoryFarm(true);
                        else tree.OnToggleCategoryBike(true);
                    }, ModAudioCue.UiActivate);
                }
                _upgradeIndex = 0;
                string catName = _upgradeCategoryFarm ? _loc.TranslateGameText("Farm") : _loc.TranslateGameText("Bike");
                string catMsg = _settings.EffectiveAnnounceRoles ? _loc.T("mod.ui.tab_switched", catName) : catName;
                _speech.Enqueue(catMsg, SpeechPriority.Interrupt);
                AnnounceSelectedUpgrade(SpeechPriority.Queued);
                return;
            }

            var nodes = GetVisibleUpgradeNodes(tree);
            if (nodes.Count == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_upgradeIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _upgradeIndex = 0;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = nodes.Count - 1;
                if (_upgradeIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _upgradeIndex = last;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_upgradeIndex, +1, nodes.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _upgradeIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _upgradeIndex = next;
                AnnounceSelectedUpgrade();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_upgradeIndex, -1, nodes.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _upgradeIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _upgradeIndex = prev;
                AnnounceSelectedUpgrade();
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                var desc = GameReflection.GetField<UpgradeDescriptionPanel>(GameReflection.UpgradesUI_Description, UIManager.Upgrades);
                var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[_upgradeIndex]);
                if (upg != null && desc != null && upg.CanPayCosts() && !upg.IsMaxLevel && upg.HasRequiredUpgrade)
                {
                    string boughtName = _loc.TranslateGameText(upg.DisplayName);
                    string costText = (upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
                        ? FormatCosts(upg.CurrentLevelCosts)
                        : string.Empty;
                    _audio.RunWithCueFallback(() => desc.OnUpgradeBuyButtonClicked(), ModAudioCue.UiActivate);
                    string recordMsg = !string.IsNullOrEmpty(costText) ? $"{boughtName} ({costText})" : boughtName;
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(BufferCategory.Deliveries, recordMsg);
                    AnnounceSelectedUpgrade(SpeechPriority.Interrupt);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(nodes.Count);
                for (int i = 0; i < nodes.Count; i++)
                {
                    var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[i]);
                    labels.Add(upg != null ? _loc.TranslateGameText(upg.DisplayName) : string.Empty);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _upgradeIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _upgradeIndex = matched;
                    AnnounceSelectedUpgrade();
                }
            }
        }

        private static List<UpgradeNodeDisplay> GetVisibleUpgradeNodes(UpgradeTreePanel? tree)
        {
            var list = new List<UpgradeNodeDisplay>();
            if (tree == null) return list;
            var all = GameReflection.GetField<UpgradeNodeDisplay[]>(GameReflection.UpgradeTree_Displays, tree);
            if (all == null) return list;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].gameObject.activeInHierarchy)
                {
                    list.Add(all[i]);
                }
            }
            return list;
        }

        private void AnnounceSelectedUpgrade(SpeechPriority? priorityOverride = null)
        {
            var tree = GameReflection.GetField<UpgradeTreePanel>(GameReflection.UpgradesUI_Tree, UIManager.Upgrades);
            var nodes = GetVisibleUpgradeNodes(tree);
            if (nodes.Count == 0) return;

            _upgradeIndex = Mathf.Clamp(_upgradeIndex, 0, nodes.Count - 1);
            var upg = GameReflection.GetField<UpgradeDataObject>(GameReflection.UpgradeNode_Upgrade, nodes[_upgradeIndex]);
            if (upg == null) return;

            UIManager.Upgrades.SetSelectedUpgrade(upg.UpgradeId);
            var header = new List<string>(3) { _loc.TranslateGameText(upg.DisplayName) };
            if (upg.MaxLevel > 1)
            {
                header.Add(_loc.T("pattern.ratio", upg.Level, upg.MaxLevel));
            }
            if (!upg.HasRequiredUpgrade)
            {
                header.Add(_loc.T(_settings.AnnounceVisualCues ? "mod.visual.locked" : "mod.ui.disabled"));
            }
            else if (upg.IsMaxLevel)
            {
                header.Add(_loc.T(_settings.AnnounceVisualCues ? "mod.visual.maxed" : "mod.ui.toggle_on"));
            }
            else if (_settings.AnnounceVisualCues)
            {
                header.Add(_loc.T(upg.CanPayCosts() ? "mod.visual.can_afford" : "mod.visual.cannot_afford"));
            }

            var parts = new List<string>(4) { string.Join(", ", header) };
            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(upg.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(upg.DescriptionEffect));
            }
            if (!upg.IsMaxLevel && upg.HasRequiredUpgrade && upg.CurrentLevelCosts != null && upg.CurrentLevelCosts.Length > 0)
            {
                parts.Add(FormatCosts(upg.CurrentLevelCosts));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _upgradeIndex + 1, nodes.Count));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== SHOP ====================

        public void OnShopOpened()
        {
            _firstLetter.Reset();
            _shopIndex = 0;
            AnnounceSelectedShopItem(SpeechPriority.Queued);
        }

        public void UpdateShop(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.Shop == null) return;

            var items = GameReflection.GetField<InventoryItemDataObject[]>(GameReflection.ShopUI_ItemsAvailable, UIManager.Shop);
            if (items == null || items.Length == 0) return;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_shopIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _shopIndex = 0;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = items.Length - 1;
                if (_shopIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _shopIndex = last;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_shopIndex, +1, items.Length, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _shopIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _shopIndex = next;
                AnnounceSelectedShopItem();
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_shopIndex, -1, items.Length, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _shopIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _shopIndex = prev;
                AnnounceSelectedShopItem();
                return;
            }

            if (input.Confirm)
            {
                _firstLetter.Reset();
                var item = items[_shopIndex];
                var desc = GameReflection.GetField<ItemDescriptionPanel>(GameReflection.ShopUI_DescriptionPanel, UIManager.Shop);
                if (item != null && desc != null && item.Cost <= PlayerData.Money)
                {
                    _audio.RunWithCueFallback(() => desc.OnShopItemBuyButtonClicked(), ModAudioCue.UiActivate);
                    MilkiDeliveryAccessPlugin.Instance?.RecordGameplayMessage(
                        BufferCategory.Deliveries,
                        $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}");
                    AnnounceSelectedShopItem(SpeechPriority.Queued);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(items.Length);
                for (int i = 0; i < items.Length; i++)
                {
                    labels.Add(items[i] != null ? _loc.TranslateGameText(items[i].DisplayName) : string.Empty);
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _shopIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _shopIndex = matched;
                    AnnounceSelectedShopItem();
                }
            }
        }

        private void AnnounceSelectedShopItem(SpeechPriority? priorityOverride = null)
        {
            var items = GameReflection.GetField<InventoryItemDataObject[]>(GameReflection.ShopUI_ItemsAvailable, UIManager.Shop);
            if (items == null || items.Length == 0) return;

            _shopIndex = Mathf.Clamp(_shopIndex, 0, items.Length - 1);
            var item = items[_shopIndex];
            if (item == null) return;

            UIManager.Shop.SetSelectedItem(item);
            int owned = PlayerData.Inventory.HasInventoryItem(item.ItemId, 1)
                ? PlayerData.Inventory.GetInventoryItem(item.ItemId).Amount
                : 0;

            var parts = new List<string>(5)
            {
                $"{_loc.TranslateGameText(item.DisplayName)}, {_loc.T("mod.ui.cost_money", item.Cost)}, {_loc.TranslateGameText("Owned")}: {owned}"
            };

            if (_settings.EffectiveAnnounceGameDescriptions && !string.IsNullOrEmpty(item.DescriptionEffect))
            {
                parts.Add(_loc.TranslateGameText(item.DescriptionEffect));
            }
            if (_settings.AnnounceVisualCues)
            {
                parts.Add(_loc.T(item.Cost <= PlayerData.Money ? "mod.visual.can_afford" : "mod.visual.cannot_afford"));
            }
            else if (item.Cost > PlayerData.Money)
            {
                parts.Add(_loc.T("mod.ui.disabled"));
            }
            if (_settings.EffectiveAnnouncePositions)
            {
                parts.Add(_loc.T("pattern.ratio", _shopIndex + 1, items.Length));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== FARM COW (MILKI) ====================

        public void OnFarmCowOpened()
        {
            _firstLetter.Reset();
            _cowRowIndex = 0;
            _isSelectingFood = false;
            _activeFoodSlotIndex = 0;
            _foodChoiceIndex = 0;
            AnnounceCowRow(SpeechPriority.Queued);
        }

        public void UpdateFarmCow(ModInput input)
        {
            if (!Singleton<UIManager>.HasInstance || UIManager.FarmCow == null) return;

            // Milk Results sub-panel takes top priority; guard against repeated Enter/Esc during close animation
            if (ScreenDetector.IsFarmResultsOpen)
            {
                if (!ScreenDetector.IsFarmResultsClosing && _settings.ArrowKeyLineReading && _farmResultsLines.HasLines
                    && (input.Down || input.Up || input.Home || input.End))
                {
                    _farmResultsLines.WrapNavigation = _settings.WrapMenus;
                    _farmResultsLines.AnnouncePositions = _settings.EffectiveAnnouncePositions;
                    LineReadResult res = input.Down ? _farmResultsLines.MoveNext(_loc)
                        : input.Up ? _farmResultsLines.MovePrevious(_loc)
                        : input.Home ? _farmResultsLines.First(_loc)
                        : _farmResultsLines.Last(_loc);
                    if (res.Wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                    else if (res.HitBoundary) { _audio.PlayModCue(ModAudioCue.UiBoundary); return; }
                    if (res.HasSpeech)
                    {
                        _speech.Enqueue(res.Announcement, NavPriority(), langCode: null, allowDuplicate: res.Repeated);
                    }
                    return;
                }
                if (!ScreenDetector.IsFarmResultsClosing && (input.Confirm || input.Cancel))
                {
                    ScreenDetector.IsFarmResultsClosing = true;
                    _farmResultsLines.Clear();
                    var results = GameReflection.GetField<FarmPanelResults>(GameReflection.FarmCowUI_Results, UIManager.FarmCow);
                    if (results != null)
                    {
                        _audio.RunWithCueFallback(() => results.OnCloseButtonClicked(), ModAudioCue.UiClose);
                    }
                }
                return;
            }

            // Global Pet Milki shortcut (Ctrl+P always, or bare P when FirstLetterNavigation is off;
            // when FirstLetterNavigation is on, bare ASCII 'p' also pets Milki if no row starts with 'p'.)
            if (!_isSelectingFood && (input.CtrlKeyP || (!_settings.FirstLetterNavigation && input.KeyP)))
            {
                _firstLetter.Reset();
                PetMilki();
                return;
            }

            var feeder = GameReflection.GetField<FarmPanelFeeder>(GameReflection.FarmCowUI_Feeder, UIManager.FarmCow);
            var slots = GameReflection.GetField<FarmFoodSlot[]>(GameReflection.FarmFeeder_FoodSlots, feeder);
            int unlockedSlots = PlayerData.Upgrades.GetFoodSlotsNumber();
            if (slots != null) unlockedSlots = Mathf.Min(unlockedSlots, slots.Length);

            // Food Selection Sub-Panel mode
            if (_isSelectingFood && slots != null && _activeFoodSlotIndex < slots.Length)
            {
                HandleFoodSelectionSubpanel(input, slots[_activeFoodSlotIndex]);
                return;
            }

            // Main Cow Nook rows: [0] Pet Milki, [1..unlockedSlots] Food Slots, [unlockedSlots + 1] Feed button
            int totalRows = unlockedSlots + 2;

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_cowRowIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _cowRowIndex = 0;
                AnnounceCowRow();
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = totalRows - 1;
                if (_cowRowIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _cowRowIndex = last;
                AnnounceCowRow();
                return;
            }
            if (input.Down || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_cowRowIndex, +1, totalRows, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _cowRowIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _cowRowIndex = next;
                AnnounceCowRow();
                return;
            }
            if (input.Up || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_cowRowIndex, -1, totalRows, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _cowRowIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _cowRowIndex = prev;
                AnnounceCowRow();
                return;
            }

            if (_cowRowIndex == 0 && input.Confirm)
            {
                _firstLetter.Reset();
                PetMilki();
                return;
            }

            if (_cowRowIndex >= 1 && _cowRowIndex <= unlockedSlots && slots != null)
            {
                int slotIdx = _cowRowIndex - 1;
                var slot = slots[slotIdx];
                var curItem = FarmCowManager.FoodItems[slotIdx];

                if ((input.Right || input.KeyPlus) && curItem != null)
                {
                    _firstLetter.Reset();
                    int beforeAmt = curItem.Amount;
                    int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                    slot.OnButtonFoodPlusClicked();
                    var afterItem = FarmCowManager.FoodItems[slotIdx];
                    if (afterItem != null && afterItem.Amount == beforeAmt)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                    }
                    else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                    {
                        _audio.PlayModCue(ModAudioCue.UiActivate);
                    }
                    AnnounceCowRow(SpeechPriority.Interrupt);
                    return;
                }
                if ((input.Left || input.KeyMinus) && curItem != null)
                {
                    _firstLetter.Reset();
                    int beforeAmt = curItem.Amount;
                    int beforeSfx = Patches.GameplayPatches.GameSoundPlayCount;
                    slot.OnButtonFoodMinusClicked();
                    var afterItem = FarmCowManager.FoodItems[slotIdx];
                    if (afterItem != null && afterItem.Amount == beforeAmt)
                    {
                        _audio.PlayModCue(ModAudioCue.UiBoundary);
                    }
                    else if (Patches.GameplayPatches.GameSoundPlayCount == beforeSfx)
                    {
                        _audio.PlayModCue(ModAudioCue.UiActivate);
                    }
                    AnnounceCowRow(SpeechPriority.Interrupt);
                    return;
                }
                if (input.Confirm)
                {
                    _firstLetter.Reset();
                    OpenFoodSelector(slotIdx, slot);
                    return;
                }
            }

            // Feed button row
            if (_cowRowIndex == totalRows - 1 && input.Confirm)
            {
                _firstLetter.Reset();
                var feederResults = GameReflection.GetField<FarmFeederResults>(GameReflection.FarmFeeder_Results, feeder);
                if (feederResults != null && FarmCowManager.ComputedResults.Count > 0)
                {
                    _audio.RunWithCueFallback(() => feederResults.OnFeedButtonClicked(), ModAudioCue.UiActivate);
                }
                else
                {
                    _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                }
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(totalRows)
                {
                    _loc.TranslateGameText("Milki")
                };
                for (int s = 0; s < unlockedSlots; s++)
                {
                    var slotItem = FarmCowManager.FoodItems[s];
                    labels.Add(slotItem != null
                        ? _loc.TranslateGameText(slotItem.DataObject.DisplayName)
                        : _loc.T("mod.ui.cow_feed_empty", s + 1));
                }
                labels.Add(_loc.TranslateGameText("Feed"));

                // Preserve intuitive bare ASCII 'P' to pet Milki when no row matches 'p' (never misfires on Thai layout).
                if (input.TypedChars.Count == 1
                    && input.ContainsAsciiChar('p')
                    && !FirstLetterNavigator.FindMatch(labels, _cowRowIndex, "p", cycleFromNext: true, wrap: true).Matched)
                {
                    _firstLetter.Reset();
                    PetMilki();
                    return;
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _cowRowIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _cowRowIndex = matched;
                    AnnounceCowRow();
                }
            }
        }

        private void PetMilki()
        {
            var uiCow = UIManager.FarmCow.GetComponentInChildren<UICow>(includeInactive: false);
            _audio.RunWithCueFallback(() =>
            {
                if (uiCow != null && GameReflection.UICow_OnCowClicked != null)
                {
                    GameReflection.UICow_OnCowClicked.Invoke(uiCow, null);
                }
                else
                {
                    FarmCowManager.PetCow();
                    SoundsManager.PlaySound(ESoundName.Cow);
                    UIManager.FarmCow.Refresh();
                }
            }, ModAudioCue.UiActivate);

            int lvl = PlayerData.CowHappinessLevel + 1;
            int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
            string msg = _loc.JoinSentences(
                _loc.T("mod.ui.cow_petted"),
                _loc.T("mod.ui.cow_happiness", lvl, PlayerData.CowHappinessValue, nextReq));
            _speech.Enqueue(msg, SpeechPriority.Interrupt);
        }

        private void OpenFoodSelector(int slotIdx, FarmFoodSlot slot)
        {
            var cowFoods = PlayerData.Inventory.GetCowFoodItems();
            if (cowFoods.Count == 0)
            {
                _speech.Enqueue(_loc.T("mod.ui.cannot_afford"), SpeechPriority.Interrupt);
                return;
            }

            _firstLetter.Reset();
            MilkiDeliveryAccessPlugin.Instance?.DiscardTypedText(swallowNextNativeFrame: true);
            _isSelectingFood = true;
            _activeFoodSlotIndex = slotIdx;
            _foodChoiceIndex = 0;

            var panel = GameReflection.GetField<FarmFoodSelectionPanel>(GameReflection.FarmFoodSlot_SelectionPanel, slot);
            _audio.RunWithCueFallback(() => panel?.Open(), ModAudioCue.UiActivate);
            AnnounceFoodChoice(cowFoods, SpeechPriority.Interrupt);
        }

        private void HandleFoodSelectionSubpanel(ModInput input, FarmFoodSlot slot)
        {
            var panel = GameReflection.GetField<FarmFoodSelectionPanel>(GameReflection.FarmFoodSlot_SelectionPanel, slot);
            var cowFoods = PlayerData.Inventory.GetCowFoodItems();

            if (input.Cancel || cowFoods.Count == 0)
            {
                _firstLetter.Reset();
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => panel?.Close(), ModAudioCue.UiClose);
                AnnounceCowRow(SpeechPriority.Interrupt);
                return;
            }

            if (input.Home)
            {
                _firstLetter.Reset();
                if (_foodChoiceIndex == 0)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _foodChoiceIndex = 0;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.End)
            {
                _firstLetter.Reset();
                int last = cowFoods.Count - 1;
                if (_foodChoiceIndex == last)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                _foodChoiceIndex = last;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Down || input.Right || input.Tab)
            {
                _firstLetter.Reset();
                int next = NavigationHelper.StepIndex(_foodChoiceIndex, +1, cowFoods.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && next == _foodChoiceIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _foodChoiceIndex = next;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Up || input.Left || input.ShiftTab)
            {
                _firstLetter.Reset();
                int prev = NavigationHelper.StepIndex(_foodChoiceIndex, -1, cowFoods.Count, _settings.WrapMenus, out bool hitBoundary, out bool wrapped);
                if (hitBoundary && prev == _foodChoiceIndex)
                {
                    _audio.PlayModCue(ModAudioCue.UiBoundary);
                    return;
                }
                if (wrapped) _audio.PlayModCue(ModAudioCue.UiWrap);
                _foodChoiceIndex = prev;
                AnnounceFoodChoice(cowFoods);
                return;
            }
            if (input.Confirm)
            {
                _firstLetter.Reset();
                var chosen = cowFoods[_foodChoiceIndex];
                _isSelectingFood = false;
                _audio.RunWithCueFallback(() => slot.SelectItem(chosen.ItemId), ModAudioCue.UiActivate);
                AnnounceCowRow(SpeechPriority.Interrupt);
                return;
            }

            if (_settings.FirstLetterNavigation && input.HasTypedText)
            {
                var labels = new List<string>(cowFoods.Count);
                for (int i = 0; i < cowFoods.Count; i++)
                {
                    labels.Add(_loc.TranslateGameText(cowFoods[i].DataObject.DisplayName));
                }

                if (FirstLetterHelper.TryHandle(_firstLetter, input, labels, _foodChoiceIndex, _settings, _loc, _audio, _speech, out int matched))
                {
                    _foodChoiceIndex = matched;
                    AnnounceFoodChoice(cowFoods);
                }
            }
        }

        private void AnnounceFoodChoice(List<InventoryItemData> cowFoods, SpeechPriority? priorityOverride = null)
        {
            _foodChoiceIndex = Mathf.Clamp(_foodChoiceIndex, 0, cowFoods.Count - 1);
            var item = cowFoods[_foodChoiceIndex];
            string name = _loc.TranslateGameText(item.DataObject.DisplayName);
            string desc = _settings.EffectiveAnnounceGameDescriptions ? _loc.TranslateGameText(item.DataObject.DescriptionFood) : string.Empty;
            string pos = _settings.EffectiveAnnouncePositions
                ? _loc.T("pattern.ratio", _foodChoiceIndex + 1, cowFoods.Count)
                : string.Empty;

            string msg = _loc.JoinSentences($"{name}, {_loc.T("pattern.quantity", item.Amount)}", desc, pos);
            _speech.Enqueue(msg, priorityOverride ?? NavPriority());
        }

        private void AnnounceCowRow(SpeechPriority? priorityOverride = null)
        {
            int unlockedSlots = PlayerData.Upgrades.GetFoodSlotsNumber();
            int totalRows = unlockedSlots + 2;
            _cowRowIndex = Mathf.Clamp(_cowRowIndex, 0, totalRows - 1);
            bool includeRoles = _settings.EffectiveAnnounceRoles;
            bool includePos = _settings.EffectiveAnnouncePositions;

            var parts = new List<string>(4);
            if (_cowRowIndex == 0)
            {
                int lvl = PlayerData.CowHappinessLevel + 1;
                int nextReq = FarmCowManager.HappinessLevelInfo.HappinessToNextLevel;
                string milkiLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Milki")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Milki");
                parts.Add(milkiLabel);
                parts.Add(_loc.T("mod.ui.cow_happiness", lvl, PlayerData.CowHappinessValue, nextReq));
                if (_settings.AnnounceVisualCues)
                {
                    if (PlayerData.CowWasPetToday) parts.Add(_loc.T("mod.visual.cow_petted"));
                    if (PlayerData.CowWasFedToday) parts.Add(_loc.T("mod.visual.cow_fed"));
                }
            }
            else if (_cowRowIndex <= unlockedSlots)
            {
                int slotIdx = _cowRowIndex - 1;
                var item = FarmCowManager.FoodItems[slotIdx];
                parts.Add(item != null
                    ? _loc.T("mod.ui.cow_feed_slot", slotIdx + 1, _loc.TranslateGameText(item.DataObject.DisplayName), item.Amount)
                    : _loc.T("mod.ui.cow_feed_empty", slotIdx + 1));
            }
            else
            {
                int totalMilk = 0;
                var res = FarmCowManager.ComputedResults;
                for (int i = 0; i < res.Count; i++) totalMilk += res[i].Amount;
                string feedLabel = includeRoles
                    ? $"{_loc.TranslateGameText("Feed")}, {_loc.T("mod.ui.button")}"
                    : _loc.TranslateGameText("Feed");
                string state = totalMilk > 0 ? $"{totalMilk} {_loc.TranslateGameText("Fresh Milk")}" : _loc.T("mod.ui.disabled");
                parts.Add(feedLabel);
                parts.Add(state);
            }

            if (includePos)
            {
                parts.Add(_loc.T("pattern.ratio", _cowRowIndex + 1, totalRows));
            }

            _speech.Enqueue(_loc.JoinSentences(parts.ToArray()), priorityOverride ?? NavPriority());
        }

        // ==================== HELPERS ====================

        public string FormatCosts(ResourceChangeEffect[] costs)
        {
            if (costs == null || costs.Length == 0) return string.Empty;
            var parts = new List<string>(costs.Length);
            for (int i = 0; i < costs.Length; i++)
            {
                var c = costs[i];
                switch (c.Type)
                {
                    case EResourceChangeType.Money:
                        parts.Add(_loc.T("mod.ui.cost_money", c.Amount));
                        break;
                    case EResourceChangeType.Energy:
                        parts.Add(_loc.T("mod.ui.cost_energy", c.Amount));
                        break;
                    case EResourceChangeType.Time:
                        parts.Add(_loc.T("mod.ui.cost_time", TextFormattingHelper.GetDisplayedTime(c.Amount)));
                        break;
                    case EResourceChangeType.Item:
                    {
                        var itemObj = Database.Items.GetItemDataObject(c.ItemId);
                        string itemName = itemObj != null ? _loc.TranslateGameText(itemObj.DisplayName) : c.ItemId.ToString();
                        parts.Add(_loc.T("mod.ui.cost_item", c.Amount, itemName));
                        break;
                    }
                }
            }
            return string.Join(", ", parts);
        }
    }
}
